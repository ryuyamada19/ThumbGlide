using ThumbGlide.Core;

namespace ThumbGlide.Tests;

internal static class TransformerTests
{
    public static void Register()
    {
        Test.Add("transformer: balanced baseline is transparent", () =>
        {
            var transformer = new WheelTransformer(AccelerationProfiles.Balanced.Velocity);
            Span<int> buffer = stackalloc int[WheelTransformer.DefaultMaxEventsPerInput];

            Assert.Equal(1, transformer.Transform(120, 0, buffer));
            Assert.Equal(120, buffer[0]);

            Assert.Equal(1, transformer.Transform(120, 500_000, buffer));
            Assert.Equal(120, buffer[0]);
        });

        Test.Add("transformer: zero deltas produce no output", () =>
        {
            var transformer = new WheelTransformer(AccelerationProfiles.Balanced.Velocity);
            Span<int> buffer = stackalloc int[WheelTransformer.DefaultMaxEventsPerInput];
            Assert.Equal(0, transformer.Transform(0, 0, buffer));
        });

        Test.Add("transformer: precision floor emits a sub-detent delta", () =>
        {
            var transformer = new WheelTransformer(AccelerationProfiles.Precision.Velocity);
            Span<int> buffer = stackalloc int[WheelTransformer.DefaultMaxEventsPerInput];

            Assert.Equal(1, transformer.Transform(120, 0, buffer));
            Assert.Equal(84, buffer[0]);
        });

        Test.Add("transformer: compatibility mode accumulates sub-detent output", () =>
        {
            var transformer = new WheelTransformer(AccelerationProfiles.Precision.Velocity, fineOutput: false);
            Span<int> buffer = stackalloc int[WheelTransformer.DefaultMaxEventsPerInput];

            Assert.Equal(0, transformer.Transform(120, 0, buffer));
            Assert.Equal(1, transformer.Transform(120, 500_000, buffer));
            Assert.Equal(120, buffer[0]);
        });

        Test.Add("transformer: compatibility mode converts fine input into whole notches", () =>
        {
            var transformer = new WheelTransformer(AccelerationProfiles.Balanced.Velocity, fineOutput: false);
            Span<int> buffer = stackalloc int[WheelTransformer.DefaultMaxEventsPerInput];

            long timestamp = 0;
            for (var index = 0; index < 3; ++index)
            {
                Assert.Equal(0, transformer.Transform(30, timestamp, buffer));
                timestamp += 500_000;
            }

            Assert.Equal(1, transformer.Transform(30, timestamp, buffer));
            Assert.Equal(120, buffer[0]);
        });

        Test.Add("transformer: fine input keeps native precision", () =>
        {
            var transformer = new WheelTransformer(AccelerationProfiles.Balanced.Velocity);
            Span<int> buffer = stackalloc int[WheelTransformer.DefaultMaxEventsPerInput];

            Assert.Equal(1, transformer.Transform(30, 0, buffer));
            Assert.Equal(30, buffer[0]);

            Assert.Equal(1, transformer.Transform(30, 10_000, buffer));
            Assert.True(buffer[0] > 30, $"expected accelerated fine output, got {buffer[0]}");
        });

        Test.Add("transformer: fast cadence emits extra whole detents", () =>
        {
            var transformer = new WheelTransformer(AccelerationProfiles.Balanced.Velocity);
            Span<int> buffer = stackalloc int[WheelTransformer.DefaultMaxEventsPerInput];

            var total = 0;
            for (var index = 0; index < 10; ++index)
            {
                var count = transformer.Transform(120, index * 10_000L, buffer);
                for (var i = 0; i < count; ++i)
                {
                    Assert.Equal(0, buffer[i] % 120, "whole-detent output");
                    total += buffer[i];
                }
            }

            Assert.True(total > 2_400, $"expected more than 2x travel, got {total} units for 1200 units of input");
        });

        Test.Add("transformer: fractional remainder is carried while detents are emitted", () =>
        {
            var transformer = new WheelTransformer(AccelerationProfiles.Balanced.Velocity);
            Span<int> buffer = stackalloc int[WheelTransformer.DefaultMaxEventsPerInput];

            transformer.Transform(120, 0, buffer);
            var count = transformer.Transform(120, 10_000, buffer);

            Assert.Equal(2, count);
            Assert.Equal(120, buffer[0]);
            Assert.Equal(120, buffer[1]);
        });

        Test.Add("transformer: carry never crosses a direction reversal", () =>
        {
            var transformer = new WheelTransformer(AccelerationProfiles.Precision.Velocity, fineOutput: false);
            Span<int> buffer = stackalloc int[WheelTransformer.DefaultMaxEventsPerInput];

            Assert.Equal(0, transformer.Transform(120, 0, buffer));
            Assert.Equal(1, transformer.Transform(120, 500_000, buffer));

            Assert.Equal(0, transformer.Transform(-120, 1_000_000, buffer));
        });

        Test.Add("transformer: output is clamped to the provided capacity", () =>
        {
            Span<int> small = stackalloc int[2];
            var transformer = new WheelTransformer(
                AccelerationProfiles.Aggressive.Velocity,
                fineOutput: true,
                maxEventsPerInput: 2);

            Assert.Equal(2, transformer.Transform(1200, 0, small));
            Assert.Equal(120, small[0]);
            Assert.Equal(120, small[1]);
        });

        Test.Add("transformer: equal input sequences are deterministic", () =>
        {
            var first = new WheelTransformer(AccelerationProfiles.Fast.Velocity);
            var second = new WheelTransformer(AccelerationProfiles.Fast.Velocity);
            Span<int> firstBuffer = stackalloc int[WheelTransformer.DefaultMaxEventsPerInput];
            Span<int> secondBuffer = stackalloc int[WheelTransformer.DefaultMaxEventsPerInput];

            var firstOutput = new List<int>();
            var secondOutput = new List<int>();
            long timestamp = 0;

            for (var index = 0; index < 25; ++index)
            {
                var delta = (index % 7) switch
                {
                    0 => 30,
                    1 => 120,
                    2 => -120,
                    3 => 240,
                    4 => -30,
                    5 => 60,
                    _ => -240,
                };

                var firstCount = first.Transform(delta, timestamp, firstBuffer);
                var secondCount = second.Transform(delta, timestamp, secondBuffer);
                Assert.Equal(firstCount, secondCount);

                for (var i = 0; i < firstCount; ++i)
                {
                    firstOutput.Add(firstBuffer[i]);
                    secondOutput.Add(secondBuffer[i]);
                }

                timestamp += 12_000;
            }

            Assert.Equal(firstOutput.Count, secondOutput.Count);
            for (var index = 0; index < firstOutput.Count; ++index)
            {
                Assert.Equal(firstOutput[index], secondOutput[index], $"output {index}");
            }
        });

        Test.Add("transformer: aggressive profile stays bounded under fast input", () =>
        {
            var transformer = new WheelTransformer(AccelerationProfiles.Aggressive.Velocity);
            Span<int> buffer = stackalloc int[WheelTransformer.DefaultMaxEventsPerInput];

            for (var index = 0; index < 40; ++index)
            {
                var count = transformer.Transform(240, index * 3_000L, buffer);
                Assert.True(count <= WheelTransformer.DefaultMaxEventsPerInput, "event count bounded");
                for (var i = 0; i < count; ++i)
                {
                    Assert.True(Math.Abs(buffer[i]) >= 1 && Math.Abs(buffer[i]) <= 120, $"unexpected delta {buffer[i]}");
                }
            }

            Assert.True(transformer.LastMultiplier > 10.0, $"expected aggressive acceleration, got {transformer.LastMultiplier}");
        });
    }
}
