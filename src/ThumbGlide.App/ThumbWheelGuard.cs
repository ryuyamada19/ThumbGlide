using ThumbGlide.App.Interop;
using ThumbGlide.Core;

namespace ThumbGlide.App;

/// <summary>
/// Keeps a Logitech thumb wheel in native HID reporting so horizontal input
/// reaches <see cref="WheelService"/>. Runs on its own thread and never throws
/// into the caller: if HID++ is unavailable the wheel simply keeps whatever
/// behaviour the vendor software gave it.
/// </summary>
/// <remarks>
/// Logi Options+ diverts the thumb wheel into its HID++ channel and re-emits
/// horizontal scroll only for applications it recognises, so a diverted wheel
/// produces no wheel event in Discord and others. The native/diverted flag is
/// stored in the mouse, which means Options+ can set it again after a reconnect
/// or restart; a periodic re-check puts it back.
/// </remarks>
internal sealed class ThumbWheelGuard : IDisposable
{
    public const string OffState = "off";
    public const string NativeState = "native";
    public const string DivertedState = "diverted";
    public const string AbsentState = "absent";
    public const string ErrorState = "error";

    /// <summary>How often an active user's device is re-checked.</summary>
    private static readonly TimeSpan ActiveInterval = TimeSpan.FromSeconds(15);

    /// <summary>
    /// While the user is idle the device is left alone, so a wireless mouse is
    /// not woken by HID++ traffic just to confirm it is still native.
    /// </summary>
    private static readonly TimeSpan IdlePollInterval = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan ActivityWindow = TimeSpan.FromSeconds(60);

    private readonly Logger _log;
    private readonly ManualResetEventSlim _wake = new(false);
    private readonly Thread _worker;
    private readonly object _startGate = new();
    private volatile bool _enforced;
    private volatile bool _forceCheck;
    private volatile bool _disposed;
    private volatile string _state = OffState;
    private volatile string? _device;
    private bool _workerStarted;

    public ThumbWheelGuard(Logger log)
    {
        ArgumentNullException.ThrowIfNull(log);

        _log = log;
        _worker = new Thread(Run)
        {
            IsBackground = true,
            Name = "thumb wheel guard",
        };
    }

    /// <summary>Reporting mode last observed, for <c>--status</c>.</summary>
    public string State => _state;

    /// <summary>Whether the device currently keeps its native reporting.</summary>
    public bool IsNative => string.Equals(_state, NativeState, StringComparison.Ordinal);

    /// <summary>
    /// Applies the configuration: starts or stops enforcing native reporting.
    /// Safe to call on every reload and from the UI thread; the device work
    /// happens in the background.
    /// </summary>
    public void Apply(ThumbGlideConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var enforce = config.EnforceNativeThumbWheel;
        if (enforce == _enforced)
        {
            if (enforce)
            {
                _forceCheck = true;
                _wake.Set();
            }

            return;
        }

        _enforced = enforce;
        if (!enforce)
        {
            _state = OffState;
            _device = null;
            _log.Info(
                "Thumb wheel native mode disabled; the device is left to vendor software " +
                "(thumbwheel=keep, or auto without hscroll_fallback).");
            return;
        }

        _log.Info("Keeping the thumb wheel in native HID reporting.");
        EnsureWorker();
        _forceCheck = true;
        _wake.Set();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _wake.Set();

        if (_workerStarted && !_worker.Join(TimeSpan.FromSeconds(5)))
        {
            // The worker is still inside a HID++ timeout. Leaving the event
            // undisposed is safer than pulling it from under the thread; the
            // process is exiting anyway.
            return;
        }

        _wake.Dispose();
    }

    private void EnsureWorker()
    {
        lock (_startGate)
        {
            if (_workerStarted)
            {
                return;
            }

            _workerStarted = true;
            _worker.Start();
        }
    }

    private void Run()
    {
        while (!_disposed)
        {
            if (!_enforced)
            {
                _wake.Wait();
                _wake.Reset();
                continue;
            }

            var forced = _forceCheck;
            _forceCheck = false;

            if (forced || IsUserActive())
            {
                CheckOnce();
                _wake.Wait(ActiveInterval);
            }
            else
            {
                _wake.Wait(IdlePollInterval);
            }

            _wake.Reset();
        }
    }

    private void CheckOnce()
    {
        try
        {
            using var device = HidppThumbWheel.Open();
            if (device is null)
            {
                SetState(AbsentState, null);
                return;
            }

            if (!device.TryGetReporting(out var diverted, out var inverted))
            {
                SetState(ErrorState, device.Description);
                return;
            }

            if (!diverted)
            {
                SetState(NativeState, device.Description);
                return;
            }

            if (!device.TrySetNative(inverted))
            {
                SetState(DivertedState, device.Description);
                return;
            }

            _log.Info(
                $"Thumb wheel switched from diverted to native HID reporting ({device.Description}); " +
                "vendor software no longer decides per application whether horizontal scroll is delivered.");

            // Some vendor agents re-assert their own setting immediately.
            if (device.TryGetReporting(out var stillDiverted, out _) && stillDiverted)
            {
                SetState(DivertedState, device.Description);
                return;
            }

            SetState(NativeState, device.Description);
        }
        catch (Exception exception)
        {
            _log.Error("Thumb wheel native-mode check failed", exception);
            SetState(ErrorState, null);
        }
    }

    private void SetState(string state, string? device)
    {
        if (string.Equals(_state, state, StringComparison.Ordinal) &&
            string.Equals(_device, device, StringComparison.Ordinal))
        {
            return;
        }

        _state = state;
        _device = device;

        var line =
            $"Thumb wheel native mode: {state}" +
            (device is null ? string.Empty : $" ({device})") +
            ".";

        if (state is DivertedState or ErrorState)
        {
            _log.Warn(line);
        }
        else
        {
            _log.Info(line);
        }
    }

    /// <summary>
    /// Uses the session-wide last-input tick so HID++ polling only happens
    /// while somebody is actually using the computer.
    /// </summary>
    private static bool IsUserActive()
    {
        var info = new NativeMethods.LastInputInfo
        {
            Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.LastInputInfo>(),
        };

        if (!NativeMethods.GetLastInputInfo(ref info))
        {
            return true;
        }

        var idleMs = unchecked((uint)Environment.TickCount - info.Time);
        return idleMs <= ActivityWindow.TotalMilliseconds;
    }
}
