using System.Windows.Forms;
using ThumbGlide.Core;

namespace ThumbGlide.App;

/// <summary>
/// Callbacks raised by <see cref="TrayMenu"/>. Passing them in keeps the menu
/// constructible without a tray icon, a hook or a message loop, so the
/// accessibility tests can inspect the real item tree.
/// </summary>
internal sealed record TrayMenuHandlers(
    Action<bool> SetEnabled,
    Action<string> SetProfile,
    Action<HorizontalFallbackMode> SetPriority,
    Action<int> PauseFor,
    Action Resume,
    Action ToggleAutoStart,
    Action ReloadConfig,
    Action OpenConfig,
    Action ViewLog,
    Action Exit);

/// <summary>
/// Builds the tray menu tree and exposes the items the application updates at
/// runtime.
/// </summary>
internal sealed class TrayMenu
{
    private TrayMenu(
        ContextMenuStrip strip,
        ToolStripMenuItem enabled,
        ToolStripMenuItem profile,
        ToolStripMenuItem priority,
        ToolStripMenuItem pause,
        ToolStripMenuItem resume,
        ToolStripMenuItem autoStart,
        Dictionary<string, ToolStripMenuItem> profiles,
        Dictionary<HorizontalFallbackMode, ToolStripMenuItem> priorities)
    {
        Strip = strip;
        Enabled = enabled;
        Profile = profile;
        Priority = priority;
        Pause = pause;
        Resume = resume;
        AutoStart = autoStart;
        Profiles = profiles;
        Priorities = priorities;
    }

    public ContextMenuStrip Strip { get; }

    public ToolStripMenuItem Enabled { get; }

    public ToolStripMenuItem Profile { get; }

    public ToolStripMenuItem Priority { get; }

    public ToolStripMenuItem Pause { get; }

    public ToolStripMenuItem Resume { get; }

    public ToolStripMenuItem AutoStart { get; }

    public IReadOnlyDictionary<string, ToolStripMenuItem> Profiles { get; }

    public IReadOnlyDictionary<HorizontalFallbackMode, ToolStripMenuItem> Priorities { get; }

    public static TrayMenu Create(
        ThumbGlideConfig config,
        bool autoStartEnabled,
        TrayMenuHandlers handlers)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(handlers);

        var enabled = new ToolStripMenuItem("&Enabled")
        {
            CheckOnClick = true,
            Checked = config.Enabled,
            ToolTipText = "Pause or resume wheel acceleration. This choice is saved.",
            AccessibleName = "Enabled",
            AccessibleDescription = "Pause or resume wheel acceleration. This choice is saved.",
        };
        enabled.Click += (_, _) => handlers.SetEnabled(enabled.Checked);

        var profile = new ToolStripMenuItem("Pro&file")
        {
            AccessibleName = "Profile",
            AccessibleDescription = "Choose how strongly fast wheel input accelerates.",
        };
        profile.DropDown.ShowItemToolTips = true;
        var profileItems = new Dictionary<string, ToolStripMenuItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in AccelerationProfiles.All)
        {
            var item = new ToolStripMenuItem($"&{candidate.Name}")
            {
                ToolTipText = candidate.Description,
                AccessibleName = candidate.Name,
                AccessibleDescription = candidate.Description,
                Checked = string.Equals(candidate.Name, config.Profile, StringComparison.OrdinalIgnoreCase),
            };
            item.Click += (_, _) => handlers.SetProfile(candidate.Name);
            profileItems[candidate.Name] = item;
            profile.DropDownItems.Add(item);
        }

        var priority = new ToolStripMenuItem("Thumb &wheel priority")
        {
            AccessibleName = "Thumb wheel priority",
            AccessibleDescription =
                "Choose whether the thumb wheel keeps horizontal scrolling or folds to vertical.",
        };
        priority.DropDown.ShowItemToolTips = true;
        var priorityItems = new Dictionary<HorizontalFallbackMode, ToolStripMenuItem>();
        AddPriorityItem(
            priority,
            priorityItems,
            config,
            handlers,
            HorizontalFallbackMode.Off,
            "Horizontal &only",
            "Never fold: the thumb wheel always scrolls sideways, including in Firefox.");
        AddPriorityItem(
            priority,
            priorityItems,
            config,
            handlers,
            HorizontalFallbackMode.Auto,
            "Horizontal when &possible",
            "Scroll sideways where the page supports it and fold to vertical elsewhere. " +
            "Apps in hscroll_fold_apps (Firefox) still fold.");
        AddPriorityItem(
            priority,
            priorityItems,
            config,
            handlers,
            HorizontalFallbackMode.Always,
            "&Vertical always",
            "Always scroll the page down, even where it could scroll sideways.");

        var pause = new ToolStripMenuItem("&Pause")
        {
            AccessibleName = "Pause",
            AccessibleDescription =
                "Stop wheel acceleration for a while without changing the saved setting.",
        };
        pause.DropDown.ShowItemToolTips = true;
        AddPauseItem(pause, handlers, "For &30 seconds", 30);
        AddPauseItem(pause, handlers, "For &5 minutes", 5 * 60);
        AddPauseItem(pause, handlers, "For 1 &hour", 60 * 60);
        pause.DropDownItems.Add(new ToolStripSeparator());
        var resume = new ToolStripMenuItem("&Resume now")
        {
            Enabled = false,
            AccessibleName = "Resume now",
            AccessibleDescription = "End a temporary pause and restore wheel acceleration.",
        };
        resume.Click += (_, _) => handlers.Resume();
        pause.DropDownItems.Add(resume);

        var autoStart = new ToolStripMenuItem("&Start with Windows")
        {
            Checked = autoStartEnabled,
            AccessibleName = "Start with Windows",
            AccessibleDescription = "Start ThumbGlide in the notification area when you sign in.",
        };
        autoStart.Click += (_, _) => handlers.ToggleAutoStart();

        var reloadItem = MenuItem("&Reload config", "Reload config", "Apply the config file again.");
        var openConfigItem = MenuItem("Open &config file", "Open config file", "Open config.conf in Notepad.");
        var viewLogItem = MenuItem("View &log", "View log", "Open the diagnostic log in Notepad.");
        var exitItem = MenuItem("E&xit", "Exit", "Stop ThumbGlide and remove the mouse hook.");

        var strip = new ContextMenuStrip
        {
            ShowItemToolTips = true,
            AccessibleName = "ThumbGlide menu",
            AccessibleDescription = "Wheel acceleration, thumb wheel priority and configuration.",
        };
        strip.Items.AddRange(
        [
            enabled,
            profile,
            priority,
            pause,
            new ToolStripSeparator(),
            reloadItem,
            openConfigItem,
            viewLogItem,
            autoStart,
            new ToolStripSeparator(),
            exitItem,
        ]);

        reloadItem.Click += (_, _) => handlers.ReloadConfig();
        openConfigItem.Click += (_, _) => handlers.OpenConfig();
        viewLogItem.Click += (_, _) => handlers.ViewLog();
        exitItem.Click += (_, _) => handlers.Exit();

        return new TrayMenu(
            strip,
            enabled,
            profile,
            priority,
            pause,
            resume,
            autoStart,
            profileItems,
            priorityItems);
    }

    /// <summary>Wording shared with the pause balloon.</summary>
    internal static string DescribeDuration(int seconds) => seconds switch
    {
        < 60 => $"{seconds} seconds",
        < 3_600 => $"{seconds / 60} minutes",
        _ => $"{seconds / 3_600} hour{(seconds == 3_600 ? string.Empty : "s")}",
    };

    private static ToolStripMenuItem MenuItem(string text, string accessibleName, string description) =>
        new(text)
        {
            AccessibleName = accessibleName,
            AccessibleDescription = description,
            ToolTipText = description,
        };

    private static void AddPauseItem(
        ToolStripMenuItem pause,
        TrayMenuHandlers handlers,
        string text,
        int seconds)
    {
        var item = new ToolStripMenuItem(text)
        {
            AccessibleName = text.Replace("&", string.Empty),
            AccessibleDescription = $"Pause wheel acceleration for {DescribeDuration(seconds)}.",
        };
        item.Click += (_, _) => handlers.PauseFor(seconds);
        pause.DropDownItems.Add(item);
    }

    private static void AddPriorityItem(
        ToolStripMenuItem priority,
        Dictionary<HorizontalFallbackMode, ToolStripMenuItem> items,
        ThumbGlideConfig config,
        TrayMenuHandlers handlers,
        HorizontalFallbackMode mode,
        string text,
        string toolTip)
    {
        var item = new ToolStripMenuItem(text)
        {
            ToolTipText = toolTip,
            AccessibleName = text.Replace("&", string.Empty),
            AccessibleDescription = toolTip,
            Checked = config.HorizontalFallback == mode,
        };
        item.Click += (_, _) => handlers.SetPriority(mode);
        items[mode] = item;
        priority.DropDownItems.Add(item);
    }
}
