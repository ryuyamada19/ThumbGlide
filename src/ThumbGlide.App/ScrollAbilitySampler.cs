using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using ThumbGlide.App.Interop;
using ThumbGlide.Core;

namespace ThumbGlide.App;

/// <summary>
/// Answers "can this Chromium/Electron window scroll sideways?" through UI
/// Automation, off the hook thread.
/// </summary>
/// <remarks>
/// Chromium exposes no Win32 scroll ranges, but it does publish a
/// <see cref="ScrollPattern"/> for every scrollable element. Asking for it
/// activates the browser's accessibility mode, so the query is only made for
/// windows that need it, cached per window, and never repeated for the same
/// wheel burst. The hook reads the cache and is never allowed to block: a miss
/// answers <see cref="HorizontalVerdict.Unknown"/>, which keeps horizontal
/// behaviour for that event while the background probe catches up.
/// </remarks>
internal sealed class ScrollAbilitySampler : IDisposable
{
    /// <summary>How long a cached answer is trusted before a refresh.</summary>
    private const int StaleAfterMs = 5_000;

    /// <summary>Minimum gap between two probes of the same window.</summary>
    private const int RetryAfterMs = 2_000;

    /// <summary>How long a single UI Automation query may run before the sampler gives up.</summary>
    private const int ProbeTimeoutMs = 10_000;

    private const int QueueCapacity = 4;
    private const int MaxEntries = 64;

    private readonly Logger _log;
    private readonly ConcurrentDictionary<IntPtr, Entry> _cache = new();
    private readonly BlockingCollection<IntPtr> _requests = new(new ConcurrentQueue<IntPtr>(), QueueCapacity);
    private readonly Thread _worker;
    private readonly System.Threading.Timer _watchdog;
    private readonly System.Threading.Timer _foregroundTimer;
    private readonly object _startGate = new();

    private volatile bool _enabled;
    private volatile bool _disposed;
    private volatile bool _disabled;
    private volatile HorizontalVerdict _lastVerdict = HorizontalVerdict.Unknown;
    private bool _started;
    private long _probeStartedAt;

    public ScrollAbilitySampler(Logger log)
    {
        ArgumentNullException.ThrowIfNull(log);

        _log = log;
        _worker = new Thread(Run)
        {
            IsBackground = true,
            Name = "scroll ability probe",
        };

        _watchdog = new System.Threading.Timer(CheckWatchdog, null, 1_000, 1_000);
        _foregroundTimer = new System.Threading.Timer(CheckForeground, null, 1_000, 1_000);
    }

    /// <summary>Result of the most recent completed probe, for diagnostics.</summary>
    public HorizontalVerdict LastVerdict => _lastVerdict;

    /// <summary>Human-readable sampler state for <c>--status</c>.</summary>
    public string State =>
        !_enabled ? "off" :
        _disabled ? "disabled" :
        _started ? "uia" : "idle";

    /// <summary>
    /// Applies the configuration. Safe to call on every reload and from the UI
    /// thread; only UI Automation probing is enabled here, and only when
    /// <c>hscroll_fallback = auto</c> can use it.
    /// </summary>
    public void Configure(ThumbGlideConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var enabled =
            config.HorizontalFallback == HorizontalFallbackMode.Auto &&
            config.HorizontalProbe == HorizontalProbeMode.Uia;

        _enabled = enabled;
        if (enabled)
        {
            EnsureWorker();
        }
    }

    /// <summary>
    /// Cached verdict for <paramref name="window"/>. Never blocks: an unknown
    /// or stale answer returns the previous value and asks the worker to
    /// refresh it.
    /// </summary>
    public HorizontalVerdict Get(IntPtr window)
    {
        if (!_enabled || _disabled || _disposed || window == IntPtr.Zero)
        {
            return HorizontalVerdict.Unknown;
        }

        var now = Environment.TickCount64;
        if (_cache.Count > MaxEntries)
        {
            _cache.Clear();
        }

        if (!_cache.TryGetValue(window, out var entry))
        {
            entry = new Entry();
            if (_cache.TryAdd(window, entry))
            {
                Request(window, entry, now);
            }

            return HorizontalVerdict.Unknown;
        }

        var sampledAt = Interlocked.Read(ref entry.SampledAt);
        if (sampledAt != 0 && now - sampledAt < StaleAfterMs)
        {
            return (HorizontalVerdict)Volatile.Read(ref entry.Verdict);
        }

        Request(window, entry, now);

        // A stale answer is better than flipping axes for a burst; a window
        // that has never answered stays unknown.
        return sampledAt == 0
            ? HorizontalVerdict.Unknown
            : (HorizontalVerdict)Volatile.Read(ref entry.Verdict);
    }

    /// <summary>
    /// Runs a probe synchronously. Only for diagnostics: the tray always uses
    /// the background worker so the hook can never wait for UI Automation.
    /// </summary>
    public static HorizontalVerdict ProbeNow(IntPtr window) => ProbeWindow(window);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _watchdog.Dispose();
        _foregroundTimer.Dispose();
        _requests.CompleteAdding();

        if (_started && !_worker.Join(TimeSpan.FromSeconds(2)))
        {
            // A stuck UI Automation call owns the worker. It is a background
            // thread, so it cannot keep the process alive; leave the queue
            // undisposed rather than pulling it from under the thread.
            return;
        }

        _requests.Dispose();
    }

    private void EnsureWorker()
    {
        lock (_startGate)
        {
            if (_started || _disposed)
            {
                return;
            }

            _started = true;
            _worker.Start();
        }
    }

    private void Request(IntPtr window, Entry entry, long now, bool force = false)
    {
        if (entry.Pending)
        {
            return;
        }

        if (!force)
        {
            var requestedAt = Interlocked.Read(ref entry.RequestedAt);
            if (requestedAt != 0 && now - requestedAt < RetryAfterMs)
            {
                return;
            }
        }

        entry.Pending = true;
        Interlocked.Exchange(ref entry.RequestedAt, now);

        if (!_requests.TryAdd(window))
        {
            // The queue is saturated; the next wheel event retries after the
            // debounce interval.
            entry.Pending = false;
        }
    }

    private void Run()
    {
        foreach (var window in _requests.GetConsumingEnumerable())
        {
            if (_disposed)
            {
                break;
            }

            if (!NativeMethods.IsWindow(window))
            {
                _cache.TryRemove(window, out _);
                continue;
            }

            Interlocked.Exchange(ref _probeStartedAt, Environment.TickCount64);
            var titleAtProbe = ScrollRangeProbe.Title(window) ?? string.Empty;
            HorizontalVerdict verdict;
            try
            {
                verdict = ProbeWindow(window);
            }
            catch (Exception exception)
            {
                _log.Warn($"UI Automation scroll probe failed: {exception.GetType().Name}: {exception.Message}");
                verdict = HorizontalVerdict.Unknown;
            }
            finally
            {
                Interlocked.Exchange(ref _probeStartedAt, 0);
            }

            if (_disabled || _disposed)
            {
                continue;
            }

            if (!_cache.TryGetValue(window, out var entry))
            {
                entry = new Entry();
                _cache[window] = entry;
            }

            var previous = (HorizontalVerdict)Volatile.Read(ref entry.Verdict);
            entry.Title = titleAtProbe;
            Volatile.Write(ref entry.Verdict, (int)verdict);
            Interlocked.Exchange(ref entry.SampledAt, Environment.TickCount64);
            entry.Pending = false;

            if (previous != verdict)
            {
                var app = ScrollRangeProbe.ProcessName(window) ?? "?";
                var title = ScrollRangeProbe.Title(window);
                _log.Info(
                    $"Horizontal scroll probe: {app} " +
                    (string.IsNullOrWhiteSpace(title) ? string.Empty : $"\"{Truncate(title, 60)}\" ") +
                    $"-> {Format(verdict)}.");
            }

            _lastVerdict = verdict;
        }
    }

    private static string Format(HorizontalVerdict verdict) => verdict switch
    {
        HorizontalVerdict.Horizontal => "horizontal",
        HorizontalVerdict.Vertical => "vertical",
        _ => "unknown",
    };

    private static string Truncate(string value, int length) =>
        value.Length <= length ? value : value[..length];

    private void CheckWatchdog(object? state)
    {
        if (_disabled || _disposed)
        {
            return;
        }

        var started = Interlocked.Read(ref _probeStartedAt);
        if (started == 0 || Environment.TickCount64 - started < ProbeTimeoutMs)
        {
            return;
        }

        _disabled = true;
        _log.Warn(
            "The UI Automation scroll probe did not answer in time; automatic horizontal " +
            "detection is disabled for this session (horizontal input stays horizontal).");
    }

    /// <summary>
    /// Warms the cache as soon as a Chromium window becomes foreground, so the
    /// first thumb-wheel burst can fold instead of arriving before the probe.
    /// Also catches tab switches, which keep the same window handle.
    /// </summary>
    private void CheckForeground(object? state)
    {
        if (!_enabled || _disabled || _disposed)
        {
            return;
        }

        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero || !ScrollRangeProbe.IsChromium(foreground))
        {
            return;
        }

        _ = ObserveForeground(foreground);
    }

    /// <summary>
    /// Warm-up and tab-switch handling for one window. Exposed to tests so the
    /// title-change decision can run without a live browser.
    /// </summary>
    internal bool ObserveForeground(IntPtr window)
    {
        if (!_enabled || _disabled || _disposed || window == IntPtr.Zero)
        {
            return false;
        }

        if (!_cache.TryGetValue(window, out var entry))
        {
            _ = Get(window);
            return true;
        }

        var sampledAt = Interlocked.Read(ref entry.SampledAt);
        var title = ScrollRangeProbe.Title(window) ?? string.Empty;
        if (ShouldRefreshForTitle(sampledAt, entry.Title, title))
        {
            // Chromium reuses one window handle for every tab, so the title is
            // the only cheap signal that the page behind the handle changed.
            entry.Title = title;
            Request(window, entry, Environment.TickCount64, force: true);
            return true;
        }

        _ = Get(window);
        return false;
    }

    /// <summary>
    /// True when a sampled window should be probed again because its title
    /// changed. An unreadable title never triggers a refresh, so a page that
    /// hides its caption cannot make the sampler churn.
    /// </summary>
    internal static bool ShouldRefreshForTitle(
        long sampledAt,
        string sampledTitle,
        string currentTitle) =>
        sampledAt != 0 &&
        currentTitle.Length != 0 &&
        !string.Equals(sampledTitle, currentTitle, StringComparison.Ordinal);

    /// <summary>Whether the sampler has a completed answer for the window.</summary>
    internal bool HasSample(IntPtr window) =>
        _cache.TryGetValue(window, out var entry) &&
        Interlocked.Read(ref entry.SampledAt) != 0;

    private static HorizontalVerdict ProbeWindow(IntPtr window)
    {
        var verdict = ProbeOnce(window);
        if (verdict == HorizontalVerdict.Unknown)
        {
            // Chromium materialises its accessibility tree lazily; the first
            // query after a fresh start can see an empty tree. One retry is
            // enough to cover that without polling.
            Thread.Sleep(150);
            verdict = ProbeOnce(window);
        }

        return verdict;
    }

    private static HorizontalVerdict ProbeOnce(IntPtr window)
    {
        AutomationElement root;
        try
        {
            root = AutomationElement.FromHandle(window);
        }
        catch (ElementNotAvailableException)
        {
            return HorizontalVerdict.Unknown;
        }
        catch (ArgumentException)
        {
            return HorizontalVerdict.Unknown;
        }

        var condition = new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true);
        var elements = root.FindAll(TreeScope.Subtree, condition);
        if (elements.Count == 0)
        {
            return HorizontalVerdict.Unknown;
        }

        // The element with the largest visible area is the surface the user is
        // most likely scrolling. Discord, for example, also exposes tiny
        // horizontally scrollable labels; picking any match would defeat
        // folding there. Clipping against the window keeps an off-screen wide
        // table from outranking the page's own vertical scroll area.
        System.Windows.Rect viewport;
        try
        {
            viewport = root.Current.BoundingRectangle;
        }
        catch (ElementNotAvailableException)
        {
            return HorizontalVerdict.Unknown;
        }

        var bestVisible = -1.0;
        var bestRaw = -1.0;
        var best = HorizontalVerdict.Unknown;
        var bestRawVerdict = HorizontalVerdict.Unknown;
        var anyHorizontal = false;
        var anyVertical = false;

        foreach (AutomationElement element in elements)
        {
            try
            {
                if (!element.TryGetCurrentPattern(ScrollPattern.Pattern, out var patternObject) ||
                    patternObject is not ScrollPattern pattern)
                {
                    continue;
                }

                var info = pattern.Current;
                if (!info.HorizontallyScrollable && !info.VerticallyScrollable)
                {
                    continue;
                }

                anyHorizontal |= info.HorizontallyScrollable;
                anyVertical |= info.VerticallyScrollable;

                var rect = element.Current.BoundingRectangle;
                var verdict = info.HorizontallyScrollable
                    ? HorizontalVerdict.Horizontal
                    : HorizontalVerdict.Vertical;

                var visible = IntersectArea(rect, viewport);
                if (visible > bestVisible)
                {
                    bestVisible = visible;
                    best = verdict;
                }

                var raw = Area(rect);
                if (raw > bestRaw)
                {
                    bestRaw = raw;
                    bestRawVerdict = verdict;
                }
            }
            catch (ElementNotAvailableException)
            {
                // The page changed while it was being read.
            }
            catch (InvalidOperationException)
            {
            }
            catch (COMException)
            {
            }
        }

        if (best != HorizontalVerdict.Unknown && bestVisible > 0)
        {
            return best;
        }

        if (bestRawVerdict != HorizontalVerdict.Unknown)
        {
            return bestRawVerdict;
        }

        if (anyHorizontal)
        {
            return HorizontalVerdict.Horizontal;
        }

        return anyVertical ? HorizontalVerdict.Vertical : HorizontalVerdict.Unknown;
    }

    private static double Area(System.Windows.Rect rect) =>
        rect.IsEmpty ||
        double.IsNaN(rect.Width) ||
        double.IsNaN(rect.Height) ||
        double.IsInfinity(rect.Width) ||
        double.IsInfinity(rect.Height)
            ? 0.0
            : rect.Width * rect.Height;

    private static double IntersectArea(System.Windows.Rect element, System.Windows.Rect viewport)
    {
        if (element.IsEmpty || viewport.IsEmpty)
        {
            return 0.0;
        }

        var left = Math.Max(element.Left, viewport.Left);
        var top = Math.Max(element.Top, viewport.Top);
        var right = Math.Min(element.Right, viewport.Right);
        var bottom = Math.Min(element.Bottom, viewport.Bottom);
        if (right <= left || bottom <= top)
        {
            return 0.0;
        }

        return (right - left) * (bottom - top);
    }

    private sealed class Entry
    {
        public int Verdict = (int)HorizontalVerdict.Unknown;

        /// <summary>Caption observed when the current verdict was produced.</summary>
        public volatile string Title = string.Empty;

        public long SampledAt;
        public long RequestedAt;
        public volatile bool Pending;
    }
}
