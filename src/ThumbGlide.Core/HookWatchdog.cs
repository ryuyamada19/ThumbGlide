namespace ThumbGlide.Core;

/// <summary>
/// Decides when a low-level mouse hook is presumed dead. Windows silently
/// removes a hook whose callback stops returning in time, and the hook handle
/// stays non-zero, so the app cannot simply ask whether it is still installed.
///
/// The usable local signal is indirect: the cursor keeps moving while the
/// callback has not run for a while. Cursor movement is used instead of
/// <c>GetLastInputInfo</c> because keyboard-only input would otherwise look
/// like a dead hook while the user types.
/// </summary>
public static class HookWatchdog
{
    /// <summary>Callback silence treated as a dropped hook while the mouse is active.</summary>
    public const int StaleSeconds = 30;

    /// <summary>
    /// True when the hook should be reinstalled. <paramref name="mouseMoved"/>
    /// is whether the cursor moved since the previous check; it is the evidence
    /// that the user is actually using the mouse.
    /// </summary>
    public static bool ShouldReinstall(
        bool installed,
        long nowMilliseconds,
        long lastCallbackMilliseconds,
        bool mouseMoved)
    {
        if (!installed)
        {
            return true;
        }

        if (!mouseMoved)
        {
            return false;
        }

        if (lastCallbackMilliseconds <= 0)
        {
            return true;
        }

        var callbackAge = nowMilliseconds - lastCallbackMilliseconds;
        if (callbackAge < 0)
        {
            // A non-monotonic clock is not evidence of a dead hook.
            return false;
        }

        return callbackAge > StaleSeconds * 1000L;
    }
}
