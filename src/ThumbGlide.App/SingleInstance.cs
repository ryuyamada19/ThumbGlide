using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text;

namespace ThumbGlide.App;

internal static class ControlCommands
{
    public const string Quit = "QUIT";
    public const string Show = "SHOW";
    public const string Ping = "PING";
    public const string Status = "STATUS";
    public const string Pause = "PAUSE";
    public const string Ok = "OK";

    /// <summary>
    /// Parses <c>PAUSE</c> or <c>PAUSE &lt;seconds&gt;</c>. A bare command
    /// means 30 seconds and 0 means resume.
    /// </summary>
    public static bool TryParsePause(string command, out int seconds)
    {
        seconds = 0;
        if (command.Equals(Pause, StringComparison.OrdinalIgnoreCase))
        {
            seconds = 30;
            return true;
        }

        if (!command.StartsWith(Pause + " ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return int.TryParse(
            command[Pause.Length..].Trim(),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out seconds) && seconds is >= 0 and <= 86_400;
    }
}

/// <summary>
/// Liveness and control channel between instances.
///
/// A named mutex would be simpler, but a process that is wedged inside the
/// kernel keeps its handles and therefore keeps the mutex owned forever: every
/// later launch then believes an instance is running and refuses to start. The
/// pipe is only trusted when it actually answers, so a dead or unresponsive
/// instance can never lock the user out again.
/// </summary>
internal static class SingleInstance
{
    internal const string PipeName = "ThumbGlide.Control.v1";

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromMilliseconds(2000);

    /// <summary>
    /// Sends one command and waits for the acknowledgement. Returns false when
    /// no instance answers within the timeout.
    ///
    /// The handshake runs on a short-lived worker because a pipe write can block
    /// when the peer is not accepting, and no pipe operation offers a write
    /// timeout. Abandoning a background thread is the only bounded option.
    /// </summary>
    public static bool TrySend(string command, out string reply) =>
        TrySend(command, PipeName, out reply);

    /// <summary>Same, against a specific pipe instance (used by the tests).</summary>
    public static bool TrySend(string command, string pipeName, out string reply)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        reply = string.Empty;
        string? captured = null;
        var completed = new ManualResetEventSlim(false);

        var worker = new Thread(() =>
        {
            try
            {
                captured = SendCore(pipeName, command);
            }
            catch
            {
                captured = null;
            }
            finally
            {
                completed.Set();
            }
        })
        {
            IsBackground = true,
            Name = "ThumbGlide control client",
        };

        worker.Start();
        if (!completed.Wait(HandshakeTimeout) || captured is null)
        {
            return false;
        }

        reply = captured;
        return true;
    }

    private static string? SendCore(string pipeName, string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            client.Connect((int)ConnectTimeout.TotalMilliseconds);

            var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            using var writer = new StreamWriter(client, encoding, 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, encoding, detectEncodingFromByteOrderMarks: false, 1024, leaveOpen: true);
            using var timeout = new CancellationTokenSource(ReplyTimeout);

            writer.WriteLine(command);

            // NamedPipeClientStream does not support ReadTimeout, so the reply
            // has to be read asynchronously with a cancellation token.
            var line = reader.ReadLineAsync(timeout.Token).AsTask().GetAwaiter().GetResult();
            return line?.Trim();
        }
        catch (Exception exception) when (
            exception is TimeoutException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>True when a running instance answers the control channel.</summary>
    public static bool IsResponding =>
        TrySend(ControlCommands.Ping, out var reply) && reply == ControlCommands.Ok;

    /// <summary>
    /// Asks a running instance to show its status. Returns true when the app is
    /// already running, in which case the caller must not start a second copy.
    /// </summary>
    public static bool NotifyExistingInstance()
    {
        if (!IsResponding)
        {
            return false;
        }

        TrySend(ControlCommands.Show, out _);
        return true;
    }

    public static bool RequestQuit() => TrySend(ControlCommands.Quit, out var reply) && reply == ControlCommands.Ok;

    /// <summary>
    /// Asks the running instance for its counters. The reply is a single
    /// <c>key=value</c> line; anything else means no instance answered.
    /// </summary>
    public static bool TryGetStatus(out string status)
    {
        status = string.Empty;
        if (!TrySend(ControlCommands.Status, out var reply))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(reply) || reply == ControlCommands.Ok)
        {
            return false;
        }

        status = reply.Trim();
        return true;
    }

    /// <summary>
    /// Processes with our executable name other than this one, split by whether
    /// they share this session. A process from a closed session can never be the
    /// tray instance the user is looking at, and dead entries from a crashed
    /// session survive until Windows is restarted.
    /// </summary>
    public static ForeignProcesses CountForeignProcesses()
    {
        try
        {
            var name = Path.GetFileNameWithoutExtension(Environment.ProcessPath);
            if (string.IsNullOrWhiteSpace(name))
            {
                return default;
            }

            var current = Environment.ProcessId;
            var session = Process.GetCurrentProcess().SessionId;
            var sameSession = 0;
            var otherSessions = 0;

            foreach (var process in Process.GetProcessesByName(name))
            {
                if (process.Id == current)
                {
                    continue;
                }

                try
                {
                    if (process.SessionId == session)
                    {
                        ++sameSession;
                    }
                    else
                    {
                        ++otherSessions;
                    }
                }
                catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // The entry disappeared while it was being inspected.
                }
            }

            return new ForeignProcesses(sameSession, otherSessions);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return default;
        }
    }
}

/// <summary>Other ThumbGlide processes, split by whether they share this session.</summary>
internal readonly record struct ForeignProcesses(int SameSession, int OtherSessions)
{
    public int Total => SameSession + OtherSessions;
}

/// <summary>Answers control commands on a background thread.</summary>
internal sealed class ControlServer : IDisposable
{
    private static readonly TimeSpan ServerReadTimeout = TimeSpan.FromSeconds(2);

    private readonly Func<string, string?> _handler;
    private readonly string _pipeName;
    private readonly Thread _thread;
    private readonly CancellationTokenSource _cancellation = new();
    private bool _disposed;

    private ControlServer(Func<string, string?> handler, string pipeName)
    {
        _handler = handler;
        _pipeName = pipeName;
        _thread = new Thread(Listen)
        {
            IsBackground = true,
            Name = "ThumbGlide control",
        };
    }

    public static ControlServer Start(Func<string, string?> handler, string? pipeName = null)
    {
        var server = new ControlServer(handler, pipeName ?? SingleInstance.PipeName);
        server._thread.Start();
        return server;
    }

    private void Listen()
    {
        while (!_cancellation.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                pipe.WaitForConnection();
                if (_cancellation.IsCancellationRequested)
                {
                    // Shutdown wake-up: answer so Dispose does not wait out the
                    // reply timeout, then leave.
                    TryAcknowledge(pipe);
                    return;
                }

                var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                string? command;
                using (var timeout = new CancellationTokenSource(ServerReadTimeout))
                using (var reader = new StreamReader(pipe, encoding, false, 1024, leaveOpen: true))
                {
                    // A client that connects and then stalls must not occupy the
                    // control channel forever.
                    command = reader.ReadLineAsync(timeout.Token).AsTask().GetAwaiter().GetResult();
                }

                if (command is null)
                {
                    continue;
                }

                var reply = _handler(command.Trim().ToUpperInvariant());
                TryAcknowledge(pipe, reply);
            }
            catch (Exception exception) when (
                exception is IOException or ObjectDisposedException or OperationCanceledException or UnauthorizedAccessException)
            {
                if (_cancellation.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    private static void TryAcknowledge(NamedPipeServerStream pipe, string? reply = null)
    {
        try
        {
            var payload = Encoding.UTF8.GetBytes((reply ?? ControlCommands.Ok) + "\n");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            pipe.WriteAsync(payload, timeout.Token).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception exception) when (
            exception is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cancellation.Cancel();

        // Wake the blocking WaitForConnection so the thread can observe the
        // cancellation and exit.
        SingleInstance.TrySend(ControlCommands.Ping, _pipeName, out _);

        _thread.Join(TimeSpan.FromMilliseconds(500));
        _cancellation.Dispose();
    }
}
