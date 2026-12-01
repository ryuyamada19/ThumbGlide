using ThumbGlide.Core;

namespace ThumbGlide.Tests;

internal static class HookWatchdogTests
{
    public static void Register()
    {
        Test.Add("watchdog: a missing hook is always reinstalled", () =>
        {
            Assert.True(HookWatchdog.ShouldReinstall(
                installed: false,
                nowMilliseconds: 100_000,
                lastCallbackMilliseconds: 0,
                mouseMoved: false));
        });

        Test.Add("watchdog: no cursor movement is not evidence", () =>
        {
            Assert.False(HookWatchdog.ShouldReinstall(
                installed: true,
                nowMilliseconds: 100_000,
                lastCallbackMilliseconds: 1_000,
                mouseMoved: false));
        });

        Test.Add("watchdog: an active mouse with a fresh callback is healthy", () =>
        {
            Assert.False(HookWatchdog.ShouldReinstall(
                installed: true,
                nowMilliseconds: 100_000,
                lastCallbackMilliseconds: 95_000,
                mouseMoved: true));
        });

        Test.Add("watchdog: a stale callback during cursor movement is reinstalled", () =>
        {
            Assert.True(HookWatchdog.ShouldReinstall(
                installed: true,
                nowMilliseconds: 100_000,
                lastCallbackMilliseconds: 60_000,
                mouseMoved: true));
        });

        Test.Add("watchdog: movement before the first callback is reinstalled", () =>
        {
            Assert.True(HookWatchdog.ShouldReinstall(
                installed: true,
                nowMilliseconds: 100_000,
                lastCallbackMilliseconds: 0,
                mouseMoved: true));
        });

        Test.Add("watchdog: a callback timestamp in the future is ignored", () =>
        {
            Assert.False(HookWatchdog.ShouldReinstall(
                installed: true,
                nowMilliseconds: 100_000,
                lastCallbackMilliseconds: 120_000,
                mouseMoved: true));
        });
    }
}
