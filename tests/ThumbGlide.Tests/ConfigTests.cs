using ThumbGlide.Core;

namespace ThumbGlide.Tests;

internal static class ConfigTests
{
    public static void Register()
    {
        Test.Add("config: empty text yields documented defaults", () =>
        {
            var config = ThumbGlideConfig.Parse("# only comments\n\n");
            Assert.Equal("balanced", config.Profile);
            Assert.True(config.Enabled);
            Assert.True(config.FineOutput);
            Assert.Equal(ModifierWheelBehavior.Passthrough, config.CtrlWheel);
            Assert.Equal(HorizontalFallbackMode.Off, config.HorizontalFallback);
            Assert.Equal(ThumbGlideConfig.SameProfileName, config.HorizontalProfile);
            Assert.Equal(config.Profile, config.EffectiveHorizontalProfile);
            Assert.Equal(ThumbWheelMode.Auto, config.ThumbWheel);
            Assert.False(config.EnforceNativeThumbWheel);
        });

        Test.Add("config: every supported key is parsed", () =>
        {
            var config = ThumbGlideConfig.Parse(
                "profile = fast\n" +
                "hscroll_profile = precision\n" +
                "enabled = false\n" +
                "fine_output = false\n" +
                "ctrl_wheel = accelerate\n" +
                "hscroll_fallback = always\n" +
                "hscroll_probe = basic\n" +
                "hscroll_apps = firefox, discord\n" +
                "hscroll_fold_apps = msedge\n" +
                "hscroll_keep_titles = Google Sheets, Google Docs\n" +
                "thumbwheel = native\n" +
                "mode = auto\n");

            Assert.Equal("fast", config.Profile);
            Assert.Equal("precision", config.HorizontalProfile);
            Assert.Equal("precision", config.EffectiveHorizontalProfile);
            Assert.False(config.Enabled);
            Assert.False(config.FineOutput);
            Assert.Equal(ModifierWheelBehavior.Accelerate, config.CtrlWheel);
            Assert.Equal(HorizontalFallbackMode.Always, config.HorizontalFallback);
            Assert.Equal(HorizontalProbeMode.Basic, config.HorizontalProbe);
            Assert.Equal("firefox,discord", string.Join(",", config.HorizontalApps));
            Assert.Equal("msedge", string.Join(",", config.HorizontalFoldApps));
            Assert.True(config.KeepsHorizontal("firefox"));
            Assert.True(config.FoldsHorizontal("msedge"));
            Assert.Equal("Google Sheets,Google Docs", string.Join(",", config.HorizontalKeepTitles));
            Assert.True(config.KeepsHorizontalTitle("Budget - Google Sheets - Mozilla Firefox"));
            Assert.Equal(ThumbWheelMode.Native, config.ThumbWheel);
        });

        Test.Add("config: hscroll_profile = same follows the main profile", () =>
        {
            var config = ThumbGlideConfig.Parse("profile = aggressive\nhscroll_profile = Same\n");
            Assert.Equal(ThumbGlideConfig.SameProfileName, config.HorizontalProfile);
            Assert.Equal("aggressive", config.EffectiveHorizontalProfile);
        });

        Test.Add("config: an unknown hscroll_profile is rejected", () =>
        {
            Assert.Throws<ConfigException>(
                () => ThumbGlideConfig.Parse("hscroll_profile = turbo\n"),
                "same");
        });

        Test.Add("config: hscroll_fallback accepts auto and is case-insensitive", () =>
        {
            Assert.Equal(
                HorizontalFallbackMode.Auto,
                ThumbGlideConfig.Parse("hscroll_fallback = Auto\n").HorizontalFallback);
        });

        Test.Add("config: profiles are case-insensitive and canonicalized", () =>
        {
            Assert.Equal("fast", ThumbGlideConfig.Parse("profile = FaSt").Profile);
        });

        Test.Add("config: inline comments are supported", () =>
        {
            var config = ThumbGlideConfig.Parse("profile = precision # slow and precise\n");
            Assert.Equal("precision", config.Profile);
        });

        Test.Add("config: unknown keys are rejected with a line number", () =>
        {
            Assert.Throws<ConfigException>(
                () => ThumbGlideConfig.Parse("profile = balanced\nbogus = 1\n"),
                "line 2");
        });

        Test.Add("config: unknown profiles list valid choices", () =>
        {
            Assert.Throws<ConfigException>(
                () => ThumbGlideConfig.Parse("profile = turbo\n"),
                "turbo");
        });

        Test.Add("config: invalid booleans are rejected", () =>
        {
            Assert.Throws<ConfigException>(() => ThumbGlideConfig.Parse("enabled = yes\n"), "true or false");
        });

        Test.Add("config: invalid ctrl_wheel values are rejected", () =>
        {
            Assert.Throws<ConfigException>(() => ThumbGlideConfig.Parse("ctrl_wheel = sometimes\n"), "passthrough");
        });

        Test.Add("config: invalid hscroll_fallback values are rejected", () =>
        {
            Assert.Throws<ConfigException>(() => ThumbGlideConfig.Parse("hscroll_fallback = maybe\n"), "off, auto or always");
        });

        Test.Add("config: hscroll_probe accepts uia and basic", () =>
        {
            Assert.Equal(HorizontalProbeMode.Uia, ThumbGlideConfig.Default.HorizontalProbe);
            Assert.Equal(HorizontalProbeMode.Uia, ThumbGlideConfig.Parse("hscroll_probe = UIA\n").HorizontalProbe);
            Assert.Equal(HorizontalProbeMode.Basic, ThumbGlideConfig.Parse("hscroll_probe = basic\n").HorizontalProbe);
        });

        Test.Add("config: invalid hscroll_probe values are rejected", () =>
        {
            Assert.Throws<ConfigException>(() => ThumbGlideConfig.Parse("hscroll_probe = msaa\n"), "uia or basic");
        });

        Test.Add("config: hscroll_apps accepts names, paths and .exe suffixes", () =>
        {
            var config = ThumbGlideConfig.Parse(
                "hscroll_apps = Firefox, C:\\Apps\\Code.exe; firefox discord.exe\n");

            Assert.Equal("firefox,code,discord", string.Join(",", config.HorizontalApps));
            Assert.True(config.KeepsHorizontal("firefox"));
            Assert.True(config.KeepsHorizontal("FIREFOX"));
            Assert.True(config.KeepsHorizontal("code"));
            Assert.True(config.KeepsHorizontal("discord"));
            Assert.False(config.KeepsHorizontal("chrome"));
            Assert.False(config.KeepsHorizontal(null));
        });

        Test.Add("config: an empty hscroll_apps list excludes nothing", () =>
        {
            var config = ThumbGlideConfig.Parse("hscroll_apps =\n");
            Assert.Equal(0, config.HorizontalApps.Count);
            Assert.False(config.KeepsHorizontal("firefox"));
        });

        Test.Add("config: hscroll_fold_apps accepts names, paths and .exe suffixes", () =>
        {
            var config = ThumbGlideConfig.Parse(
                "hscroll_fold_apps = Firefox, C:\\Apps\\Code.exe; firefox discord.exe\n");

            Assert.Equal("firefox,code,discord", string.Join(",", config.HorizontalFoldApps));
            Assert.True(config.FoldsHorizontal("firefox"));
            Assert.True(config.FoldsHorizontal("FIREFOX"));
            Assert.True(config.FoldsHorizontal("code"));
            Assert.True(config.FoldsHorizontal("discord"));
            Assert.False(config.FoldsHorizontal("chrome"));
            Assert.False(config.FoldsHorizontal(null));
        });

        Test.Add("config: fold and keep lists are independent", () =>
        {
            var config = ThumbGlideConfig.Parse(
                "hscroll_apps = firefox\nhscroll_fold_apps = msedge\n");

            Assert.True(config.KeepsHorizontal("firefox"));
            Assert.False(config.FoldsHorizontal("firefox"));
            Assert.False(config.KeepsHorizontal("msedge"));
            Assert.True(config.FoldsHorizontal("msedge"));
        });

        Test.Add("config: an empty hscroll_fold_apps list folds nothing extra", () =>
        {
            var config = ThumbGlideConfig.Parse("hscroll_fold_apps =\n");
            Assert.Equal(0, config.HorizontalFoldApps.Count);
            Assert.False(config.FoldsHorizontal("firefox"));
        });

        Test.Add("config: hscroll_keep_titles matches title substrings and keeps spaces", () =>
        {
            var config = ThumbGlideConfig.Parse(
                "hscroll_keep_titles = Google Sheets, Google Docs; Slides\n");

            Assert.Equal("Google Sheets,Google Docs,Slides", string.Join(",", config.HorizontalKeepTitles));
            Assert.True(config.KeepsHorizontalTitle("Credit Card Benefits - Google Sheets - Mozilla Firefox"));
            Assert.True(config.KeepsHorizontalTitle("google sheets"));
            Assert.True(config.KeepsHorizontalTitle("Quarterly plan - Google Docs"));
            Assert.False(config.KeepsHorizontalTitle("Google Search"));
            Assert.False(config.KeepsHorizontalTitle(null));
        });

        Test.Add("config: an empty hscroll_keep_titles list matches nothing", () =>
        {
            var config = ThumbGlideConfig.Parse("hscroll_keep_titles =\n");
            Assert.Equal(0, config.HorizontalKeepTitles.Count);
            Assert.False(config.KeepsHorizontalTitle("Google Sheets"));
        });

        Test.Add("config: thumbwheel accepts auto, native and keep case-insensitively", () =>
        {
            Assert.Equal(ThumbWheelMode.Auto, ThumbGlideConfig.Parse("thumbwheel = Auto\n").ThumbWheel);
            Assert.Equal(ThumbWheelMode.Native, ThumbGlideConfig.Parse("thumbwheel = NATIVE\n").ThumbWheel);
            Assert.Equal(ThumbWheelMode.Keep, ThumbGlideConfig.Parse("thumbwheel = keep\n").ThumbWheel);
        });

        Test.Add("config: invalid thumbwheel values are rejected", () =>
        {
            Assert.Throws<ConfigException>(
                () => ThumbGlideConfig.Parse("thumbwheel = vendor\n"),
                "auto, native or keep");
        });

        Test.Add("config: auto enforces native reporting only when folding is on", () =>
        {
            Assert.False(ThumbGlideConfig.Default.EnforceNativeThumbWheel);

            var folding = ThumbGlideConfig.Default with { HorizontalFallback = HorizontalFallbackMode.Always };
            Assert.True(folding.EnforceNativeThumbWheel);

            var autoProbe = ThumbGlideConfig.Default with { HorizontalFallback = HorizontalFallbackMode.Auto };
            Assert.True(autoProbe.EnforceNativeThumbWheel);

            var keep = ThumbGlideConfig.Default with
            {
                ThumbWheel = ThumbWheelMode.Keep,
                HorizontalFallback = HorizontalFallbackMode.Always,
            };
            Assert.False(keep.EnforceNativeThumbWheel);

            var native = ThumbGlideConfig.Default with { ThumbWheel = ThumbWheelMode.Native };
            Assert.True(native.EnforceNativeThumbWheel);
        });

        Test.Add("config: device mode is rejected on Windows", () =>
        {
            Assert.Throws<ConfigException>(() => ThumbGlideConfig.Parse("mode = device\n"), "auto");
        });

        Test.Add("config: a line without '=' is rejected", () =>
        {
            Assert.Throws<ConfigException>(() => ThumbGlideConfig.Parse("profile balanced\n"), "key = value");
        });

        Test.Add("config: default file text round-trips", () =>
        {
            var config = ThumbGlideConfig.Parse(ThumbGlideConfig.DefaultFileText);
            Assert.Equal(ThumbGlideConfig.Default, config);
        });

        Test.Add("config: update key preserves comments and other keys", () =>
        {
            const string original = "# header\r\nprofile = balanced\r\nenabled = true\r\n";
            var updated = ConfigDocument.UpdateKey(original, "profile", "fast");

            Assert.True(updated.Contains("# header", StringComparison.Ordinal), "header comment preserved");
            Assert.True(updated.Contains("enabled = true", StringComparison.Ordinal), "other key preserved");
            Assert.False(updated.Contains("profile = balanced", StringComparison.Ordinal), "old value replaced");
            Assert.Equal("fast", ThumbGlideConfig.Parse(updated).Profile);
        });

        Test.Add("config: update key appends a missing key", () =>
        {
            var updated = ConfigDocument.UpdateKey("profile = balanced\r\n", "ctrl_wheel", "accelerate");
            Assert.True(updated.Contains("ctrl_wheel = accelerate", StringComparison.Ordinal), "key added");
            Assert.Equal(ModifierWheelBehavior.Accelerate, ThumbGlideConfig.Parse(updated).CtrlWheel);
        });

        Test.Add("config: update key handles LF-only files", () =>
        {
            var updated = ConfigDocument.UpdateKey("profile = balanced\nenabled = true\n", "enabled", "false");
            Assert.False(ThumbGlideConfig.Parse(updated).Enabled);
        });

        Test.Add("config: tray priority values round-trip and keep comments", () =>
        {
            const string original = "# header\r\nhscroll_fallback = auto\r\n";

            foreach (var (text, mode) in new[]
            {
                ("auto", HorizontalFallbackMode.Auto),
                ("always", HorizontalFallbackMode.Always),
                ("off", HorizontalFallbackMode.Off),
            })
            {
                var updated = ConfigDocument.UpdateKey(original, "hscroll_fallback", text);
                Assert.True(updated.Contains("# header", StringComparison.Ordinal), "comment preserved");
                Assert.Equal(mode, ThumbGlideConfig.Parse(updated).HorizontalFallback, text);
            }
        });
    }
}
