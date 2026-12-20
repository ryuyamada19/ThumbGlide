using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ThumbGlide.App;
using ThumbGlide.App.Interop;
using ThumbGlide.Core;

namespace ThumbGlide.Windows.Tests;

internal static class Program
{
    private static string[] _skip = [];

    [STAThread]
    private static int Main(string[] args)
    {
        var failures = 0;
        _skip = args.Length >= 2 && args[0] == "--skip"
            ? args[1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];

        failures += Run("interop: INPUT layout matches the Win32 ABI", () =>
        {
            var expected = IntPtr.Size == 8 ? 40 : 28;
            Check.Equal(expected, Marshal.SizeOf<NativeMethods.Input>(), "INPUT size");
        });

        failures += Run("hook: low-level mouse hook can be installed", () =>
        {
            Check.True(WheelService.TryProbe(out var error), $"SetWindowsHookEx failed: {error}");
        });

        failures += Run("hook: the watchdog can replace a live hook", () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "thumbglide-smoke", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                var log = new Logger(Path.Combine(directory, "watchdog.log"), echo: false);
                using var service = new WheelService(ThumbGlideConfig.Default, log);
                service.Install();

                Check.True(service.TryReinstall(out var error), $"reinstall failed: {error}");
                Check.True(service.IsInstalled, "the replacement hook is not installed");
                Check.Equal(1, service.HookReinstalls, "reinstall count");
                Check.True(service.HookActivityMilliseconds > 0, "the reinstall did not reset the heartbeat");
            }
            finally
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        });

        failures += Run("hook: tagged injection is observed and never re-transformed", () =>
        {
            WithHook(ThumbGlideConfig.Default, service =>
            {
                Check.True(
                    WheelInjector.TrySendDirect(new[] { 120 }, horizontal: false, out var error),
                    $"SendInput failed with error {error}");

                Check.True(
                    WaitFor(() => service.PassedThroughPackets > 0),
                    "the hook did not observe the injected event");
                Check.Equal(0L, service.TransformedPackets, "our own injection must bypass the model");
            });
        });

        failures += Run("hook: untagged injected wheel input is transformed", () =>
        {
            // Mouse vendor software and precision-touchpad drivers deliver wheel
            // input through SendInput with an empty dwExtraInfo, so these events
            // are LLMHF_INJECTED but are still real user intent.
            WithHook(ThumbGlideConfig.Default, service =>
            {
                Check.True(SendUntagged(120, horizontal: false), "SendInput failed");

                Check.True(
                    WaitFor(() => service.TransformedPackets > 0),
                    "driver-injected wheel input never reached the model");
            });
        });

        failures += Run("hook: driver-injected horizontal input folds to vertical", () =>
        {
            var config = ThumbGlideConfig.Default with { HorizontalFallback = HorizontalFallbackMode.Always };

            WithHook(config, service =>
            {
                Check.True(SendUntagged(120, horizontal: true), "SendInput failed");

                Check.True(
                    WaitFor(() => service.FoldedHorizontalPackets > 0),
                    "the thumb-wheel event was never folded");
                Check.True(service.TransformedPackets > 0, "the folded delta never reached the model");
            });
        });

        failures += Run("injector: queue runs off the calling thread and replays the original on failure", () =>
        {
            var sends = new List<int>();
            var threads = new List<int>();
            var reported = new List<int>();

            using var injector = new WheelInjector(
                onFailure: error =>
                {
                    lock (sends)
                    {
                        reported.Add(error);
                    }
                },
                send: (ReadOnlySpan<int> deltas, bool horizontal) =>
                {
                    lock (sends)
                    {
                        threads.Add(Environment.CurrentManagedThreadId);
                        sends.Add(deltas[0]);

                        // First attempt fails; the fail-open replay succeeds.
                        return sends.Count == 1 ? 5 : 0;
                    }
                });

            Check.True(injector.TryEnqueue(new[] { 480 }, 120, horizontal: false), "TryEnqueue failed");

            var deadline = Environment.TickCount64 + 2000;
            while (Environment.TickCount64 < deadline && injector.FailedPackets == 0)
            {
                Thread.Sleep(10);
            }

            lock (sends)
            {
                Check.Equal(1L, injector.FailedPackets, "failed packets");
                Check.True(sends.Count >= 2, "the original delta was not replayed");
                Check.Equal(120, sends[1], "replayed delta");
                Check.True(
                    threads.TrueForAll(id => id != Environment.CurrentManagedThreadId),
                    "injection ran on the calling thread");
                Check.True(reported.Contains(5), "the failure was not reported");
            }
        });

        failures += Run("injector: queued packets are delivered off the hook thread", () =>
        {
            using var injector = new WheelInjector();
            Check.True(injector.TryEnqueue(new[] { 120 }, 120, horizontal: false), "TryEnqueue failed");

            var deadline = Environment.TickCount64 + 2000;
            while (Environment.TickCount64 < deadline && injector.SentPackets == 0)
            {
                Thread.Sleep(10);
            }

            Check.True(injector.SentPackets > 0, "the injector worker did not send the packet");
            Check.Equal(0L, injector.FailedPackets, "injection failures");
        });

        failures += Run("control channel: a server answers and does not keep the process alive", () =>
        {
            var pipe = UniquePipeName();
            using var server = ControlServer.Start(_ => null, pipe);
            Check.True(SingleInstance.TrySend(ControlCommands.Ping, pipe, out var reply), "no reply from the control server");
            Check.Equal(ControlCommands.Ok, reply, "control reply");
        });

        failures += Run("control channel: a status reply carries a payload", () =>
        {
            var pipe = UniquePipeName();
            using var server = ControlServer.Start(
                command => command == ControlCommands.Status ? "profile=fast folded=3" : null,
                pipe);

            Check.True(SingleInstance.TrySend(ControlCommands.Status, pipe, out var status), "no status reply");
            Check.Equal("profile=fast folded=3", status, "status payload");
        });

        failures += Run("control channel: pause durations are parsed", () =>
        {
            Check.True(ControlCommands.TryParsePause("PAUSE", out var bare), "a bare PAUSE is valid");
            Check.Equal(30, bare, "bare pause duration");

            Check.True(ControlCommands.TryParsePause("PAUSE 0", out var resume), "PAUSE 0 is valid");
            Check.Equal(0, resume, "resume duration");

            Check.True(ControlCommands.TryParsePause("pause 90", out var ninety), "a lowercase command is valid");
            Check.Equal(90, ninety, "explicit pause duration");

            Check.True(!ControlCommands.TryParsePause("PAUSE soon", out _), "a non-number must be rejected");
            Check.True(!ControlCommands.TryParsePause("PAUSE 86401", out _), "an oversized pause must be rejected");
            Check.True(!ControlCommands.TryParsePause("PAUSED", out _), "a prefix must not match");
        });

        failures += Run("fallback: vertical-only controls fold, horizontally scrollable ones do not", () =>
        {
            using var form = new Form
            {
                ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
                Size = new Size(340, 220),
            };

            var tall = new TextBox
            {
                Multiline = true,
                WordWrap = true,
                ScrollBars = ScrollBars.Vertical,
                Bounds = new Rectangle(0, 0, 320, 100),
                Text = string.Join(Environment.NewLine, Enumerable.Range(0, 400).Select(index => "line " + index)),
            };

            var wide = new TextBox
            {
                Multiline = true,
                WordWrap = false,
                ScrollBars = ScrollBars.Both,
                Bounds = new Rectangle(0, 110, 320, 100),
                Text = new string('x', 800),
            };

            form.Controls.Add(tall);
            form.Controls.Add(wide);

            try
            {
                form.Show();
                Application.DoEvents();

                Check.Equal(
                    HorizontalVerdict.Vertical,
                    ScrollRangeProbe.Probe(tall.Handle),
                    "a word-wrapped control with only vertical content");
                Check.Equal(
                    HorizontalVerdict.Horizontal,
                    ScrollRangeProbe.Probe(wide.Handle),
                    "a control with a horizontal scroll range");
                Check.Equal(
                    HorizontalVerdict.Unknown,
                    ScrollRangeProbe.Probe(IntPtr.Zero),
                    "no window");
            }
            finally
            {
                form.Close();
            }
        });

        failures += Run("probe: window metadata is readable without accessibility", () =>
        {
            using var form = new Form
            {
                ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
                Size = new Size(200, 120),
            };

            try
            {
                form.Show();
                Application.DoEvents();

                var process = ScrollRangeProbe.ProcessName(form.Handle);
                var current = Process.GetCurrentProcess().ProcessName;
                Check.True(
                    string.Equals(process, current, StringComparison.OrdinalIgnoreCase),
                    $"process name was '{process}', expected '{current}'");
                Check.True(
                    !string.IsNullOrEmpty(ScrollRangeProbe.ClassName(form.Handle)),
                    "class name was empty");
                Check.True(
                    !ScrollRangeProbe.IsChromium(form.Handle),
                    "a WinForms window must not count as Chromium");
            }
            finally
            {
                form.Close();
            }
        });

        failures += Run("probe: the UI Automation sampler never blocks on a cache miss", () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "thumbglide-smoke", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                var log = new Logger(Path.Combine(directory, "probe.log"), echo: false);
                var config = ThumbGlideConfig.Default with
                {
                    HorizontalFallback = HorizontalFallbackMode.Auto,
                    HorizontalProbe = HorizontalProbeMode.Uia,
                };

                using var form = new Form
                {
                    ShowInTaskbar = false,
                    FormBorderStyle = FormBorderStyle.None,
                    StartPosition = FormStartPosition.Manual,
                    Location = new Point(-32000, -32000),
                    Size = new Size(200, 120),
                };

                form.Show();
                Application.DoEvents();

                using var sampler = new ScrollAbilitySampler(log);
                sampler.Configure(config);

                var watch = Stopwatch.StartNew();
                var verdict = sampler.Get(form.Handle);
                watch.Stop();

                Check.Equal(HorizontalVerdict.Unknown, verdict, "a cache miss");
                Check.True(
                    watch.ElapsedMilliseconds < 100,
                    $"the sampler blocked the caller for {watch.ElapsedMilliseconds}ms");

                form.Close();
            }
            finally
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        });

        failures += Run("probe: a title change refreshes a cached verdict", () =>
        {
            Check.True(
                ScrollAbilitySampler.ShouldRefreshForTitle(1, "wide page", "narrow page"),
                "a changed title must refresh");
            Check.True(
                !ScrollAbilitySampler.ShouldRefreshForTitle(1, "wide page", "wide page"),
                "an unchanged title must not refresh");
            Check.True(
                !ScrollAbilitySampler.ShouldRefreshForTitle(1, "wide page", string.Empty),
                "an unreadable title must not churn");
            Check.True(
                !ScrollAbilitySampler.ShouldRefreshForTitle(0, "wide page", "narrow page"),
                "an unsampled window must not refresh");

            var directory = Path.Combine(Path.GetTempPath(), "thumbglide-smoke", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                var log = new Logger(Path.Combine(directory, "probe.log"), echo: false);
                var config = ThumbGlideConfig.Default with
                {
                    HorizontalFallback = HorizontalFallbackMode.Auto,
                    HorizontalProbe = HorizontalProbeMode.Uia,
                };

                using var form = new Form
                {
                    Text = "first page",
                    ShowInTaskbar = false,
                    FormBorderStyle = FormBorderStyle.None,
                    StartPosition = FormStartPosition.Manual,
                    Location = new Point(-32000, -32000),
                    Size = new Size(200, 120),
                };

                form.Show();
                Application.DoEvents();

                using var sampler = new ScrollAbilitySampler(log);
                sampler.Configure(config);

                Check.True(
                    sampler.ObserveForeground(form.Handle),
                    "the first observation queues a probe");

                var deadline = Environment.TickCount64 + 5_000;
                while (!sampler.HasSample(form.Handle) && Environment.TickCount64 < deadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(20);
                }

                Check.True(sampler.HasSample(form.Handle), "the probe did not produce a sample");
                Check.True(
                    !sampler.ObserveForeground(form.Handle),
                    "an unchanged title must not queue another probe");

                form.Text = "second page";
                Application.DoEvents();

                Check.True(
                    sampler.ObserveForeground(form.Handle),
                    "a changed title queues another probe");
                Check.True(
                    !sampler.ObserveForeground(form.Handle),
                    "the refreshed title is remembered");

                form.Close();
            }
            finally
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        });

        failures += Run("menu: every tray item is keyboard and screen-reader reachable", () =>
        {
            var menu = BuildMenu();
            try
            {
                var problems = MenuAccessibility.Problems(menu.Strip);
                Check.True(
                    problems.Count == 0,
                    "accessibility problems: " + string.Join("; ", problems));
                Check.Equal("ThumbGlide menu", menu.Strip.AccessibleName, "menu name");
                Check.True(menu.Strip.Items.Count >= 11, "top-level item count");
            }
            finally
            {
                menu.Strip.Dispose();
            }
        });

        failures += Run("menu: checked state follows the configuration", () =>
        {
            var config = ThumbGlideConfig.Default with
            {
                Profile = "precision",
                HorizontalFallback = HorizontalFallbackMode.Always,
            };
            var menu = BuildMenu(config, autoStartEnabled: true);
            try
            {
                Check.True(menu.Profiles["precision"].Checked, "the configured profile is checked");
                Check.True(
                    menu.Priorities[HorizontalFallbackMode.Always].Checked,
                    "the configured priority is checked");
                Check.True(menu.AutoStart.Checked, "autostart reflects the startup state");
                Check.True(!menu.Resume.Enabled, "resume starts disabled while not paused");
                Check.Equal(AccelerationProfiles.All.Count, menu.Profiles.Count, "profile item count");
                Check.Equal(3, menu.Priorities.Count, "priority item count");
                Check.Equal(
                    4,
                    menu.Pause.DropDownItems.OfType<ToolStripMenuItem>().Count(),
                    "pause item count");
            }
            finally
            {
                menu.Strip.Dispose();
            }
        });

        failures += Run("menu: the audit reports missing labels and duplicate keys", () =>
        {
            using var strip = new ContextMenuStrip();
            strip.Items.Add(new ToolStripMenuItem("&Alpha"));
            strip.Items.Add(new ToolStripMenuItem("&Again"));

            var problems = MenuAccessibility.Problems(strip);
            Check.True(
                problems.Any(p => p.Contains("missing AccessibleName", StringComparison.Ordinal)),
                "a missing accessible name was not reported");
            Check.True(
                problems.Any(p => p.Contains("missing AccessibleDescription", StringComparison.Ordinal)),
                "a missing accessible description was not reported");
            Check.True(
                problems.Any(p => p.Contains("already used by", StringComparison.Ordinal)),
                "the duplicate access key was not reported");
        });

        failures += Run("menu: access-key parsing skips escaped ampersands", () =>
        {
            Check.Equal((char?)'E', MenuAccessibility.AccessKey("&Enabled"), "leading key");
            Check.Equal((char?)'c', MenuAccessibility.AccessKey("A && B &c"), "escaped ampersand");
            Check.Equal<char?>(null, MenuAccessibility.AccessKey("No key"), "no key");
            Check.Equal<char?>(null, MenuAccessibility.AccessKey(null), "null text");
        });

        Console.WriteLine();
        Console.WriteLine(failures == 0 ? "windows smoke tests passed" : $"{failures} windows smoke test(s) failed");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// Runs <paramref name="body"/> against a live <see cref="WheelService"/>.
    /// The hook must live on its own message-pumping thread: injecting from the
    /// thread that owns the hook deadlocks inside win32k, so this arrangement is
    /// both the production shape and a test of it.
    /// </summary>
    private static void WithHook(ThumbGlideConfig config, Action<WheelService> body)
    {
        var directory = Path.Combine(Path.GetTempPath(), "thumbglide-smoke", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            var log = new Logger(Path.Combine(directory, "smoke.log"), echo: false);
            using var service = new WheelService(config, log);

            Form? form = null;
            var ready = new ManualResetEventSlim();
            var hookThread = new Thread(() =>
            {
                form = new Form
                {
                    ShowInTaskbar = false,
                    FormBorderStyle = FormBorderStyle.None,
                    StartPosition = FormStartPosition.Manual,
                    Location = new Point(-32000, -32000),
                    Size = new Size(1, 1),
                };

                service.Install();
                ready.Set();
                Application.Run(form);
            })
            {
                IsBackground = true,
                Name = "thumbglide smoke hook",
            };
            hookThread.SetApartmentState(ApartmentState.STA);
            hookThread.Start();

            Check.True(ready.Wait(TimeSpan.FromSeconds(5)), "the hook thread did not start");

            try
            {
                body(service);
            }
            finally
            {
                if (form is { IsHandleCreated: true } running)
                {
                    running.BeginInvoke(new Action(running.Close));
                }

                Check.True(hookThread.Join(TimeSpan.FromSeconds(5)), "the hook thread did not stop");
            }
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>Builds the real tray menu with no-op callbacks for inspection.</summary>
    private static TrayMenu BuildMenu(
        ThumbGlideConfig? config = null,
        bool autoStartEnabled = false) =>
        TrayMenu.Create(
            config ?? ThumbGlideConfig.Default,
            autoStartEnabled,
            new TrayMenuHandlers(
                SetEnabled: _ => { },
                SetProfile: _ => { },
                SetPriority: _ => { },
                PauseFor: _ => { },
                Resume: () => { },
                ToggleAutoStart: () => { },
                ReloadConfig: () => { },
                OpenConfig: () => { },
                ViewLog: () => { },
                Exit: () => { }));

    /// <summary>Pumps messages until <paramref name="condition"/> holds.</summary>
    private static bool WaitFor(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
            {
                return true;
            }

            Application.DoEvents();
            Thread.Sleep(10);
        }

        return condition();
    }

    /// <summary>An isolated control-channel name so tests never talk to the tray.</summary>
    private static string UniquePipeName() => "ThumbGlide.Control.test." + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Sends a wheel event the way mouse vendor software does: through
    /// SendInput, with no ThumbGlide tag in <c>dwExtraInfo</c>.
    /// </summary>
    private static bool SendUntagged(int delta, bool horizontal)
    {
        var input = new NativeMethods.Input
        {
            Type = NativeMethods.InputMouse,
            Data = new NativeMethods.InputUnion
            {
                Mouse = new NativeMethods.MouseInput
                {
                    MouseData = unchecked((uint)delta),
                    Flags = horizontal ? NativeMethods.MouseEventFHWheel : NativeMethods.MouseEventFWheel,
                    ExtraInfo = IntPtr.Zero,
                },
            },
        };

        return NativeMethods.SendInput(1, new[] { input }, Marshal.SizeOf<NativeMethods.Input>()) == 1;
    }

    private static int Run(string name, Action body)
    {
        if (_skip.Any(skip => name.Contains(skip, StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine($"SKIP  {name}");
            return 0;
        }

        try
        {
            body();
            Console.WriteLine($"PASS  {name}");
            return 0;
        }
        catch (Exception exception)
        {
            Console.WriteLine($"FAIL  {name}");
            Console.WriteLine($"      {exception.GetType().Name}: {exception.Message}");
            return 1;
        }
    }
}

internal static class Check
{
    public static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    public static void Equal<T>(T expected, T actual, string context)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{context}: expected {expected}, got {actual}");
        }
    }
}
