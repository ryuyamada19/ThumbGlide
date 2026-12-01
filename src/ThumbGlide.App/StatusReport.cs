using ThumbGlide.Core;

namespace ThumbGlide.App;

/// <summary>
/// The single-line payload behind <c>--status</c>. Counters are read from a
/// different thread than the hook that increments them; on 64-bit reads are
/// atomic and on 32-bit a torn counter is harmless in a diagnostic.
/// </summary>
internal static class StatusLine
{
    public static string Describe(ThumbGlideConfig config, WheelService service, ThumbWheelGuard? thumbWheel = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(service);

        var fields = new List<string>(16)
        {
            $"profile={config.Profile}",
            $"hscroll_profile={config.EffectiveHorizontalProfile}",
            $"fallback={config.HorizontalFallback.ToString().ToLowerInvariant()}",
            $"hscroll_probe={config.HorizontalProbe.ToString().ToLowerInvariant()}",
            $"hscroll_verdict={service.LastVerdict.ToString().ToLowerInvariant()}",
            $"hscroll_probe_state={service.ScrollProbeState}",
            $"thumbwheel={config.ThumbWheel.ToString().ToLowerInvariant()}",
            $"enabled={(config.Enabled ? "true" : "false")}",
            $"transformed={service.TransformedPackets}",
            $"folded={service.FoldedHorizontalPackets}",
            $"driver_injected={service.DriverInjectedPackets}",
            $"passed={service.PassedThroughPackets}",
            $"suppressed={service.SuppressedPackets}",
            $"failed={service.InjectionFailures}",
            $"hook_reinstalls={service.HookReinstalls}",
            $"hook_age_ms={(service.HookActivityMilliseconds == 0 ? -1 : Environment.TickCount64 - service.HookActivityMilliseconds)}",
        };

        if (config.HorizontalFoldApps.Count > 0)
        {
            fields.Add($"hscroll_fold={string.Join(",", config.HorizontalFoldApps)}");
        }

        if (config.HorizontalKeepTitles.Count > 0)
        {
            fields.Add($"hscroll_keep_titles={string.Join(",", config.HorizontalKeepTitles)}");
        }

        if (thumbWheel is not null)
        {
            fields.Add($"thumbwheel_state={thumbWheel.State}");
        }

        return string.Join(" ", fields);
    }
}

