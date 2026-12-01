namespace ThumbGlide.App;

/// <summary>Small, thread-safe append-only log with a single rotation.</summary>
internal sealed class Logger
{
    private const long MaxBytes = 2 * 1024 * 1024;

    private readonly string _path;
    private readonly string _directory;
    private readonly bool _echo;
    private readonly object _gate = new();

    public Logger(string path, bool echo)
    {
        _path = path;
        _directory = Path.GetDirectoryName(path) ?? ".";
        _echo = echo;
    }

    public void Info(string message) => Write("INFO", message);

    public void Warn(string message) => Write("WARN", message);

    public void Error(string message, Exception? exception = null)
    {
        var detail = exception is null ? message : $"{message}: {exception.GetType().Name}: {exception.Message}";
        Write("ERROR", detail);
    }

    private void Write(string level, string message)
    {
        var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {level} {message}";

        lock (_gate)
        {
            if (_echo)
            {
                Console.WriteLine(line);
            }

            try
            {
                Directory.CreateDirectory(_directory);
                RotateIfNeeded();
                File.AppendAllText(_path, line + Environment.NewLine);
            }
            catch (IOException)
            {
                // Logging must never take the hook down.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private void RotateIfNeeded()
    {
        try
        {
            var info = new FileInfo(_path);
            if (!info.Exists || info.Length <= MaxBytes)
            {
                return;
            }

            var previous = _path + ".1";
            if (File.Exists(previous))
            {
                File.Delete(previous);
            }

            File.Move(_path, previous);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
