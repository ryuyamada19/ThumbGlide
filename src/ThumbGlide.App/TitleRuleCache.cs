using ThumbGlide.App.Interop;
using ThumbGlide.Core;

namespace ThumbGlide.App;

/// <summary>
/// Caches whether the foreground window's title matches one of the
/// <c>hscroll_keep_titles</c> substrings. Titles are read on a timer with a
/// timeout, never in the hook; the hook only compares the cached handle.
/// </summary>
/// <remarks>
/// This exists for surfaces Windows cannot classify. Firefox exposes no scroll
/// signal, so a page that does scroll sideways (Google Sheets, for example)
/// looks exactly like a page that does not. The process is therefore in
/// <c>hscroll_fold_apps</c>, and the title list is the per-tab exception.
/// </remarks>
internal sealed class TitleRuleCache : IDisposable
{
    private const int RefreshIntervalMs = 1_000;

    private readonly Logger _log;
    private readonly System.Threading.Timer _timer;
    private volatile IReadOnlyList<string> _titles = Array.Empty<string>();
    private volatile bool _enabled;
    private volatile bool _disposed;
    private long _window;
    private int _keeps;

    public TitleRuleCache(Logger log)
    {
        ArgumentNullException.ThrowIfNull(log);

        _log = log;
        _timer = new System.Threading.Timer(Refresh, null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>Applies the configuration and refreshes the cache immediately.</summary>
    public void Configure(ThumbGlideConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        _titles = config.HorizontalKeepTitles;
        _enabled = config.HorizontalKeepTitles.Count > 0 &&
            config.HorizontalFallback != HorizontalFallbackMode.Off;

        if (_enabled)
        {
            _timer.Change(0, RefreshIntervalMs);
        }
        else
        {
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            Interlocked.Exchange(ref _window, 0);
            Volatile.Write(ref _keeps, 0);
        }
    }

    /// <summary>
    /// Whether the cached foreground window is <paramref name="window"/> and its
    /// title matched a keep rule. Never blocks and never reads the title.
    /// </summary>
    public bool KeepsHorizontal(IntPtr window)
    {
        if (!_enabled || _disposed || window == IntPtr.Zero)
        {
            return false;
        }

        return Interlocked.Read(ref _window) == window.ToInt64() &&
            Volatile.Read(ref _keeps) != 0;
    }

    private void Refresh(object? state)
    {
        if (!_enabled || _disposed)
        {
            return;
        }

        try
        {
            var window = NativeMethods.GetForegroundWindow();
            if (window == IntPtr.Zero)
            {
                return;
            }

            var title = ScrollRangeProbe.Title(window) ?? string.Empty;
            var keeps = Matches(_titles, title);
            var wasKeeps = Volatile.Read(ref _keeps) != 0 &&
                Interlocked.Read(ref _window) == window.ToInt64();

            Interlocked.Exchange(ref _window, window.ToInt64());
            Volatile.Write(ref _keeps, keeps ? 1 : 0);

            if (keeps && !wasKeeps)
            {
                _log.Info($"Horizontal keep title matched: \"{Truncate(title, 60)}\".");
            }
        }
        catch (Exception exception)
        {
            _log.Warn($"Title rule check failed: {exception.GetType().Name}: {exception.Message}");
        }
    }

    private static bool Matches(IReadOnlyList<string> titles, string title)
    {
        foreach (var candidate in titles)
        {
            if (title.Contains(candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string Truncate(string value, int length) =>
        value.Length <= length ? value : value[..length];

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Dispose();
    }
}
