using ThumbGlide.Core;

namespace ThumbGlide.Tests;

internal static class VelocityTests
{
    public static void Register()
    {
        Test.Add("velocity: first sample uses the profile minimum", () =>
        {
            var estimator = new VelocityEstimator(AccelerationProfiles.Balanced.Velocity);
            var sample = estimator.Observe(0, 1, 120);
            Assert.Near(1.0, sample.Multiplier);
            Assert.Near(0.0, sample.Filtered);
        });

        Test.Add("velocity: sustained fast cadence approaches the ceiling", () =>
        {
            var estimator = new VelocityEstimator(AccelerationProfiles.Balanced.Velocity);
            long timestamp = 0;
            VelocitySample sample = default;
            for (var index = 0; index < 200; ++index)
            {
                sample = estimator.Observe(timestamp, 1, 120);
                timestamp += 5_000;
            }

            Assert.True(sample.Multiplier > 3.99, $"expected near 4x, got {sample.Multiplier}");
            Assert.True(sample.Multiplier <= 4.0 + 1e-12, $"expected a bounded multiplier, got {sample.Multiplier}");
        });

        Test.Add("velocity: slow deliberate cadence stays at the floor", () =>
        {
            var estimator = new VelocityEstimator(AccelerationProfiles.Balanced.Velocity);
            long timestamp = 0;
            VelocitySample sample = default;
            for (var index = 0; index < 6; ++index)
            {
                sample = estimator.Observe(timestamp, 1, 120);
                timestamp += 600_000;
            }

            Assert.Near(1.0, sample.Multiplier);
        });

        Test.Add("velocity: reversal resets acceleration immediately", () =>
        {
            var estimator = new VelocityEstimator(AccelerationProfiles.Balanced.Velocity);
            long timestamp = 0;
            for (var index = 0; index < 60; ++index)
            {
                estimator.Observe(timestamp, 1, 120);
                timestamp += 5_000;
            }

            var reversed = estimator.Observe(timestamp, -1, 120);
            Assert.Near(1.0, reversed.Multiplier);

            var resumed = estimator.Observe(timestamp + 5_000, -1, 120);
            Assert.True(resumed.Multiplier > 2.0, $"expected acceleration to rebuild, got {resumed.Multiplier}");
        });

        Test.Add("velocity: a long pause decays filtered intensity", () =>
        {
            var estimator = new VelocityEstimator(AccelerationProfiles.Balanced.Velocity);
            long timestamp = 0;
            VelocitySample sample = default;
            for (var index = 0; index < 100; ++index)
            {
                sample = estimator.Observe(timestamp, 1, 120);
                timestamp += 5_000;
            }

            var before = sample.Multiplier;
            var afterPause = estimator.Observe(timestamp + 2_000_000, 1, 120);
            Assert.True(afterPause.Multiplier < before, $"expected decay below {before}, got {afterPause.Multiplier}");
            Assert.True(afterPause.Multiplier < 3.1, $"expected a sharp drop, got {afterPause.Multiplier}");
        });

        Test.Add("velocity: high-resolution cadence normalizes to detents", () =>
        {
            var fine = new VelocityEstimator(AccelerationProfiles.Balanced.Velocity);
            var coarse = new VelocityEstimator(AccelerationProfiles.Balanced.Velocity);

            fine.Observe(0, 1, 30);
            coarse.Observe(0, 1, 120);
            var fineSample = fine.Observe(10_000, 1, 30);
            var coarseSample = coarse.Observe(40_000, 1, 120);

            Assert.Near(40.0, fineSample.IntervalMs);
            Assert.Near(coarseSample.Multiplier, fineSample.Multiplier);
        });

        Test.Add("velocity: non-monotonic timestamps reset state", () =>
        {
            var estimator = new VelocityEstimator(AccelerationProfiles.Balanced.Velocity);
            long timestamp = 0;
            for (var index = 0; index < 40; ++index)
            {
                estimator.Observe(timestamp, 1, 120);
                timestamp += 5_000;
            }

            var sample = estimator.Observe(timestamp - 50_000, 1, 120);
            Assert.Near(1.0, sample.Multiplier);
        });

        Test.Add("velocity: reset clears accumulated state", () =>
        {
            var estimator = new VelocityEstimator(AccelerationProfiles.Balanced.Velocity);
            for (long index = 0; index < 40; ++index)
            {
                estimator.Observe(index * 5_000, 1, 120);
            }

            estimator.Reset();
            var sample = estimator.Observe(500_000, 1, 120);
            Assert.Near(1.0, sample.Multiplier);
        });

        Test.Add("velocity: invalid configurations are rejected", () =>
        {
            Assert.Throws<ArgumentException>(() => new VelocityEstimator(new VelocityConfig { FastIntervalMs = 0.0 }));
            Assert.Throws<ArgumentException>(() => new VelocityEstimator(new VelocityConfig { SlowIntervalMs = 40.0, FastIntervalMs = 45.0 }));
            Assert.Throws<ArgumentException>(() => new VelocityEstimator(new VelocityConfig { MinMultiplier = 0.0 }));
            Assert.Throws<ArgumentException>(() => new VelocityEstimator(new VelocityConfig { MinMultiplier = 2.0, MaxMultiplier = 1.0 }));
            Assert.Throws<ArgumentException>(() => new VelocityEstimator(new VelocityConfig { Smoothing = 0.0 }));
            Assert.Throws<ArgumentException>(() => new VelocityEstimator(new VelocityConfig { Smoothing = 1.5 }));
            Assert.Throws<ArgumentException>(() => new VelocityEstimator(new VelocityConfig { CurvePower = -1.0 }));
        });

        Test.Add("velocity: invalid observations are rejected", () =>
        {
            var estimator = new VelocityEstimator(AccelerationProfiles.Balanced.Velocity);
            Assert.Throws<ArgumentOutOfRangeException>(() => estimator.Observe(0, 0, 120));
            Assert.Throws<ArgumentOutOfRangeException>(() => estimator.Observe(0, 2, 120));
            Assert.Throws<ArgumentOutOfRangeException>(() => estimator.Observe(0, 1, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => estimator.Observe(-1, 1, 120));
        });
    }
}
