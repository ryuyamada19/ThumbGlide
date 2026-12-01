using ThumbGlide.Core;

namespace ThumbGlide.Tests;

internal static class HorizontalPolicyTests
{
    public static void Register()
    {
        Test.Add("policy: auto folds only on positive vertical evidence", () =>
        {
            Assert.False(HorizontalPolicy.ShouldFold(HorizontalFallbackMode.Auto, HorizontalVerdict.Horizontal));
            Assert.True(HorizontalPolicy.ShouldFold(HorizontalFallbackMode.Auto, HorizontalVerdict.Vertical));
            Assert.False(HorizontalPolicy.ShouldFold(HorizontalFallbackMode.Auto, HorizontalVerdict.Unknown));
        });

        Test.Add("policy: always folds unknown surfaces", () =>
        {
            Assert.True(HorizontalPolicy.ShouldFold(HorizontalFallbackMode.Always, HorizontalVerdict.Unknown));
            Assert.True(HorizontalPolicy.ShouldFold(HorizontalFallbackMode.Always, HorizontalVerdict.Horizontal));
            Assert.True(HorizontalPolicy.ShouldFold(HorizontalFallbackMode.Always, HorizontalVerdict.Vertical));
        });

        Test.Add("policy: hscroll_apps wins over every mode", () =>
        {
            Assert.False(HorizontalPolicy.ShouldFold(
                HorizontalFallbackMode.Always, HorizontalVerdict.Vertical, appKeepsHorizontal: true));
            Assert.False(HorizontalPolicy.ShouldFold(
                HorizontalFallbackMode.Auto, HorizontalVerdict.Vertical, appKeepsHorizontal: true));
        });

        Test.Add("policy: hscroll_fold_apps forces vertical on unclassified surfaces", () =>
        {
            Assert.True(HorizontalPolicy.ShouldFold(
                HorizontalFallbackMode.Auto, HorizontalVerdict.Unknown, appFoldsVertical: true));
            Assert.True(HorizontalPolicy.ShouldFold(
                HorizontalFallbackMode.Auto, HorizontalVerdict.Horizontal, appFoldsVertical: true));
            Assert.False(HorizontalPolicy.ShouldFold(
                HorizontalFallbackMode.Off, HorizontalVerdict.Unknown, appFoldsVertical: true));
        });

        Test.Add("policy: hscroll_apps wins over hscroll_fold_apps", () =>
        {
            Assert.False(HorizontalPolicy.ShouldFold(
                HorizontalFallbackMode.Always,
                HorizontalVerdict.Vertical,
                appKeepsHorizontal: true,
                appFoldsVertical: true));
            Assert.False(HorizontalPolicy.ShouldFold(
                HorizontalFallbackMode.Auto,
                HorizontalVerdict.Unknown,
                appKeepsHorizontal: true,
                appFoldsVertical: true));
        });

        Test.Add("policy: off never folds", () =>
        {
            Assert.False(HorizontalPolicy.ShouldFold(HorizontalFallbackMode.Off, HorizontalVerdict.Vertical));
            Assert.False(HorizontalPolicy.ShouldFold(HorizontalFallbackMode.Off, HorizontalVerdict.Horizontal));
        });
    }
}
