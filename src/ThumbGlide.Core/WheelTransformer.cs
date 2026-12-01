namespace ThumbGlide.Core;

/// <summary>
/// Converts one axis of wheel input into one or more output deltas, using the
/// cadence estimator and the project's Windows delivery rules.
/// </summary>
/// <remarks>
/// Whole detents are emitted as separate 120-unit events because Windows
/// applications are most consistent when a detent looks like a detent. At the
/// low end of a profile, sub-detent deltas can be emitted immediately
/// (<c>fineOutput</c>) or accumulated until a whole detent exists. Fractional
/// remainders are never carried across a direction reversal.
/// </remarks>
public sealed class WheelTransformer
{
    public const int Detent = 120;
    public const int DefaultMaxEventsPerInput = 64;

    private readonly VelocityEstimator _estimator;
    private readonly bool _fineOutput;
    private readonly int _maxEventsPerInput;
    private int _carryDirection;
    private double _carry;

    public WheelTransformer(
        VelocityConfig config,
        bool fineOutput = true,
        int maxEventsPerInput = DefaultMaxEventsPerInput)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (maxEventsPerInput is < 1 or > 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEventsPerInput), maxEventsPerInput, "must be between 1 and 1024");
        }

        _estimator = new VelocityEstimator(config);
        _fineOutput = fineOutput;
        _maxEventsPerInput = maxEventsPerInput;
    }

    public bool FineOutput => _fineOutput;

    public VelocitySample LastSample { get; private set; }

    public double LastMultiplier => LastSample.Multiplier;

    /// <summary>
    /// Transforms a single wheel-event delta. Returns the number of deltas
    /// written to <paramref name="destination"/>; zero means the input was
    /// intentionally accumulated and the caller should swallow it.
    /// </summary>
    public int Transform(int delta, long timestampUs, Span<int> destination)
    {
        if (destination.IsEmpty)
        {
            throw new ArgumentException("destination must have room for at least one delta", nameof(destination));
        }

        if (delta == 0)
        {
            return 0;
        }

        var direction = delta > 0 ? 1 : -1;
        var units = Math.Abs((long)delta);
        var sample = _estimator.Observe(timestampUs, direction, (int)Math.Min(units, int.MaxValue));
        LastSample = sample;

        if (direction != _carryDirection)
        {
            _carry = 0.0;
            _carryDirection = direction;
        }

        // A tiny epsilon keeps values such as 120 * 0.70 from flooring to 83
        // because of binary floating-point representation.
        const double epsilon = 1e-9;
        var magnitude = (units * sample.Multiplier) + _carry;
        var detents = (int)Math.Floor((magnitude + epsilon) / Detent);
        var leftover = Math.Max(0.0, magnitude - ((double)detents * Detent));
        var trailing = 0;

        if (detents == 0 && _fineOutput)
        {
            // Preserve native sub-detent scrolling at the slow end of a profile.
            trailing = Math.Min((int)Math.Floor(leftover + epsilon), Detent - 1);
            leftover = Math.Max(0.0, leftover - trailing);
        }

        var capacity = Math.Min(destination.Length, _maxEventsPerInput);
        if (detents + (trailing > 0 ? 1 : 0) > capacity)
        {
            // Pathological input (or a deliberately small buffer): clamp rather
            // than run past the buffer. Dropping the excess is the safe failure.
            detents = Math.Min(detents, capacity);
            trailing = 0;
            leftover = 0.0;
        }

        _carry = leftover;

        var written = 0;
        for (; written < detents; ++written)
        {
            destination[written] = direction * Detent;
        }

        if (trailing > 0)
        {
            destination[written++] = direction * trailing;
        }

        return written;
    }

    public void Reset()
    {
        _estimator.Reset();
        _carry = 0.0;
        _carryDirection = 0;
        LastSample = default;
    }
}
