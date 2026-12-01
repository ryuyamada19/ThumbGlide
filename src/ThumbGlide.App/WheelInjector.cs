using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using ThumbGlide.App.Interop;
using ThumbGlide.Core;

namespace ThumbGlide.App;

/// <summary>
/// Sends wheel packets from a dedicated worker thread.
///
/// A thread that owns a low-level mouse hook must never call <c>SendInput</c>
/// itself. The input system has to run the hook callback for the injected event
/// before the injection can complete, and that callback is dispatched to the
/// calling thread, so the thread blocks forever inside win32k: the process
/// freezes, holds its kernel objects, and cannot be terminated without a
/// restart. Enqueueing here keeps the hook callback short and the application
/// killable.
/// </summary>
internal sealed class WheelInjector : IDisposable
{
    /// <summary>Returns 0 on success, or a Win32 error code (or -1) on failure.</summary>
    internal delegate int SendCallback(ReadOnlySpan<int> deltas, bool horizontal);

    // 32-bit safe so the app still runs as a 32-bit process on 32-bit Windows.
    public static readonly IntPtr InjectTag = (IntPtr)0x53485701;

    private const int QueueCapacity = 256;

    [ThreadStatic]
    private static NativeMethods.Input[]? _directBuffer;

    private readonly BlockingCollection<Packet> _queue = new(new ConcurrentQueue<Packet>(), QueueCapacity);
    private readonly Action<int>? _onFailure;
    private readonly SendCallback _send;
    private readonly int[] _fallback = new int[1];
    private readonly Thread _worker;
    private long _sentPackets;
    private long _failedPackets;
    private bool _disposed;

    public WheelInjector(Action<int>? onFailure = null, SendCallback? send = null)
    {
        _onFailure = onFailure;
        _send = send ?? SendViaInput;
        _worker = new Thread(Pump)
        {
            IsBackground = true,
            Name = "ThumbGlide injector",
            Priority = ThreadPriority.AboveNormal,
        };
        _worker.Start();
    }

    public long SentPackets => Interlocked.Read(ref _sentPackets);

    public long FailedPackets => Interlocked.Read(ref _failedPackets);

    /// <summary>
    /// Queues a packet for the worker. Never blocks, so it is safe inside the
    /// hook callback. A full queue means the caller must fail open.
    /// </summary>
    public bool TryEnqueue(int[] deltas, short originalDelta, bool horizontal)
    {
        if (deltas.Length == 0)
        {
            return true;
        }

        if (_disposed)
        {
            return false;
        }

        return _queue.TryAdd(new Packet(deltas, originalDelta, horizontal));
    }

    /// <summary>Synchronous SendInput, for diagnostics and tests only.</summary>
    public static bool TrySendDirect(ReadOnlySpan<int> deltas, bool horizontal, out int error)
    {
        if (deltas.IsEmpty)
        {
            error = 0;
            return true;
        }

        var buffer = _directBuffer ??= new NativeMethods.Input[WheelTransformer.DefaultMaxEventsPerInput];
        if (deltas.Length > buffer.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(deltas), deltas.Length, "too many deltas for the injection buffer");
        }

        var flags = horizontal ? NativeMethods.MouseEventFHWheel : NativeMethods.MouseEventFWheel;

        for (var index = 0; index < deltas.Length; ++index)
        {
            buffer[index] = new NativeMethods.Input
            {
                Type = NativeMethods.InputMouse,
                Data = new NativeMethods.InputUnion
                {
                    Mouse = new NativeMethods.MouseInput
                    {
                        Dx = 0,
                        Dy = 0,
                        MouseData = unchecked((uint)deltas[index]),
                        Flags = flags,
                        Time = 0,
                        ExtraInfo = InjectTag,
                    },
                },
            };
        }

        var sent = NativeMethods.SendInput(
            (uint)deltas.Length,
            buffer,
            Marshal.SizeOf<NativeMethods.Input>());

        if (sent == deltas.Length)
        {
            error = 0;
            return true;
        }

        error = Marshal.GetLastWin32Error();
        return false;
    }

    private void Pump()
    {
        try
        {
            foreach (var packet in _queue.GetConsumingEnumerable())
            {
                var error = _send(packet.Deltas, packet.Horizontal);
                if (error == 0)
                {
                    Interlocked.Increment(ref _sentPackets);
                    continue;
                }

                Interlocked.Increment(ref _failedPackets);

                // Fail open: the physical packet was swallowed, so replay the
                // original delta untransformed rather than losing the scroll.
                _fallback[0] = packet.OriginalDelta;
                _send(_fallback, packet.Horizontal);

                try
                {
                    _onFailure?.Invoke(error);
                }
                catch
                {
                    // Reporting must never stop the pump.
                }
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static int SendViaInput(ReadOnlySpan<int> deltas, bool horizontal) =>
        TrySendDirect(deltas, horizontal, out var error) ? 0 : error == 0 ? -1 : error;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _queue.CompleteAdding();

        // Give queued packets a moment to reach the window under the cursor.
        if (!_worker.Join(TimeSpan.FromMilliseconds(500)))
        {
            return;
        }

        _queue.Dispose();
    }

    private readonly record struct Packet(int[] Deltas, short OriginalDelta, bool Horizontal);
}
