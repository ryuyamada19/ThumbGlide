using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using ThumbGlide.App.Interop;
using ThumbGlide.Core;

namespace ThumbGlide.App;

internal static class Program
{
    private const string ProductName = "ThumbGlide for Windows";

    [STAThread]
    private static int Main(string[] args)
    {
        CommandLineOptions options;
        try
        {
            options = CommandLineOptions.Parse(args);
        }
        catch (CommandLineException exception)
        {
            ConsoleBridge.Attach();
            Console.Error.WriteLine(exception.Message);
            Console.Error.WriteLine();
            PrintHelp();
            return 2;
        }

        if (options.Help)
        {
            ConsoleBridge.Attach();
            PrintHelp();
            return 0;
        }

        if (options.Version)
        {
            ConsoleBridge.Attach();
            Console.WriteLine($"{ProductName} {Version}");
            return 0;
        }

        ApplicationConfiguration.Initialize();

        if (options.Check)
        {
            return RunCheck();
        }

        if (options.Diagnose)
        {
            return RunDiagnose();
        }

        if (options.Status)
        {
            return RunStatus();
        }

        if (options.Pause)
        {
            return RunPause(options.PauseSeconds);
        }

        if (options.Quit)
        {
            return RunQuit();
        }

        if (options.Console)
        {
            return RunConsole();
        }

        return RunTray();
    }

    private static string Version =>
        typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    private static int RunCheck()
    {
        ConsoleBridge.Attach();
        var path = AppPaths.EnsureConfig();

        try
        {
            var config = ThumbGlideConfig.Parse(File.ReadAllText(path));
            var profile = AccelerationProfiles.Find(config.Profile)
                ?? throw new ConfigException($"unknown profile '{config.Profile}'");

            Console.WriteLine($"{ProductName} {Version}");
            Console.WriteLine($"config      {path}");
            Console.WriteLine(
                $"profile     {profile.Name} " +
                $"({profile.Velocity.MinMultiplier:0.##}x .. {profile.Velocity.MaxMultiplier:0.##}x)");

            var horizontal = AccelerationProfiles.Find(config.EffectiveHorizontalProfile)
                ?? throw new ConfigException($"unknown hscroll_profile '{config.HorizontalProfile}'");
            Console.WriteLine(
                $"hscroll     {horizontal.Name} " +
                $"({horizontal.Velocity.MinMultiplier:0.##}x .. {horizontal.Velocity.MaxMultiplier:0.##}x)");
            Console.WriteLine($"enabled     {config.Enabled}");
            Console.WriteLine($"fine_output {config.FineOutput}");
            Console.WriteLine($"ctrl_wheel  {Format(config.CtrlWheel)}");
            Console.WriteLine($"hscroll_fb  {config.HorizontalFallback.ToString().ToLowerInvariant()}");
            Console.WriteLine($"hscroll_prb {Format(config.HorizontalProbe)}");
            if (config.HorizontalApps.Count > 0)
            {
                Console.WriteLine($"hscroll_app {string.Join(", ", config.HorizontalApps)}");
            }

            if (config.HorizontalFoldApps.Count > 0)
            {
                Console.WriteLine($"hscroll_fld {string.Join(", ", config.HorizontalFoldApps)}");
            }

            if (config.HorizontalKeepTitles.Count > 0)
            {
                Console.WriteLine($"hscroll_ktl {string.Join(", ", config.HorizontalKeepTitles)}");
            }
            Console.WriteLine(
                $"thumbwheel  {Format(config.ThumbWheel)} " +
                (config.EnforceNativeThumbWheel
                    ? "(native reporting enforced while running)"
                    : "(device left to vendor software)"));
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"config error: {exception.Message}");
            return 1;
        }
    }

    private static int RunDiagnose()
    {
        ConsoleBridge.Attach();

        Console.WriteLine($"{ProductName} {Version}");
        Console.WriteLine($"OS          {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        Console.WriteLine(
            $"process     {(Environment.Is64BitProcess ? "64-bit" : "32-bit")}, " +
            $"elevated: {(IsElevated() ? "yes" : "no")}, " +
            $"session: {Process.GetCurrentProcess().SessionId}");
        Console.WriteLine($"INPUT size  {Marshal.SizeOf<NativeMethods.Input>()} bytes");

        var configOk = true;
        try
        {
            var path = AppPaths.EnsureConfig();
            var config = ThumbGlideConfig.Parse(File.ReadAllText(path));
            Console.WriteLine(
                $"config      {path} " +
                $"(profile={config.Profile}, enabled={config.Enabled}, fine_output={config.FineOutput})");
            Console.WriteLine(
                $"hscroll     fallback={config.HorizontalFallback.ToString().ToLowerInvariant()}, " +
                $"probe={Format(config.HorizontalProbe)}, " +
                $"apps={(config.HorizontalApps.Count == 0 ? "none" : string.Join(",", config.HorizontalApps))}, " +
                $"fold_apps={(config.HorizontalFoldApps.Count == 0 ? "none" : string.Join(",", config.HorizontalFoldApps))}, " +
                $"keep_titles={(config.HorizontalKeepTitles.Count == 0 ? "none" : string.Join(",", config.HorizontalKeepTitles))}");
        }
        catch (Exception exception)
        {
            configOk = false;
            Console.WriteLine($"config      INVALID: {exception.Message}");
        }

        PrintScrollProbes();

        var hookOk = WheelService.TryProbe(out var hookError);
        Console.WriteLine($"hook        {(hookOk ? "install OK" : "FAILED: " + hookError)}");

        string thumbWheel;
        try
        {
            thumbWheel = HidppThumbWheel.Describe();
        }
        catch (Exception exception)
        {
            thumbWheel = "probe failed: " + exception.Message;
        }

        Console.WriteLine($"thumbwheel  {thumbWheel}");

        var foreign = SingleInstance.CountForeignProcesses();
        Console.WriteLine("instances   " + DescribeInstances(foreign));

        Console.WriteLine($"autostart   {(AutoStart.IsEnabled ? "enabled" : "disabled")}");
        Console.WriteLine($"log         {AppPaths.LogFile}");

        return configOk && hookOk ? 0 : 1;
    }

    private static void PrintScrollProbes()
    {
        var windows = new List<IntPtr>();
        NativeMethods.EnumWindows(
            (window, _) =>
            {
                if (NativeMethods.IsWindowVisible(window) && ScrollRangeProbe.IsChromium(window))
                {
                    windows.Add(window);
                }

                return true;
            },
            IntPtr.Zero);

        if (windows.Count == 0)
        {
            Console.WriteLine("hscroll     no visible Chromium/Electron windows to probe");
            return;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var window in windows)
        {
            var app = ScrollRangeProbe.ProcessName(window) ?? "?";
            var title = ScrollRangeProbe.Title(window) ?? string.Empty;
            if (string.IsNullOrWhiteSpace(title) || !seen.Add(app))
            {
                continue;
            }

            try
            {
                var uia = ScrollAbilitySampler.ProbeNow(window);
                Console.WriteLine(
                    $"hscroll     {app} \"{Truncate(title, 50)}\" " +
                    $"win32={Format(ScrollRangeProbe.Probe(window))} uia={Format(uia)}");
            }
            catch (Exception exception)
            {
                Console.WriteLine($"hscroll     {app} probe failed: {exception.Message}");
            }
        }
    }

    private static string DescribeInstances(ForeignProcesses foreign)
    {
        if (foreign.Total == 0)
        {
            return "no others";
        }

        var parts = new List<string>(2);
        if (foreign.SameSession > 0)
        {
            parts.Add($"{foreign.SameSession} in this session");
        }

        if (foreign.OtherSessions > 0)
        {
            parts.Add($"{foreign.OtherSessions} in another session (cannot be controlled from here; cleared by a restart)");
        }

        var channel = SingleInstance.IsResponding ? "answering" : "NOT answering";
        return $"{string.Join(", ", parts)}, control channel {channel}";
    }

    private static int RunConsole()
    {
        ConsoleBridge.Attach();
        var log = new Logger(AppPaths.LogFile, echo: true);
        var (config, error) = LoadConfig(log);
        if (error is not null)
        {
            log.Warn($"Configuration problem: {error}. Using defaults.");
        }

        using var service = new WheelService(config, log);
        try
        {
            service.Install();
        }
        catch (Exception exception)
        {
            log.Error("Mouse hook installation failed", exception);
            return 1;
        }

        using var thumbWheel = new ThumbWheelGuard(log);
        thumbWheel.Apply(config);

        using var form = new Form
        {
            Text = "ThumbGlide",
            ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            Size = new Size(1, 1),
        };

        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            if (form.IsHandleCreated)
            {
                form.BeginInvoke(new Action(form.Close));
            }
        };

        Console.WriteLine("ThumbGlide for Windows is running in console mode. Press Ctrl+C to stop.");
        Console.WriteLine($"profile={config.Profile} fine_output={config.FineOutput} ctrl_wheel={Format(config.CtrlWheel)}");

        using var control = ControlServer.Start(command =>
        {
            switch (command)
            {
                case ControlCommands.Quit:
                    if (form.IsHandleCreated)
                    {
                        form.BeginInvoke(new Action(form.Close));
                    }

                    return null;

                case ControlCommands.Status:
                    return StatusLine.Describe(config, service, thumbWheel);

                default:
                    if (ControlCommands.TryParsePause(command, out _))
                    {
                        return "ERROR pause is not available in console mode";
                    }

                    return null;
            }
        });

        Application.Run(form);
        log.Info("Console session ended.");
        return 0;
    }

    private static int RunStatus()
    {
        ConsoleBridge.Attach();
        if (!SingleInstance.TryGetStatus(out var status))
        {
            Console.WriteLine("ThumbGlide is not running.");
            return 1;
        }

        // Values may contain spaces (hscroll_keep_titles holds window-title
        // fragments), so split on the next "key=" boundary rather than on
        // every space.
        var fields = Regex
            .Matches(status, @"(?<key>\w+)=(?<value>.*?)(?=\s+\w+=|$)")
            .Select(match => new[]
            {
                match.Groups["key"].Value,
                match.Groups["value"].Value.Trim(),
            })
            .ToList();

        var width = fields.Count == 0 ? 0 : fields.Max(parts => parts[0].Length);
        foreach (var parts in fields)
        {
            Console.WriteLine($"{parts[0].PadRight(width)}  {parts[1]}");
        }

        Console.WriteLine();
        Console.WriteLine("transformed  wheel packets rewritten by the model");
        Console.WriteLine("folded       horizontal events delivered as vertical");
        Console.WriteLine("hscroll_verdict  last scrollability verdict (horizontal/vertical/unknown)");
        Console.WriteLine("hscroll_probe_state  uia sampler state (uia/off/disabled)");
        Console.WriteLine("driver_inj   events that arrived pre-injected (mouse vendor driver)");
        Console.WriteLine("thumbwheel_state  reporting mode of the thumb wheel device");
        Console.WriteLine("passed       events left untouched (our own injections included)");
        Console.WriteLine("suppressed   events swallowed, fully or partially");
        Console.WriteLine("failed       injection failures that fell back to the original delta");
        Console.WriteLine("hook_reinstalls  automatic hook reinstalls triggered by the watchdog");
        Console.WriteLine("hook_age_ms      milliseconds since the last hook callback (-1 = none yet)");
        return 0;
    }

    private static int RunQuit()
    {
        ConsoleBridge.Attach();
        if (!SingleInstance.RequestQuit())
        {
            Console.WriteLine("ThumbGlide is not running.");
            return 1;
        }

        Console.WriteLine("ThumbGlide was asked to exit.");
        return 0;
    }

    private static int RunPause(int seconds)
    {
        ConsoleBridge.Attach();
        var command = $"{ControlCommands.Pause} {seconds}";
        if (!SingleInstance.TrySend(command, out var reply))
        {
            Console.WriteLine("ThumbGlide is not running.");
            return 1;
        }

        if (reply != ControlCommands.Ok)
        {
            Console.WriteLine(reply);
            return 1;
        }

        Console.WriteLine(seconds == 0
            ? "ThumbGlide resumed."
            : $"ThumbGlide paused for {seconds} seconds.");
        return 0;
    }

    private static int RunTray()
    {
        ConsoleWindow.DetachIfPrivate();

        if (SingleInstance.NotifyExistingInstance())
        {
            return 0;
        }

        var log = new Logger(AppPaths.LogFile, echo: false);
        ConfigureExceptionHandlers(log);

        // A wedged process from an older build can linger after a crash and
        // cannot be terminated without a restart. It must never stop the app
        // from starting again, but the user deserves to know why it is there.
        var foreign = SingleInstance.CountForeignProcesses();
        if (foreign.SameSession > 0)
        {
            log.Warn(
                "Another ThumbGlide process exists in this session but does not answer the control channel. " +
                "It is probably a wedged leftover; restart Windows to clear it.");
        }

        if (foreign.OtherSessions > 0)
        {
            log.Warn(
                $"{foreign.OtherSessions} ThumbGlide process " +
                (foreign.OtherSessions == 1 ? "entry is" : "entries are") +
                " listed in another session. They cannot be controlled from here and disappear on restart.");
        }

        var (config, error) = LoadConfig(log);
        AutoStart.MigrateLegacy();
        try
        {
            using var application = new TrayApplication(config, AppPaths.ConfigFile, log, error);
            using var control = ControlServer.Start(command =>
            {
                switch (command)
                {
                    case ControlCommands.Quit:
                        application.RequestExit();
                        return null;

                    case ControlCommands.Show:
                        application.RequestStatus();
                        return null;

                    case ControlCommands.Status:
                        return application.StatusReport();

                    default:
                        if (ControlCommands.TryParsePause(command, out var seconds))
                        {
                            application.RequestPause(seconds);
                            return null;
                        }

                        return null;
                }
            });

            Application.Run(application);
            log.Info("Tray application stopped.");
            return 0;
        }
        catch (Exception exception)
        {
            log.Error("Tray application failed to start", exception);
            MessageBox.Show(
                $"ThumbGlide could not start.\n\n{exception.Message}\n\nSee {AppPaths.LogFile} for details.",
                ProductName,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 1;
        }
    }

    private static (ThumbGlideConfig Config, string? Error) LoadConfig(Logger log)
    {
        try
        {
            var path = AppPaths.EnsureConfig();
            return (ThumbGlideConfig.Parse(File.ReadAllText(path)), null);
        }
        catch (Exception exception)
        {
            log.Error("Configuration could not be loaded; using defaults", exception);
            return (ThumbGlideConfig.Default, exception.Message);
        }
    }

    private static void ConfigureExceptionHandlers(Logger log)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, eventArgs) => log.Error("Unhandled UI thread exception", eventArgs.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
            log.Error("Unhandled exception", eventArgs.ExceptionObject as Exception);
    }

    private static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static string Format(ModifierWheelBehavior behavior) =>
        behavior == ModifierWheelBehavior.Passthrough ? "passthrough" : "accelerate";

    private static string Format(ThumbWheelMode mode) => mode switch
    {
        ThumbWheelMode.Native => "native",
        ThumbWheelMode.Keep => "keep",
        _ => "auto",
    };

    private static string Format(HorizontalProbeMode mode) =>
        mode == HorizontalProbeMode.Uia ? "uia" : "basic";

    private static string Format(HorizontalVerdict verdict) => verdict switch
    {
        HorizontalVerdict.Horizontal => "horizontal",
        HorizontalVerdict.Vertical => "vertical",
        _ => "unknown",
    };

    private static string Truncate(string value, int length) =>
        value.Length <= length ? value : value[..length];

    private static void PrintHelp()
    {
        Console.WriteLine($"{ProductName} {Version}");
        Console.WriteLine();
        Console.WriteLine("Intent-aware mouse-wheel acceleration for Windows.");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  ThumbGlide.exe                 start the tray application");
        Console.WriteLine("  ThumbGlide.exe --tray          same as above");
        Console.WriteLine("  ThumbGlide.exe --check         validate the configuration and exit");
        Console.WriteLine("  ThumbGlide.exe --diagnose      print environment, config and hook status");
        Console.WriteLine("  ThumbGlide.exe --console       run with console logging (Ctrl+C to stop)");
        Console.WriteLine("  ThumbGlide.exe --quit          stop a running instance gracefully");
        Console.WriteLine("  ThumbGlide.exe --status        print counters from the running instance");
        Console.WriteLine("  ThumbGlide.exe --pause [secs]  pause a running instance (0 resumes; default 30)");
        Console.WriteLine("  ThumbGlide.exe --help");
        Console.WriteLine("  ThumbGlide.exe --version");
        Console.WriteLine();
        Console.WriteLine($"Config: {AppPaths.ConfigFile}");
        Console.WriteLine($"Log:    {AppPaths.LogFile}");
    }
}

