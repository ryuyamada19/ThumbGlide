using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ThumbGlide.App.Interop;
using ThumbGlide.Core;

namespace ThumbGlide.App;

/// <summary>
/// Owns the low-level mouse hook and applies the wheel model. Everything the
/// user did not intend to scroll is passed through untouched.
/// </summary>
internal sealed class WheelService : IDisposable
{
    private static readonly double MicrosecondsPerTick = 1_000_000.0 / Stopwatch.Frequency;

    private readonly Logger _log;
    private readonly WheelInjector _injector;
    private readonly NativeMethods.LowLevelMouseProc _hookCallback;
    private readonly ScrollAbilitySampler _scrollAbility;
    private readonly TitleRuleCache _titleRules;
    private ThumbGlideConfig _config;
    private WheelTransformer _vertical;
    private WheelTransformer _horizontal;
    private IntPtr _hook;
    private bool _disposed;
    private long _lastInjectionFailureTimestamp;
    private long _lastCallbackFailureTimestamp;
    private long _hookActivityTimestamp;
    private int _hookReinstalls;
    private int _lastVerdict = (int)HorizontalVerdict.Unknown;

    public WheelService(ThumbGlideConfig config, Logger log)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(log);

        _log = log;
        // Injection happens on the injector's own thread: calling SendInput
        // from the hook thread deadlocks inside the input system.
        _injector = new WheelInjector(LogInjectionFailure);
        _hookCallback = OnMouse;
        _config = config;
        _vertical = CreateTransformer(config, config.Profile);
        _horizontal = CreateTransformer(config, config.EffectiveHorizontalProfile);
        _scrollAbility = new ScrollAbilitySampler(log);
        _scrollAbility.Configure(config);
        _titleRules = new TitleRuleCache(log);
        _titleRules.Configure(config);
    }

    public bool IsInstalled => _hook != IntPtr.Zero;

    /// <summary>
    /// Tick count of the last hook callback. The watchdog compares it with
    /// cursor movement to detect a hook Windows silently removed.
    /// </summary>
    public long HookActivityMilliseconds => Volatile.Read(ref _hookActivityTimestamp);

    /// <summary>How many times the watchdog reinstalled the hook.</summary>
    public int HookReinstalls => Volatile.Read(ref _hookReinstalls);

    public long TransformedPackets { get; private set; }

    public long SuppressedPackets { get; private set; }

    public long PassedThroughPackets { get; private set; }

    /// <summary>How often horizontal input was folded into vertical scrolling.</summary>
    public long FoldedHorizontalPackets { get; private set; }

    /// <summary>Wheel input that arrived pre-injected (vendor driver or touchpad).</summary>
    public long DriverInjectedPackets { get; private set; }

    public long InjectionFailures => _injector.FailedPackets;

    /// <summary>Last horizontal-scrollability verdict used by the hook.</summary>
    public HorizontalVerdict LastVerdict => (HorizontalVerdict)Volatile.Read(ref _lastVerdict);

    /// <summary>State of the UI Automation sampler, for <c>--status</c>.</summary>
    public string ScrollProbeState => _scrollAbility.State;

    /// <summary>Installs the hook on the calling thread, which must pump messages.</summary>
    public void Install()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_hook != IntPtr.Zero)
        {
            return;
        }

        InstallHook();
        Volatile.Write(ref _hookActivityTimestamp, Environment.TickCount64);

        _log.Info(
            $"Mouse hook installed (profile={_config.Profile}, " +
            $"hscroll_profile={_config.EffectiveHorizontalProfile}, enabled={_config.Enabled}, " +
            $"fine_output={_config.FineOutput}, ctrl_wheel={Format(_config.CtrlWheel)}, " +
            $"hscroll_fallback={Format(_config.HorizontalFallback)}, " +
            $"hscroll_probe={Format(_config.HorizontalProbe)}).");
    }

    private void InstallHook()
    {
        _hook = NativeMethods.SetWindowsHookEx(
            NativeMethods.WhMouseLl,
            _hookCallback,
            NativeMethods.GetModuleHandle(null),
            0);

        if (_hook == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowsHookEx(WH_MOUSE_LL) failed");
        }
    }

    /// <summary>
    /// Replaces the hook after the watchdog suspects Windows removed it. A
    /// duplicate hook is harmless: events this process injects carry
    /// <see cref="WheelInjector.InjectTag"/> and are passed through, so only
    /// the first callback transforms a physical event.
    /// </summary>
    public bool TryReinstall(out string error)
    {
        if (_disposed)
        {
            error = "the service is disposed";
            return false;
        }

        var previous = _hook;
        _hook = IntPtr.Zero;
        if (previous != IntPtr.Zero && !NativeMethods.UnhookWindowsHookEx(previous))
        {
            // A silently removed hook has an invalid handle, so this is
            // expected in exactly the case the watchdog is trying to repair.
            _log.Warn(
                "Could not remove the previous mouse hook " +
                $"({new Win32Exception(Marshal.GetLastWin32Error()).Message}); installing a replacement anyway.");
        }

        try
        {
            InstallHook();
        }
        catch (Win32Exception exception)
        {
            error = exception.Message;
            _log.Error("Mouse hook reinstall failed", exception);
            return false;
        }

        Volatile.Write(ref _hookActivityTimestamp, Environment.TickCount64);
        Interlocked.Increment(ref _hookReinstalls);
        error = string.Empty;
        _log.Warn("Mouse hook was reinstalled because it stopped reporting input.");
        return true;
    }

    /// <summary>
    /// Replaces the model and state without touching the hook. Used for config
    /// reloads and tray changes; acceleration always restarts from the floor.
    /// </summary>
    public void ApplyConfig(ThumbGlideConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var profile = AccelerationProfiles.Find(config.Profile)
            ?? throw new ConfigException($"unknown profile '{config.Profile}'");

        _config = config;
        _vertical = CreateTransformer(config, config.Profile);
        _horizontal = CreateTransformer(config, config.EffectiveHorizontalProfile);
        _scrollAbility.Configure(config);
        _titleRules.Configure(config);
        _log.Info(
            $"Configuration applied (profile={profile.Name}, hscroll_profile={config.EffectiveHorizontalProfile}, " +
            $"enabled={config.Enabled}, fine_output={config.FineOutput}, ctrl_wheel={Format(config.CtrlWheel)}, " +
            $"hscroll_fallback={Format(config.HorizontalFallback)}, " +
            $"hscroll_probe={Format(config.HorizontalProbe)}).");
    }

    private static WheelTransformer CreateTransformer(ThumbGlideConfig config, string profileName)
    {
        var profile = AccelerationProfiles.Find(profileName)
            ?? throw new ConfigException($"unknown profile '{profileName}'");
        return new WheelTransformer(profile.Velocity, config.FineOutput);
    }

    private static string Format(ModifierWheelBehavior behavior) =>
        behavior == ModifierWheelBehavior.Passthrough ? "passthrough" : "accelerate";

    private static string Format(HorizontalFallbackMode mode) => mode switch
    {
        HorizontalFallbackMode.Always => "always",
        HorizontalFallbackMode.Auto => "auto",
        _ => "off",
    };

    private static string Format(HorizontalProbeMode mode) =>
        mode == HorizontalProbeMode.Uia ? "uia" : "basic";

    /// <summary>
    /// Classifies the focused surface. Classic controls answer through Win32
    /// scroll ranges; Chromium/Electron windows answer through the background
    /// UI Automation cache. Anything else stays unknown, and
    /// <see cref="HorizontalPolicy"/> leaves unknown surfaces horizontal.
    /// </summary>
    private HorizontalVerdict DetermineVerdict(IntPtr foreground)
    {
        var verdict = ScrollRangeProbe.Probe(ScrollRangeProbe.ForegroundFocusWindow());
        if (verdict == HorizontalVerdict.Unknown &&
            _config.HorizontalProbe == HorizontalProbeMode.Uia &&
            ScrollRangeProbe.IsChromium(foreground))
        {
            verdict = _scrollAbility.Get(foreground);
        }

        return verdict;
    }

    private IntPtr OnMouse(int nCode, IntPtr wParam, IntPtr lParam)
    {
        Volatile.Write(ref _hookActivityTimestamp, Environment.TickCount64);
        try
        {
            return ProcessHookEvent(nCode, wParam, lParam);
        }
        catch (Exception exception)
        {
            LogCallbackFailure(exception);
            return Next(nCode, wParam, lParam);
        }
    }

    private IntPtr ProcessHookEvent(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0 || !_config.Enabled)
        {
            return Next(nCode, wParam, lParam);
        }

        var message = unchecked((int)wParam.ToInt64());
        if (message is not (NativeMethods.WmMouseWheel or NativeMethods.WmMouseHWheel))
        {
            return Next(nCode, wParam, lParam);
        }

        var info = Marshal.PtrToStructure<NativeMethods.MouseLowLevelHookStruct>(lParam);

        // Only input this process injected is ignored. Checking the
        // LLMHF_INJECTED flag alone is wrong: mouse vendor software (Logitech,
        // Razer, ...) and precision-touchpad drivers deliver wheel input through
        // SendInput too, so that flag would silently disable acceleration for
        // every one of those devices. The extra-info tag is unambiguous.
        if (info.ExtraInfo == WheelInjector.InjectTag)
        {
            ++PassedThroughPackets;
            return Next(nCode, wParam, lParam);
        }

        var delta = unchecked((short)(info.MouseData >> 16));
        if (delta == 0)
        {
            return Next(nCode, wParam, lParam);
        }

        // Not ours, but synthetic: a mouse vendor driver or a precision
        // touchpad. Count it so --status can show where the input came from.
        if ((info.Flags & NativeMethods.LlmhfInjected) != 0)
        {
            ++DriverInjectedPackets;
        }

        // The source axis selects the profile and its state; folding only
        // changes which axis is injected. Keeping them separate stops a fast
        // thumb-wheel burst from accelerating the vertical wheel and vice versa.
        var sourceHorizontal = message == NativeMethods.WmMouseHWheel;
        var outputHorizontal = sourceHorizontal;
        var mappedDelta = (int)delta;

        // A thumb wheel is horizontal-only, so it does nothing on a page that
        // cannot scroll sideways. Fold it into vertical scrolling there, with
        // right mapping to down (the same direction as Shift+wheel). Unknown
        // surfaces keep horizontal behaviour: hijacking a working wheel is
        // worse than leaving a dead one alone. hscroll_fold_apps is the
        // deliberate exception for surfaces that cannot be classified at all;
        // hscroll_keep_titles is the per-tab exception inside such an app.
        if (sourceHorizontal && _config.HorizontalFallback != HorizontalFallbackMode.Off)
        {
            var foreground = NativeMethods.GetForegroundWindow();
            var processName = _config.HorizontalApps.Count > 0 || _config.HorizontalFoldApps.Count > 0
                ? ScrollRangeProbe.ProcessName(foreground)
                : null;
            var keepsHorizontal =
                _config.KeepsHorizontal(processName) ||
                _titleRules.KeepsHorizontal(foreground);
            var foldsHorizontal = !keepsHorizontal && _config.FoldsHorizontal(processName);

            var verdict = keepsHorizontal
                ? HorizontalVerdict.Unknown
                : foldsHorizontal || _config.HorizontalFallback == HorizontalFallbackMode.Always
                    ? HorizontalVerdict.Vertical
                    : DetermineVerdict(foreground);

            Volatile.Write(ref _lastVerdict, (int)verdict);

            if (HorizontalPolicy.ShouldFold(
                _config.HorizontalFallback,
                verdict,
                keepsHorizontal,
                foldsHorizontal))
            {
                mappedDelta = -mappedDelta;
                outputHorizontal = false;
                ++FoldedHorizontalPackets;
            }
        }

        if (!outputHorizontal &&
            _config.CtrlWheel == ModifierWheelBehavior.Passthrough &&
            IsControlDown())
        {
            ++PassedThroughPackets;
            return Next(nCode, wParam, lParam);
        }

        var timestampUs = (long)(Stopwatch.GetTimestamp() * MicrosecondsPerTick);
        Span<int> deltas = stackalloc int[WheelTransformer.DefaultMaxEventsPerInput];
        var transformer = sourceHorizontal ? _horizontal : _vertical;
        var count = transformer.Transform(mappedDelta, timestampUs, deltas);

        if (count == 0)
        {
            // Deliberately accumulated; swallowing is the intended behaviour.
            ++SuppressedPackets;
            return (IntPtr)1;
        }

        if (_injector.TryEnqueue(deltas[..count].ToArray(), (short)mappedDelta, outputHorizontal))
        {
            ++TransformedPackets;
            ++SuppressedPackets;
            return (IntPtr)1;
        }

        // Fail open: the queue is saturated or shutting down, so let the
        // physical event continue unmodified.
        LogInjectionFailure(0);
        return Next(nCode, wParam, lParam);
    }

    private IntPtr Next(int nCode, IntPtr wParam, IntPtr lParam) =>
        NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);

    private static bool IsControlDown() => (NativeMethods.GetAsyncKeyState(NativeMethods.VkControl) & 0x8000) != 0;

    private void LogInjectionFailure(int error)
    {
        var now = Stopwatch.GetTimestamp();
        if (_lastInjectionFailureTimestamp != 0 &&
            Stopwatch.GetElapsedTime(_lastInjectionFailureTimestamp).TotalSeconds < 60.0)
        {
            return;
        }

        _lastInjectionFailureTimestamp = now;
        var detail = error == 0
            ? "the injection queue is full"
            : new Win32Exception(error).Message;
        _log.Warn(
            $"Wheel injection failed ({detail}); the original event was passed through. " +
            "Elevated foreground windows require running ThumbGlide as administrator.");
    }

    private void LogCallbackFailure(Exception exception)
    {
        var now = Stopwatch.GetTimestamp();
        if (_lastCallbackFailureTimestamp != 0 &&
            Stopwatch.GetElapsedTime(_lastCallbackFailureTimestamp).TotalSeconds < 60.0)
        {
            return;
        }

        _lastCallbackFailureTimestamp = now;
        _log.Error("Mouse hook callback failed; event passed through", exception);
    }

    /// <summary>Checks whether the session allows a low-level mouse hook.</summary>
    public static bool TryProbe(out string error)
    {
        NativeMethods.LowLevelMouseProc callback = static (nCode, wParam, lParam) =>
            NativeMethods.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);

        var hook = NativeMethods.SetWindowsHookEx(
            NativeMethods.WhMouseLl,
            callback,
            NativeMethods.GetModuleHandle(null),
            0);

        if (hook == IntPtr.Zero)
        {
            error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            return false;
        }

        NativeMethods.UnhookWindowsHookEx(hook);
        GC.KeepAlive(callback);
        error = string.Empty;
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Volatile.Write(ref _hookActivityTimestamp, 0);
        if (_hook != IntPtr.Zero)
        {
            if (NativeMethods.UnhookWindowsHookEx(_hook))
            {
                _log.Info("Mouse hook removed.");
            }
            else
            {
                _log.Warn($"UnhookWindowsHookEx failed ({new Win32Exception(Marshal.GetLastWin32Error()).Message}).");
            }

            _hook = IntPtr.Zero;
        }

        _injector.Dispose();
        _scrollAbility.Dispose();
        _titleRules.Dispose();
    }
}
