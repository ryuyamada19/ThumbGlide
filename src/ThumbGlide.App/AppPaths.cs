using ThumbGlide.Core;

namespace ThumbGlide.App;

internal static class AppPaths
{
    private const string FolderName = "ThumbGlide";
    private const string LegacyFolderName = "ScrollShift";

    public static string ConfigDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), FolderName);

    public static string ConfigFile { get; } = Path.Combine(ConfigDirectory, "config.conf");

    public static string LogDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);

    public static string LogFile { get; } = Path.Combine(LogDirectory, "thumbglide.log");

    /// <summary>Creates the default configuration on first run and returns its path.</summary>
    public static string EnsureConfig()
    {
        Directory.CreateDirectory(ConfigDirectory);
        if (!File.Exists(ConfigFile))
        {
            // Carry a configuration from the pre-rename build so an upgrade does
            // not silently reset the user's tuning.
            var legacy = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                LegacyFolderName,
                "config.conf");
            if (File.Exists(legacy))
            {
                File.Copy(legacy, ConfigFile, overwrite: false);
            }
            else
            {
                File.WriteAllText(ConfigFile, ThumbGlideConfig.DefaultFileText);
            }
        }

        return ConfigFile;
    }
}
