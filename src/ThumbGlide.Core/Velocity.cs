namespace ThumbGlide.Core;

/// <summary>
/// Tuning constants for the wheel-cadence velocity estimator. Intervals are
/// calibrated in milliseconds per conventional 120-unit detent, matching the
/// original ThumbGlide model.
/// </summary>
public sealed record VelocityConfig
{
    public double SlowIntervalMs { get; init; } = 420.0;

    public double FastIntervalMs { get; init; } = 45.0;

    public double MinMultiplier { get; init; } = 1.0;

    public double MaxMultiplier { get; init; } = 4.0;

    public double Smoothing { get; init; } = 0.38;

    public double CurvePower { get; init; } = 1.0;

    public void Validate()
    {
        if (!double.IsFinite(FastIntervalMs) || FastIntervalMs <= 0.0)
        {
            throw new ArgumentException("fast interval must be a finite value greater than zero", nameof(FastIntervalMs));
        }

        if (!double.IsFinite(SlowIntervalMs) || SlowIntervalMs <= FastIntervalMs)
        {
            throw new ArgumentException("slow interval must be finite and greater than the fast interval", nameof(SlowIntervalMs));
        }

        if (!double.IsFinite(MinMultiplier) || MinMultiplier <= 0.0)
        {
            throw new ArgumentException("minimum multiplier must be finite and greater than zero", nameof(MinMultiplier));
        }

        if (!double.IsFinite(MaxMultiplier) || MaxMultiplier < MinMultiplier)
        {
            throw new ArgumentException("maximum multiplier must be finite and at least the minimum", nameof(MaxMultiplier));
        }

        if (!double.IsFinite(Smoothing) || Smoothing <= 0.0 || Smoothing > 1.0)
        {
            throw new ArgumentException("smoothing must be in (0, 1]", nameof(Smoothing));
        }

        if (!double.IsFinite(CurvePower) || CurvePower <= 0.0)
        {
            throw new ArgumentException("curve power must be finite and greater than zero", nameof(CurvePower));
        }
    }
}

/// <summary>One observation from the estimator. Values are useful for diagnostics and tests.</summary>
public readonly record struct VelocitySample(
    double IntervalMs,
    double Instantaneous,
    double Filtered,
    double Multiplier);

/// <summary>
/// Estimates scrolling intent from the cadence of physical wheel packets.
/// Slow, deliberate input stays at the profile minimum; sustained rapid input
/// raises a bounded multiplier. Reversals reset acceleration immediately.
/// </summary>
public sealed class VelocityEstimator
{
    private readonly VelocityConfig _config;
    private bool _hasPrevious;
    private long _previousTimestampUs;
    private int _previousDirection;
    private double _filtered;

    public VelocityEstimator(VelocityConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();
        _config = config;
    }

    public VelocityConfig Config => _config;

    /// <summary>
    /// Records a wheel packet and returns the multiplier that should apply to it.
    /// </summary>
    /// <param name="timestampUs">Monotonic timestamp in microseconds.</param>
    /// <param name="direction">-1 for backwards/left, 1 for forwards/right.</param>
    /// <param name="normalizedV120">
    /// Packet size in 120-unit detent equivalents; high-resolution devices pass
    /// their native unit count so cadence is normalised across hardware.
    /// </param>
    public VelocitySample Observe(long timestampUs, int direction, int normalizedV120)
    {
        if (direction is not (1 or -1))
        {
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "direction must be -1 or 1");
        }

        if (normalizedV120 <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(normalizedV120), normalizedV120, "packet size must be positive");
        }

        if (timestampUs < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timestampUs), timestampUs, "timestamp must not be negative");
        }

        double intervalMs = 0.0;
        double instantaneous = 0.0;
        double multiplier;

        if (!_hasPrevious || direction != _previousDirection || timestampUs <= _previousTimestampUs)
        {
            // First packet, reversal, or a non-monotonic clock (resume from sleep,
            // device reconnect). Start from the profile floor rather than carrying
            // stale momentum across the discontinuity.
            _filtered = 0.0;
            multiplier = _config.MinMultiplier;
        }
        else
        {
            var actualIntervalMs = (timestampUs - _previousTimestampUs) / 1000.0;

            // Profiles are calibrated per conventional detent. A 30-unit sample every
            // 10 ms is treated like a 120-unit sample every 40 ms.
            intervalMs = actualIntervalMs * WheelTransformer.Detent / normalizedV120;
            var span = _config.SlowIntervalMs - _config.FastIntervalMs;
            instantaneous = Math.Clamp((_config.SlowIntervalMs - intervalMs) / span, 0.0, 1.0);
            _filtered += _config.Smoothing * (instantaneous - _filtered);
            var shaped = Math.Pow(_filtered, _config.CurvePower);
            multiplier = _config.MinMultiplier + (shaped * (_config.MaxMultiplier - _config.MinMultiplier));
        }

        _previousTimestampUs = timestampUs;
        _previousDirection = direction;
        _hasPrevious = true;

        return new VelocitySample(intervalMs, instantaneous, _filtered, multiplier);
    }

    public void Reset()
    {
        _hasPrevious = false;
        _previousTimestampUs = 0;
        _previousDirection = 0;
        _filtered = 0.0;
    }
}
