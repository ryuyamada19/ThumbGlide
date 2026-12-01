namespace ThumbGlide.Core;

public sealed record AccelerationProfile(string Name, string Description, VelocityConfig Velocity);

/// <summary>
/// The four profiles from upstream ScrollShift. Constants are deliberately
/// frozen; the project exposes user concepts rather than internal tuning knobs.
/// </summary>
public static class AccelerationProfiles
{
    public static AccelerationProfile Precision { get; } = new(
        "precision",
        "Slow 0.70x precision with a gentle 2x ceiling",
        new VelocityConfig
        {
            SlowIntervalMs = 420.0,
            FastIntervalMs = 55.0,
            MinMultiplier = 0.70,
            MaxMultiplier = 2.0,
            Smoothing = 0.30,
            CurvePower = 1.20,
        });

    public static AccelerationProfile Balanced { get; } = new(
        "balanced",
        "Clear slow/fast separation without extreme travel",
        new VelocityConfig
        {
            SlowIntervalMs = 420.0,
            FastIntervalMs = 45.0,
            MinMultiplier = 1.0,
            MaxMultiplier = 4.0,
            Smoothing = 0.38,
            CurvePower = 1.0,
        });

    public static AccelerationProfile Fast { get; } = new(
        "fast",
        "Precise low end with strong 12x rapid traversal",
        new VelocityConfig
        {
            SlowIntervalMs = 500.0,
            FastIntervalMs = 32.0,
            MinMultiplier = 0.45,
            MaxMultiplier = 12.0,
            Smoothing = 0.47,
            CurvePower = 1.85,
        });

    public static AccelerationProfile Aggressive { get; } = new(
        "aggressive",
        "Very wide 0.40x to 16x acceleration range",
        new VelocityConfig
        {
            SlowIntervalMs = 520.0,
            FastIntervalMs = 28.0,
            MinMultiplier = 0.40,
            MaxMultiplier = 16.0,
            Smoothing = 0.55,
            CurvePower = 1.65,
        });

    public static IReadOnlyList<AccelerationProfile> All { get; } =
        new[] { Precision, Balanced, Fast, Aggressive };

    public static string Names => string.Join(", ", All.Select(profile => profile.Name));

    public static AccelerationProfile? Find(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        return All.FirstOrDefault(profile => string.Equals(profile.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}
