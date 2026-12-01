namespace ThumbGlide.Core;

/// <summary>
/// What Windows reports about sideways scrolling in the focused surface.
/// <see cref="Unknown"/> means no signal is available: Firefox and most
/// custom-drawn windows expose no scroll state, and a Chromium probe may not
/// have answered yet.
/// </summary>
public enum HorizontalVerdict
{
    Unknown,
    Horizontal,
    Vertical,
}

/// <summary>
/// Decides whether a horizontal thumb-wheel packet is folded into vertical
/// scrolling.
///
/// <c>auto</c> folds only on positive evidence that the target cannot scroll
/// sideways. That direction matters: a window that reports nothing (Firefox,
/// custom-drawn surfaces) keeps its horizontal behaviour, because hijacking a
/// wheel that does work is worse than leaving one that does nothing alone.
/// <c>hscroll_fold_apps</c> is the deliberate exception: it names the
/// processes where the user has decided that folding is the better trade.
/// </summary>
public static class HorizontalPolicy
{
    public static bool ShouldFold(
        HorizontalFallbackMode mode,
        HorizontalVerdict verdict,
        bool appKeepsHorizontal = false,
        bool appFoldsVertical = false)
    {
        if (appKeepsHorizontal)
        {
            return false;
        }

        return mode switch
        {
            HorizontalFallbackMode.Off => false,
            HorizontalFallbackMode.Always => true,
            _ => appFoldsVertical || verdict == HorizontalVerdict.Vertical,
        };
    }
}
