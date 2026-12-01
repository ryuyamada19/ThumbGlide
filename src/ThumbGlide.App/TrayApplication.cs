using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using ThumbGlide.Core;

namespace ThumbGlide.App;

/// <summary>Tray shell around <see cref="WheelService"/>.</summary>
internal sealed class TrayApplication : ApplicationContext
{
    private const int ReloadDebounceMs = 400;
    private const int ReloadRetryMs = 250;
    private const int MaxReloadRetries = 3;
    private const int SelfWriteSuppressMs = 1_500;

    private readonly Logger _log;
    private readonly WheelService _service;
    private readonly ThumbWheelGuard _thumbWheel;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _enabledItem;
    private readonly ToolStripMenuItem _profileItem;
    private readonly ToolStripMenuItem _thumbWheelItem;
    private readonly ToolStripMenuItem _autoStartItem;
    private readonly Dictionary<string, ToolStripMenuItem> _profileItems = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<HorizontalFallbackMode, ToolStripMenuItem> _priorityItems = new();
    private readonly Icon _enabledIcon;
    private readonly Icon _disabledIcon;
    private readonly Control _marshal = new();
    private readonly string _configPath;
    private readonly FileSystemWatcher? _configWatcher;
    private readonly System.Threading.Timer _reloadTimer;
    private string _lastAppliedText;
    private long _ignoreWatcherUntil;
    private int _reloadAttempts;
    private ThumbGlideConfig _config;
    private bool _disposed;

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

        _enabledItem = new ToolStripMenuItem("Enabled")
        {
            CheckOnClick = true,
            Checked = config.Enabled,
            ToolTipText = "Pause or resume wheel acceleration.",
        };
        _enabledItem.Click += (_, _) => SetEnabled(_enabledItem.Checked);

        _profileItem = new ToolStripMenuItem("Profile");
        _profileItem.DropDown.ShowItemToolTips = true;
        foreach (var profile in AccelerationProfiles.All)
        {
            var item = new ToolStripMenuItem(profile.Name)
            {
                ToolTipText = profile.Description,
                Checked = string.Equals(profile.Name, config.Profile, StringComparison.OrdinalIgnoreCase),
            };
            item.Click += (_, _) => SetProfile(profile.Name);
            _profileItems[profile.Name] = item;
            _profileItem.DropDownItems.Add(item);
        }

        _thumbWheelItem = new ToolStripMenuItem("Thumb wheel priority");
        _thumbWheelItem.DropDown.ShowItemToolTips = true;
        AddPriorityItem(
            HorizontalFallbackMode.Off,
            "Horizontal only",
            "Never fold: the thumb wheel always scrolls sideways, including in Firefox.");
        AddPriorityItem(
            HorizontalFallbackMode.Auto,
            "Horizontal when possible",
            "Scroll sideways where the page supports it and fold to vertical elsewhere. " +
            "Apps in hscroll_fold_apps (Firefox) still fold.");
        AddPriorityItem(
            HorizontalFallbackMode.Always,
            "Vertical always",
            "Always scroll the page down, even where it could scroll sideways.");

        _autoStartItem = new ToolStripMenuItem("Start with Windows") { Checked = AutoStart.IsEnabled };
        _autoStartItem.Click += (_, _) => ToggleAutoStart();

        _menu = new ContextMenuStrip { ShowItemToolTips = true };
        _menu.Items.AddRange(
        [
            _enabledItem,
            _profileItem,
            _thumbWheelItem,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Reload config", null, (_, _) => ReloadConfig()),
            new ToolStripMenuItem("Open config file", null, (_, _) => OpenConfig()),
            new ToolStripMenuItem("View log", null, (_, _) => ViewLog()),
            _autoStartItem,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, (_, _) => ExitThread()),
        ]);

        _tray = new NotifyIcon
        {
            ContextMenuStrip = _menu,
            Icon = _enabledIcon,
            Text = "ThumbGlide",
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => SetEnabled(!_config.Enabled);

        _lastAppliedText = ReadConfigText(_configPath);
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
    public string StatusReport() => StatusLine.Describe(_config, _service, _thumbWheel);

    private void SetEnabled(bool enabled)
    {
        if (_config.Enabled == enabled)
        {
            _enabledItem.Checked = enabled;
            return;
        }

        _config = _config with { Enabled = enabled };
        _service.ApplyConfig(_config);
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
        _service.ApplyConfig(_config);
        Persist("profile", profile.Name);
        UpdateStatus();
    }

    private void AddPriorityItem(HorizontalFallbackMode mode, string text, string toolTip)
    {
        var item = new ToolStripMenuItem(text)
        {
            ToolTipText = toolTip,
            Checked = _config.HorizontalFallback == mode,
        };
        item.Click += (_, _) => SetPriority(mode);
        _priorityItems[mode] = item;
        _thumbWheelItem.DropDownItems.Add(item);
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
        _service.ApplyConfig(_config);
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
        if (_disposed || Environment.TickCount64 < _ignoreWatcherUntil)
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

        if (string.Equals(text, _lastAppliedText, StringComparison.Ordinal))
        {
            _reloadAttempts = 0;
            return;
        }

        ThumbGlideConfig config;
        try
        {
            config = ThumbGlideConfig.Parse(text);
        }
        catch (ConfigException exception)
        {
            if (_reloadAttempts < MaxReloadRetries)
            {
                RetryReload();
                return;
            }

            _reloadAttempts = 0;
            _log.Warn($"Configuration reload failed; keeping previous settings: {exception.Message}");
            ShowBalloon($"Configuration error: {exception.Message}", ToolTipIcon.Warning);
            return;
        }

        _reloadAttempts = 0;
        _lastAppliedText = text;
        _config = config;
        _service.ApplyConfig(config);
        _thumbWheel.Apply(config);
        UpdateStatus();
        _log.Info("Configuration reloaded automatically from disk.");
    }

    private void RetryReload(string? reason = null)
    {
        if (_disposed)
        {
            return;
        }

        ++_reloadAttempts;
        if (_reloadAttempts > MaxReloadRetries)
        {
            _reloadAttempts = 0;
            _log.Warn(
                "Configuration reload failed; keeping previous settings" +
                (string.IsNullOrEmpty(reason) ? "." : $": {reason}"));
            return;
        }

        try
        {
            _reloadTimer.Change(ReloadRetryMs, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void ReloadConfig()
    {
        try
        {
            var text = File.ReadAllText(_configPath);
            var config = ThumbGlideConfig.Parse(text);
            _config = config;
            _lastAppliedText = text;
            _reloadAttempts = 0;
            _service.ApplyConfig(config);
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
            _ignoreWatcherUntil = Environment.TickCount64 + SelfWriteSuppressMs;
            File.WriteAllText(_configPath, updated);
            _lastAppliedText = updated;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log.Error($"Could not save '{key}' to the configuration file", exception);
            ShowBalloon($"Could not save the configuration: {exception.Message}", ToolTipIcon.Warning);
        }
    }

    private void UpdateStatus()
    {
        _tray.Text = $"ThumbGlide — {_config.Profile} ({( _config.Enabled ? "enabled" : "paused")})";
        _tray.Icon = _config.Enabled ? _enabledIcon : _disabledIcon;
        _enabledItem.Checked = _config.Enabled;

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

    private void ShowBalloon(string message, ToolTipIcon icon)
    {
        if (_disposed)
        {
            return;
        }

        var text = message.Length > 250 ? message[..250] : message;
        _tray.ShowBalloonTip(5000, "ThumbGlide", text, icon);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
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

