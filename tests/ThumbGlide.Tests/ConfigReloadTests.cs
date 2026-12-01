using ThumbGlide.Core;

namespace ThumbGlide.Tests;

internal static class ConfigReloadTests
{
    public static void Register()
    {
        Test.Add("reload: identical text is not applied again", () =>
        {
            var tracker = new ConfigReloadTracker();
            tracker.MarkApplied("profile = balanced\n");

            Assert.True(tracker.IsUnchanged("profile = balanced\n"));
            Assert.False(tracker.IsUnchanged("profile = fast\n"));
        });

        Test.Add("reload: changed text is applied", () =>
        {
            var tracker = new ConfigReloadTracker();
            tracker.MarkApplied("profile = balanced\n");

            Assert.False(tracker.IsUnchanged("profile = fast\n"));
            tracker.MarkApplied("profile = fast\n");
            Assert.True(tracker.IsUnchanged("profile = fast\n"));
        });

        Test.Add("reload: three retries are allowed before giving up", () =>
        {
            var tracker = new ConfigReloadTracker();

            Assert.True(tracker.RegisterFailure(), "first retry");
            Assert.True(tracker.RegisterFailure(), "second retry");
            Assert.True(tracker.RegisterFailure(), "third retry");
            Assert.False(tracker.RegisterFailure(), "budget exhausted");
            Assert.Equal(4, tracker.Failures);
        });

        Test.Add("reload: a successful apply clears the retry budget", () =>
        {
            var tracker = new ConfigReloadTracker();
            tracker.RegisterFailure();
            tracker.RegisterFailure();

            tracker.MarkApplied("profile = fast\n");

            Assert.Equal(0, tracker.Failures);
            Assert.True(tracker.RegisterFailure(), "a fresh failure starts a new budget");
        });

        Test.Add("reload: self-write suppression covers only its window", () =>
        {
            var tracker = new ConfigReloadTracker();
            tracker.Suppress(nowMilliseconds: 1_000, durationMilliseconds: 1_500);

            Assert.True(tracker.IsSuppressed(1_000));
            Assert.True(tracker.IsSuppressed(2_499));
            Assert.False(tracker.IsSuppressed(2_500));
        });
    }
}
