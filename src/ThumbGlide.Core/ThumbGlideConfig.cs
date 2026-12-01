namespace ThumbGlide.Core;

public enum ModifierWheelBehavior
{
    Accelerate,
    Passthrough,
}

public enum HorizontalFallbackMode
{
    /// <summary>Never re-map; the thumb wheel stays horizontal.</summary>
    Off,

    /// <summary>Re-map only when the focused window cannot scroll sideways.</summary>
    Auto,

    /// <summary>Always deliver horizontal wheel input as vertical scrolling.</summary>
    Always,
}

public enum ThumbWheelMode
{
    /// <summary>
    /// Keep the thumb wheel in native HID reporting only while horizontal
    /// folding is enabled, because folding cannot see a diverted wheel.
    /// </summary>
    Auto,

    /// <summary>Always keep the thumb wheel in native HID reporting.</summary>
    Native,

    /// <summary>Never change the device; leave it to the vendor software.</summary>
    Keep,
}

public enum HorizontalProbeMode
{
    /// <summary>
    /// Read classic Win32 scroll ranges and ask Chromium-based windows for
    /// their UI Automation scroll pattern.
    /// </summary>
    Uia,

    /// <summary>
    /// Read classic Win32 scroll ranges only. Never activates accessibility in
    /// another process, so Chromium pages count as unknown.
    /// </summary>
    Basic,
}

public sealed class ConfigException : Exception
{
    public ConfigException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// The small, user-facing configuration surface. Windows has no equivalent of
/// per-device evdev capture in the user-mode backend, so upstream's
/// <c>mode</c>/<c>device_*</c> keys are intentionally absent.
/// </summary>
public sealed record ThumbGlideConfig
{
    public const string DefaultProfileName = "balanced";

    /// <summary>Value of <see cref="HorizontalProfile"/> that follows <see cref="Profile"/>.</summary>
    public const string SameProfileName = "same";

    public string Profile { get; init; } = DefaultProfileName;

    /// <summary>
    /// Profile used for horizontal thumb-wheel input, or <see cref="SameProfileName"/>.
    /// Free-spinning thumb wheels deliver a stream of whole detents rather than
    /// distinct clicks, so they usually want a gentler profile than the main
    /// wheel.
    /// </summary>
    public string HorizontalProfile { get; init; } = SameProfileName;

    public bool Enabled { get; init; } = true;

    public bool FineOutput { get; init; } = true;

    public ModifierWheelBehavior CtrlWheel { get; init; } = ModifierWheelBehavior.Passthrough;

    /// <summary>
    /// Turns horizontal thumb-wheel input into vertical scrolling, either only
    /// when the focused window cannot scroll sideways (<see cref="HorizontalFallbackMode.Auto"/>)
    /// or unconditionally.
    /// </summary>
    public HorizontalFallbackMode HorizontalFallback { get; init; }

    /// <summary>
    /// How <see cref="HorizontalFallbackMode.Auto"/> decides whether a window
    /// can scroll sideways. Chromium-based windows are the only ones that
    /// report it through UI Automation; classic controls use Win32 scroll
    /// ranges.
    /// </summary>
    public HorizontalProbeMode HorizontalProbe { get; init; } = HorizontalProbeMode.Uia;

    /// <summary>
    /// Process names whose horizontal wheel input is never folded, whatever
    /// <see cref="HorizontalFallback"/> or the probe report. The escape hatch
    /// for applications Windows cannot classify (or classifies wrongly).
    /// </summary>
    public IReadOnlyList<string> HorizontalApps { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Process names whose horizontal wheel input is always folded into
    /// vertical scrolling while folding is enabled. This is the escape hatch
    /// for surfaces Windows cannot classify at all: Firefox, for example,
    /// exposes no scroll state, so <c>hscroll_fold_apps = firefox</c> is the
    /// only way to get vertical behaviour there. <see cref="HorizontalApps"/>
    /// wins if a process appears in both lists.
    /// </summary>
    public IReadOnlyList<string> HorizontalFoldApps { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Window-title substrings whose horizontal wheel input is never folded.
    /// This is a per-tab escape hatch for surfaces that cannot be classified:
    /// Google Sheets in Firefox, for example, scrolls sideways, but Firefox
    /// exposes no scroll signal, so the process is in
    /// <see cref="HorizontalFoldApps"/> and would otherwise always fold.
    /// Matching is case-insensitive and wins over the fold list.
    /// </summary>
    public IReadOnlyList<string> HorizontalKeepTitles { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Whether <paramref name="processName"/> is listed in
    /// <see cref="HorizontalApps"/>. Matching is case-insensitive and ignores a
    /// trailing <c>.exe</c>.
    /// </summary>
    public bool KeepsHorizontal(string? processName) =>
        ContainsApp(HorizontalApps, processName);

    /// <summary>
    /// Whether <paramref name="processName"/> is listed in
    /// <see cref="HorizontalFoldApps"/>. Matching follows
    /// <see cref="KeepsHorizontal"/>.
    /// </summary>
    public bool FoldsHorizontal(string? processName) =>
        ContainsApp(HorizontalFoldApps, processName);

    /// <summary>
    /// Whether <paramref name="windowTitle"/> contains one of
    /// <see cref="HorizontalKeepTitles"/>. Case-insensitive.
    /// </summary>
    public bool KeepsHorizontalTitle(string? windowTitle)
    {
        if (string.IsNullOrEmpty(windowTitle) || HorizontalKeepTitles.Count == 0)
        {
            return false;
        }

        foreach (var title in HorizontalKeepTitles)
        {
            if (windowTitle.Contains(title, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsApp(IReadOnlyList<string> apps, string? processName)
    {
        if (string.IsNullOrEmpty(processName) || apps.Count == 0)
        {
            return false;
        }

        foreach (var app in apps)
        {
            if (string.Equals(app, processName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a Logitech HID++ thumb wheel is kept in native HID reporting.
    /// Options+ normally diverts the wheel into its own HID++ channel and
    /// re-emits horizontal scroll per application; applications it does not
    /// recognise (Discord among them) then get nothing at all. Native reporting
    /// makes Windows deliver ordinary <c>WM_MOUSEHWHEEL</c> events, which the
    /// hook can fold. The setting lives in the mouse, so it survives restarts.
    /// </summary>
    public ThumbWheelMode ThumbWheel { get; init; } = ThumbWheelMode.Auto;

    public static ThumbGlideConfig Default => new();

    /// <summary>
    /// Whether the thumb wheel should be held in native reporting. <c>auto</c>
    /// only intervenes when folding needs to see the wheel; without folding
    /// there is no reason to take it away from vendor software.
    /// </summary>
    public bool EnforceNativeThumbWheel =>
        ThumbWheel == ThumbWheelMode.Native ||
        (ThumbWheel == ThumbWheelMode.Auto && HorizontalFallback != HorizontalFallbackMode.Off);

    /// <summary>The profile that actually governs horizontal input.</summary>
    public string EffectiveHorizontalProfile =>
        string.Equals(HorizontalProfile, SameProfileName, StringComparison.OrdinalIgnoreCase)
            ? Profile
            : HorizontalProfile;

    public void Validate()
    {
        if (AccelerationProfiles.Find(Profile) is null)
        {
            throw new ConfigException($"unknown profile '{Profile}'; expected one of: {AccelerationProfiles.Names}");
        }

        if (!string.Equals(HorizontalProfile, SameProfileName, StringComparison.OrdinalIgnoreCase) &&
            AccelerationProfiles.Find(HorizontalProfile) is null)
        {
            throw new ConfigException(
                $"unknown hscroll_profile '{HorizontalProfile}'; expected {SameProfileName} or one of: {AccelerationProfiles.Names}");
        }
    }

    public static ThumbGlideConfig Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var config = new ThumbGlideConfig();
        var lines = text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        for (var index = 0; index < lines.Length; ++index)
        {
            var lineNumber = index + 1;
            var line = lines[index];
            var comment = line.IndexOf('#');
            if (comment >= 0)
            {
                line = line[..comment];
            }

            line = line.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var equals = line.IndexOf('=');
            if (equals < 0)
            {
                throw new ConfigException($"line {lineNumber}: expected key = value");
            }

            var key = line[..equals].Trim();
            var value = line[(equals + 1)..].Trim();

            switch (key.ToLowerInvariant())
            {
                case "profile":
                    var profile = AccelerationProfiles.Find(value)
                        ?? throw new ConfigException(
                            $"line {lineNumber}: unknown profile '{value}'; expected one of: {AccelerationProfiles.Names}");
                    config = config with { Profile = profile.Name };
                    break;

                case "enabled":
                    config = config with { Enabled = ParseBool(value, lineNumber, key) };
                    break;

                case "hscroll_profile":
                    config = config with { HorizontalProfile = ParseHorizontalProfile(value, lineNumber) };
                    break;

                case "fine_output":
                    config = config with { FineOutput = ParseBool(value, lineNumber, key) };
                    break;

                case "ctrl_wheel":
                    config = config with { CtrlWheel = ParseModifierBehavior(value, lineNumber) };
                    break;

                case "hscroll_fallback":
                    config = config with { HorizontalFallback = ParseFallbackMode(value, lineNumber) };
                    break;

                case "hscroll_probe":
                    config = config with { HorizontalProbe = ParseProbeMode(value, lineNumber) };
                    break;

                case "hscroll_apps":
                    config = config with { HorizontalApps = ParseAppList(value) };
                    break;

                case "hscroll_fold_apps":
                    config = config with { HorizontalFoldApps = ParseAppList(value) };
                    break;

                case "hscroll_keep_titles":
                    config = config with { HorizontalKeepTitles = ParseTitleList(value) };
                    break;

                case "thumbwheel":
                    config = config with { ThumbWheel = ParseThumbWheelMode(value, lineNumber) };
                    break;

                case "mode":
                    if (!string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ConfigException(
                            $"line {lineNumber}: mode = auto is the only supported mode on Windows; per-device capture needs the planned Interception backend");
                    }

                    break;

                default:
                    throw new ConfigException($"line {lineNumber}: unknown key '{key}'");
            }
        }

        return config;
    }

    private static string ParseHorizontalProfile(string value, int lineNumber)
    {
        if (string.Equals(value, SameProfileName, StringComparison.OrdinalIgnoreCase))
        {
            return SameProfileName;
        }

        var profile = AccelerationProfiles.Find(value)
            ?? throw new ConfigException(
                $"line {lineNumber}: unknown hscroll_profile '{value}'; expected {SameProfileName} or one of: {AccelerationProfiles.Names}");

        return profile.Name;
    }

    private static bool ParseBool(string value, int lineNumber, string key)
    {
        if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        throw new ConfigException($"line {lineNumber}: {key} must be true or false");
    }

    private static ModifierWheelBehavior ParseModifierBehavior(string value, int lineNumber)
    {
        if (string.Equals(value, "passthrough", StringComparison.OrdinalIgnoreCase))
        {
            return ModifierWheelBehavior.Passthrough;
        }

        if (string.Equals(value, "accelerate", StringComparison.OrdinalIgnoreCase))
        {
            return ModifierWheelBehavior.Accelerate;
        }

        throw new ConfigException($"line {lineNumber}: ctrl_wheel must be passthrough or accelerate");
    }

    private static HorizontalFallbackMode ParseFallbackMode(string value, int lineNumber)
    {
        if (string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
        {
            return HorizontalFallbackMode.Off;
        }

        if (string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return HorizontalFallbackMode.Auto;
        }

        if (string.Equals(value, "always", StringComparison.OrdinalIgnoreCase))
        {
            return HorizontalFallbackMode.Always;
        }

        throw new ConfigException($"line {lineNumber}: hscroll_fallback must be off, auto or always");
    }

    private static ThumbWheelMode ParseThumbWheelMode(string value, int lineNumber)
    {
        if (string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return ThumbWheelMode.Auto;
        }

        if (string.Equals(value, "native", StringComparison.OrdinalIgnoreCase))
        {
            return ThumbWheelMode.Native;
        }

        if (string.Equals(value, "keep", StringComparison.OrdinalIgnoreCase))
        {
            return ThumbWheelMode.Keep;
        }

        throw new ConfigException($"line {lineNumber}: thumbwheel must be auto, native or keep");
    }

    private static HorizontalProbeMode ParseProbeMode(string value, int lineNumber)
    {
        if (string.Equals(value, "uia", StringComparison.OrdinalIgnoreCase))
        {
            return HorizontalProbeMode.Uia;
        }

        if (string.Equals(value, "basic", StringComparison.OrdinalIgnoreCase))
        {
            return HorizontalProbeMode.Basic;
        }

        throw new ConfigException($"line {lineNumber}: hscroll_probe must be uia or basic");
    }

    private static IReadOnlyList<string> ParseAppList(string value)
    {
        var apps = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var part in value.Split(
            [',', ';', ' ', '\t'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = part;

            // Accept a path or a name with .exe so the value can be copied from
            // a shortcut or Task Manager without editing.
            var separator = name.LastIndexOfAny(['\\', '/']);
            if (separator >= 0)
            {
                name = name[(separator + 1)..];
            }

            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                name = name[..^4];
            }

            name = name.ToLowerInvariant();
            if (name.Length > 0 && seen.Add(name))
            {
                apps.Add(name);
            }
        }

        return apps.Count == 0 ? Array.Empty<string>() : apps;
    }

    /// <summary>
    /// Splits a title list on commas and semicolons only. Titles contain spaces,
    /// so the app-list whitespace split would break them apart.
    /// </summary>
    private static IReadOnlyList<string> ParseTitleList(string value)
    {
        var titles = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var part in value.Split(
            [',', ';'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Length > 0 && seen.Add(part))
            {
                titles.Add(part);
            }
        }

        return titles.Count == 0 ? Array.Empty<string>() : titles;
    }

    public static string DefaultFileText { get; } = string.Join(
        "\r\n",
        "# ThumbGlide for Windows configuration",
        "#",
        "# profile = precision | balanced | fast | aggressive",
        "profile = balanced",
        string.Empty,
        "# hscroll_profile = same | precision | balanced | fast | aggressive",
        "# Profile for horizontal thumb-wheel input; 'same' follows 'profile'.",
        "# Those wheels spin freely instead of clicking, so 'precision' usually",
        "# feels smoother than the main wheel's profile.",
        "hscroll_profile = same",
        string.Empty,
        "# enabled = false pauses acceleration without stopping the tray app.",
        "enabled = true",
        string.Empty,
        "# fine_output = true allows sub-detent deltas at the slow end of a profile.",
        "# Set false for legacy applications that only understand whole notches.",
        "fine_output = true",
        string.Empty,
        "# ctrl_wheel = passthrough leaves Ctrl+wheel (zoom) untouched.",
        "ctrl_wheel = passthrough",
        string.Empty,
        "# hscroll_fallback = off | auto | always maps a horizontal thumb wheel to",
        "# vertical scrolling (right = down). 'auto' folds only when the focused",
        "# window positively cannot scroll sideways: classic controls through their",
        "# scroll ranges, Chromium/Electron pages through UI Automation. Windows",
        "# that expose no signal (Firefox, custom-drawn apps) keep horizontal",
        "# scrolling. 'always' folds everywhere except the apps listed below.",
        "hscroll_fallback = off",
        string.Empty,
        "# hscroll_probe = uia | basic controls how 'auto' inspects Chromium",
        "# windows. 'uia' asks UI Automation, which turns on the browser's",
        "# accessibility mode while ThumbGlide is running. 'basic' never does",
        "# that, so Chromium pages count as unknown and stay horizontal.",
        "hscroll_probe = uia",
        string.Empty,
        "# hscroll_apps = app1, app2 keeps horizontal scrolling in these",
        "# processes, whatever 'auto' or 'always' decides. Names are",
        "# case-insensitive; a path or a trailing .exe is accepted.",
        "hscroll_apps =",
        string.Empty,
        "# hscroll_fold_apps = app1, app2 folds horizontal thumb-wheel input into",
        "# vertical scrolling in these processes while folding is enabled. This",
        "# is for surfaces 'auto' cannot classify: Firefox exposes no scroll",
        "# state, so 'hscroll_fold_apps = firefox' is how it gets vertical",
        "# scrolling. 'hscroll_apps' wins if a process appears in both lists.",
        "hscroll_fold_apps =",
        string.Empty,
        "# hscroll_keep_titles = Google Sheets, Google Docs keeps horizontal",
        "# scrolling in windows whose title contains one of these substrings, even",
        "# when the app is in hscroll_fold_apps. Use it for pages that scroll",
        "# sideways inside a browser Windows cannot classify (Firefox).",
        "hscroll_keep_titles =",
        string.Empty,
        "# thumbwheel = auto | native | keep controls Logitech HID++ thumb wheels",
        "# (MX Master and similar). Logi Options+ normally diverts the wheel into",
        "# its own channel and decides per application whether to emit horizontal",
        "# scroll; some apps, Discord included, receive nothing. 'auto' keeps the",
        "# wheel in native HID reporting while hscroll_fallback is enabled, so",
        "# Windows delivers ordinary horizontal wheel events that can be folded.",
        "# 'native' enforces it even with folding off; 'keep' never touches the",
        "# device. While enforced, Options+ thumb-wheel assignments do not apply.",
        "thumbwheel = auto",
        string.Empty);
}

/// <summary>
/// Edits a configuration file in place so tray changes do not destroy the
/// comments a user added.
/// </summary>
public static class ConfigDocument
{
    public static string UpdateKey(string text, string key, string value)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);

        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var replaced = false;

        for (var index = 0; index < lines.Length; ++index)
        {
            var trimmed = lines[index].TrimStart();
            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                continue;
            }

            var equals = trimmed.IndexOf('=');
            if (equals < 0)
            {
                continue;
            }

            if (string.Equals(trimmed[..equals].Trim(), key, StringComparison.OrdinalIgnoreCase))
            {
                lines[index] = $"{key} = {value}";
                replaced = true;
                break;
            }
        }

        if (!replaced)
        {
            var list = lines.ToList();
            if (list.Count > 1 && list[^1].Length == 0)
            {
                list.Insert(list.Count - 1, $"{key} = {value}");
            }
            else
            {
                list.Add($"{key} = {value}");
            }

            lines = list.ToArray();
        }

        return string.Join("\r\n", lines);
    }
}
