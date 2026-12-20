using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using ThumbGlide.App.Interop;
using ThumbGlide.Core;

namespace ThumbGlide.App;

/// <summary>Tray shell around <see cref="WheelService"/>.</summary>
internal sealed class TrayApplication : ApplicationContext
{
    private const int ReloadDebounceMs = 400;
    private const int ReloadRetryMs = 250;
    private const int SelfWriteSuppressMs = 1_500;
    private const int WatchdogIntervalMs = 10_000;
    private const int WatchdogCooldownMs = 60_000;
    private const int MaxPauseSeconds = 24 * 60 * 60;

    private readonly Logger _log;
    private readonly WheelService _service;
    private readonly ThumbWheelGuard _thumbWheel;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _enabledItem;
    private readonly ToolStripMenuItem _resumeItem;
    private readonly ToolStripMenuItem _autoStartItem;
    private readonly IReadOnlyDictionary<string, ToolStripMenuItem> _profileItems;
    private readonly IReadOnlyDictionary<HorizontalFallbackMode, ToolStripMenuItem> _priorityItems;
    private readonly Icon _enabledIcon;
    private readonly Icon _disabledIcon;
    private readonly Control _marshal = new();
    private readonly string _configPath;
    private readonly FileSystemWatcher? _configWatcher;
    private readonly System.Threading.Timer _reloadTimer;
    private readonly System.Windows.Forms.Timer _watchdogTimer;
    private readonly System.Windows.Forms.Timer _pauseTimer;
    private readonly ConfigReloadTracker _reload = new();
    private ThumbGlideConfig _config;
    private NativeMethods.Point _lastCursor;
    private bool _cursorSeen;
    private bool _pauseActive;
    private bool _disposed;
    private long _pauseUntil;
    private long _lastWatchdogReinstall;

    private bool IsTemporarilyPaused => _pauseActive;

    private bool IsActive => _config.Enabled && !IsTemporarilyPaused;

    public TrayApplication(
        ThumbGlideConfig config,
        string configPath,
        Logger log,
        string? startupWarning = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);
        ArgumentNullException.ThrowIfNull(log);

        _config = config;
        _configPath = configPath;
        _log = log;
        _enabledIcon = TrayIconFactory.Create(enabled: true);
        _disabledIcon = TrayIconFactory.Create(enabled: false);
        _service = new WheelService(config, log);

        // Creating the handle on the UI thread lets other threads marshal
        // control-channel requests onto it later.
        _ = _marshal.Handle;

        try
        {
            _service.Install();
        }
        catch
        {
            _service.Dispose();
            _enabledIcon.Dispose();
            _disabledIcon.Dispose();
            throw;
        }

        // Native thumb-wheel reporting is what lets horizontal folding see the
        // wheel at all; the guard applies the configured policy in the
        // background so a slow or absent device never delays the tray.
        _thumbWheel = new ThumbWheelGuard(log);
        _thumbWheel.Apply(config);

        var menu = TrayMenu.Create(
            config,
            AutoStart.IsEnabled,
            new TrayMenuHandlers(
                SetEnabled: SetEnabled,
                SetProfile: SetProfile,
                SetPriority: SetPriority,
                PauseFor: PauseFor,
                Resume: () => ResumeFromPause(announce: true),
                ToggleAutoStart: ToggleAutoStart,
                ReloadConfig: ReloadConfig,
                OpenConfig: OpenConfig,
                ViewLog: ViewLog,
                Exit: ExitThread));

        _menu = menu.Strip;
        _enabledItem = menu.Enabled;
        _resumeItem = menu.Resume;
        _autoStartItem = menu.AutoStart;
        _profileItems = menu.Profiles;
        _priorityItems = menu.Priorities;

        _tray = new NotifyIcon
        {
            ContextMenuStrip = _menu,
            Icon = _enabledIcon,
            Text = "ThumbGlide",
            Visible = true,
            BalloonTipTitle = "ThumbGlide",
        };
        _tray.DoubleClick += (_, _) => SetEnabled(!IsActive);

        _watchdogTimer = new System.Windows.Forms.Timer { Interval = WatchdogIntervalMs };
        _watchdogTimer.Tick += (_, _) => CheckHookWatchdog();
        _watchdogTimer.Start();

        _pauseTimer = new System.Windows.Forms.Timer { Interval = 1_000 };
        _pauseTimer.Tick += (_, _) => UpdatePauseState();

        _reload.MarkApplied(ReadConfigText(_configPath));
        _reloadTimer = new System.Threading.Timer(OnReloadTimer, null, Timeout.Infinite, Timeout.Infinite);
        try
        {
            _configWatcher = CreateConfigWatcher(_configPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _configWatcher = null;
            _log.Warn($"Config auto-reload unavailable: {exception.Message}");
        }

        UpdateStatus();
        _log.Info("Tray application started.");

        if (!string.IsNullOrWhiteSpace(startupWarning))
        {
            ShowBalloon($"Configuration problem: {startupWarning}", ToolTipIcon.Warning);
        }
    }

    /// <summary>Handles <c>--quit</c> from another process.</summary>
    public void RequestExit()
    {
        if (_disposed || !_marshal.IsHandleCreated)
        {
            return;
        }

        _marshal.BeginInvoke(new Action(ExitThread));
    }

    /// <summary>Handles a second launch: tell the user where the tray icon is.</summary>
    public void RequestStatus()
    {
        if (_disposed || !_marshal.IsHandleCreated)
        {
            return;
        }

        _marshal.BeginInvoke(new Action(() =>
            ShowBalloon("ThumbGlide is already running. Use the notification area icon.", ToolTipIcon.Info)));
    }

    /// <summary>
    /// Single-line counters for <c>--status</c>.
    /// </summary>
    public string StatusReport() => StatusLine.Describe(
        IsTemporarilyPaused ? _config with { Enabled = false } : _config,
        _service,
        _thumbWheel);

    /// <summary>Handles a pause request from another process (<c>--pause</c>).</summary>
    public void RequestPause(int seconds)
    {
        if (_disposed || !_marshal.IsHandleCreated)
        {
            return;
        }

        _marshal.BeginInvoke(new Action(() =>
        {
            if (seconds <= 0)
            {
                ResumeFromPause(announce: true);
            }
            else
            {
                PauseFor(seconds);
            }
        }));
    }

    private void PauseFor(int seconds)
    {
        if (_disposed)
        {
            return;
        }

        seconds = Math.Clamp(seconds, 1, MaxPauseSeconds);
        _pauseActive = true;
        _pauseUntil = Environment.TickCount64 + seconds * 1000L;
        _pauseTimer.Start();
        ApplyServiceConfig(_config);
        UpdateStatus();
        _log.Info($"Wheel acceleration paused for {seconds} seconds.");
        ShowBalloon(
            $"Wheel acceleration paused for {TrayMenu.DescribeDuration(seconds)}. " +
            "Use Pause > Resume now or double-click the tray icon to resume early.",
            ToolTipIcon.Info);
    }

    private void UpdatePauseState()
    {
        if (!_pauseActive)
        {
            _pauseTimer.Stop();
            return;
        }

        var remaining = _pauseUntil - Environment.TickCount64;
        if (remaining <= 0)
        {
            ResumeFromPause(announce: false);
            return;
        }

        var seconds = (int)Math.Ceiling(remaining / 1000.0);
        _resumeItem.Text = $"Resume &now ({seconds}s)";
        _resumeItem.AccessibleName = $"Resume now ({seconds} seconds)";
        UpdateTrayText();
    }

    private void ResumeFromPause(bool announce)
    {
        if (!_pauseActive)
        {
            return;
        }

        _pauseActive = false;
        _pauseUntil = 0;
        _pauseTimer.Stop();
        ApplyServiceConfig(_config);
        UpdateStatus();
        _log.Info("Wheel acceleration resumed.");
        if (announce)
        {
            ShowBalloon(
                _config.Enabled
                    ? "Wheel acceleration resumed."
                    : "The temporary pause ended, but acceleration is still disabled.",
                ToolTipIcon.Info);
        }
    }

    /// <summary>
    /// Repairs a hook Windows silently removed. Cursor movement is the evidence
    /// that the user is using the mouse, so an idle or keyboard-only session
    /// never triggers a reinstall.
    /// </summary>
    private void CheckHookWatchdog()
    {
        if (_disposed)
        {
            return;
        }

        var mouseMoved = false;
        if (NativeMethods.GetCursorPos(out var cursor))
        {
            mouseMoved = !_cursorSeen || cursor.X != _lastCursor.X || cursor.Y != _lastCursor.Y;
            _lastCursor = cursor;
            _cursorSeen = true;
        }

        var now = Environment.TickCount64;
        if (!HookWatchdog.ShouldReinstall(
                _service.IsInstalled,
                now,
                _service.HookActivityMilliseconds,
                mouseMoved))
        {
            return;
        }

        if (_lastWatchdogReinstall != 0 && now - _lastWatchdogReinstall < WatchdogCooldownMs)
        {
            return;
        }

        _lastWatchdogReinstall = now;
        if (_service.TryReinstall(out var error))
        {
            UpdateStatus();
        }
        else
        {
            ShowBalloon($"The mouse hook could not be reinstalled: {error}", ToolTipIcon.Error);
        }
    }

    private void ApplyServiceConfig(ThumbGlideConfig config) =>
        _service.ApplyConfig(IsTemporarilyPaused ? config with { Enabled = false } : config);

    private static string FormatRemaining(long milliseconds)
    {
        var seconds = Math.Max(0, (int)Math.Ceiling(milliseconds / 1000.0));
        return seconds >= 60 ? $"{seconds / 60}:{seconds % 60:00}" : $"{seconds}s";
    }

    private void SetEnabled(bool enabled)
    {
        if (_config.Enabled == enabled && !IsTemporarilyPaused)
        {
            _enabledItem.Checked = enabled;
            return;
        }

        if (_pauseActive)
        {
            _pauseActive = false;
            _pauseUntil = 0;
            _pauseTimer.Stop();
        }

        _config = _config with { Enabled = enabled };
        ApplyServiceConfig(_config);
        Persist("enabled", enabled ? "true" : "false");
        UpdateStatus();
        _log.Info(enabled ? "Acceleration enabled." : "Acceleration disabled.");
    }

    private void SetProfile(string name)
    {
        var profile = AccelerationProfiles.Find(name);
        if (profile is null)
        {
            return;
        }

        _config = _config with { Profile = profile.Name };
        ApplyServiceConfig(_config);
        Persist("profile", profile.Name);
        UpdateStatus();
    }

    /// <summary>
    /// Switches the thumb wheel between horizontal and vertical priority without
    /// editing the config by hand. Persists as <c>hscroll_fallback</c>.
    /// </summary>
    private void SetPriority(HorizontalFallbackMode mode)
    {
        if (_config.HorizontalFallback == mode)
        {
            UpdateStatus();
            return;
        }

        _config = _config with { HorizontalFallback = mode };
        ApplyServiceConfig(_config);
        _thumbWheel.Apply(_config);
        Persist("hscroll_fallback", FormatFallback(mode));
        UpdateStatus();
        _log.Info($"Thumb wheel priority set to {FormatFallback(mode)}.");
    }

    private static string FormatFallback(HorizontalFallbackMode mode) => mode switch
    {
        HorizontalFallbackMode.Always => "always",
        HorizontalFallbackMode.Auto => "auto",
        _ => "off",
    };

    private void ToggleAutoStart()
    {
        try
        {
            AutoStart.SetEnabled(!AutoStart.IsEnabled);
            _log.Info(AutoStart.IsEnabled ? "Autostart enabled." : "Autostart disabled.");
            UpdateStatus();
        }
        catch (Exception exception)
        {
            _log.Error("Could not change autostart", exception);
            ShowBalloon($"Could not change autostart: {exception.Message}", ToolTipIcon.Warning);
            UpdateStatus();
        }
    }

    private FileSystemWatcher CreateConfigWatcher(string path)
    {
        var directory = Path.GetDirectoryName(path);
        var fileName = Path.GetFileName(path);
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName))
        {
            throw new ArgumentException("The configuration path needs a directory and file name.", nameof(path));
        }

        var watcher = new FileSystemWatcher(directory, fileName)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size |
                NotifyFilters.FileName | NotifyFilters.CreationTime,
        };
        watcher.Changed += (_, _) => ScheduleReload();
        watcher.Created += (_, _) => ScheduleReload();
        watcher.Renamed += (_, _) => ScheduleReload();
        watcher.Error += (_, eventArgs) =>
        {
            _log.Warn($"Config watcher error: {eventArgs.GetException().Message}");
            ScheduleReload();
        };

        try
        {
            watcher.EnableRaisingEvents = true;
        }
        catch
        {
            watcher.Dispose();
            throw;
        }

        return watcher;
    }

    private static string ReadConfigText(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Debounces editor save sequences (temporary files, rename-on-save) into a
    /// single reload.
    /// </summary>
    private void ScheduleReload()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _reloadTimer.Change(ReloadDebounceMs, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void OnReloadTimer(object? state)
    {
        if (_disposed || !_marshal.IsHandleCreated)
        {
            return;
        }

        try
        {
            _marshal.BeginInvoke(new Action(ApplyExternalConfig));
        }
        catch (InvalidOperationException)
        {
            // The handle is gone; the message loop is shutting down.
        }
    }

    /// <summary>
    /// Applies a config edited outside the app. Runs on the UI thread; a partial
    /// write is retried a few times before the previous settings are kept.
    /// </summary>
    private void ApplyExternalConfig()
    {
        if (_disposed || _reload.IsSuppressed(Environment.TickCount64))
        {
            return;
        }

        string text;
        try
        {
            text = File.ReadAllText(_configPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            RetryReload(exception.Message);
            return;
        }

        if (_reload.IsUnchanged(text))
        {
            _reload.ResetFailures();
            return;
        }

        ThumbGlideConfig config;
        try
        {
            config = ThumbGlideConfig.Parse(text);
        }
        catch (ConfigException exception)
        {
            if (RetryReload(exception.Message))
            {
                ShowBalloon($"Configuration error: {exception.Message}", ToolTipIcon.Warning);
            }

            return;
        }

        _reload.MarkApplied(text);
        _config = config;
        ApplyServiceConfig(config);
        _thumbWheel.Apply(config);
        UpdateStatus();
        _log.Info("Configuration reloaded automatically from disk.");
    }

    private bool RetryReload(string? reason = null)
    {
        if (_disposed)
        {
            return false;
        }

        if (!_reload.RegisterFailure())
        {
            _reload.ResetFailures();
            _log.Warn(
                "Configuration reload failed; keeping previous settings" +
                (string.IsNullOrEmpty(reason) ? "." : $": {reason}"));
            return true;
        }

        try
        {
            _reloadTimer.Change(ReloadRetryMs, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
        }

        return false;
    }

    private void ReloadConfig()
    {
        try
        {
            var text = File.ReadAllText(_configPath);
            var config = ThumbGlideConfig.Parse(text);
            _config = config;
            _reload.MarkApplied(text);
            ApplyServiceConfig(config);
            _thumbWheel.Apply(config);
            UpdateStatus();
            _log.Info("Configuration reloaded from disk.");
        }
        catch (Exception exception)
        {
            _log.Error("Configuration reload failed; keeping previous settings", exception);
            ShowBalloon($"Configuration error: {exception.Message}", ToolTipIcon.Error);
        }
    }

    private void OpenConfig()
    {
        try
        {
            var path = AppPaths.EnsureConfig();
            OpenInNotepad(path);
        }
        catch (Exception exception)
        {
            _log.Error("Could not open the configuration file", exception);
            ShowBalloon($"Could not open the configuration file: {exception.Message}", ToolTipIcon.Warning);
        }
    }

    private void ViewLog()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogDirectory);
            if (!File.Exists(AppPaths.LogFile))
            {
                File.WriteAllText(AppPaths.LogFile, string.Empty);
            }

            OpenInNotepad(AppPaths.LogFile);
        }
        catch (Exception exception)
        {
            ShowBalloon($"Could not open the log file: {exception.Message}", ToolTipIcon.Warning);
        }
    }

    private static void OpenInNotepad(string path)
    {
        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    private void Persist(string key, string value)
    {
        try
        {
            var text = File.Exists(_configPath)
                ? File.ReadAllText(_configPath)
                : ThumbGlideConfig.DefaultFileText;
            var updated = ConfigDocument.UpdateKey(text, key, value);

            // The watcher would otherwise apply our own write a moment later
            // and reset the acceleration state for no reason.
            _reload.Suppress(Environment.TickCount64, SelfWriteSuppressMs);
            File.WriteAllText(_configPath, updated);
            _reload.MarkApplied(updated);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log.Error($"Could not save '{key}' to the configuration file", exception);
            ShowBalloon($"Could not save the configuration: {exception.Message}", ToolTipIcon.Warning);
        }
    }

    private void UpdateStatus()
    {
        UpdateTrayText();
        _tray.Icon = IsActive ? _enabledIcon : _disabledIcon;
        _enabledItem.Checked = _config.Enabled;
        _resumeItem.Enabled = IsTemporarilyPaused;

        if (IsTemporarilyPaused)
        {
            var seconds = (int)Math.Ceiling(Math.Max(0, _pauseUntil - Environment.TickCount64) / 1000.0);
            _resumeItem.Text = $"Resume &now ({seconds}s)";
            _resumeItem.AccessibleName = $"Resume now ({seconds} seconds)";
        }
        else
        {
            _resumeItem.Text = "&Resume now";
            _resumeItem.AccessibleName = "Resume now";
        }

        foreach (var (name, item) in _profileItems)
        {
            item.Checked = string.Equals(name, _config.Profile, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var (mode, item) in _priorityItems)
        {
            item.Checked = _config.HorizontalFallback == mode;
        }

        _autoStartItem.Checked = AutoStart.IsEnabled;
    }

    private void UpdateTrayText()
    {
        var state = IsTemporarilyPaused
            ? $"paused {FormatRemaining(_pauseUntil - Environment.TickCount64)}"
            : _config.Enabled ? "enabled" : "paused";
        _tray.Text = $"ThumbGlide — {_config.Profile} ({state})";
    }

    private void ShowBalloon(string message, ToolTipIcon icon)
    {
        if (_disposed)
        {
            return;
        }

        var text = message.Length > 250 ? message[..250] : message;
        _tray.BalloonTipTitle = "ThumbGlide";
        _tray.BalloonTipText = text;
        _tray.BalloonTipIcon = icon;
        _tray.ShowBalloonTip(5000);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _watchdogTimer.Stop();
            _watchdogTimer.Dispose();
            _pauseTimer.Stop();
            _pauseTimer.Dispose();
            _configWatcher?.Dispose();
            _reloadTimer.Dispose();
            _tray.Visible = false;
            _thumbWheel.Dispose();
            _service.Dispose();
            _tray.Dispose();
            _menu.Dispose();
            _marshal.Dispose();
            _enabledIcon.Dispose();
            _disabledIcon.Dispose();
            _log.Info("Tray application disposed.");
        }

        base.Dispose(disposing);
    }
}

