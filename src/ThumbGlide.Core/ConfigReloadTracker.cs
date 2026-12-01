namespace ThumbGlide.Core;

/// <summary>
/// Deterministic bookkeeping for the config file watcher: retry budgeting,
/// self-write suppression and "already applied" detection. The caller supplies
/// the clock so the state machine can be tested without timers or files.
/// </summary>
public sealed class ConfigReloadTracker
{
    /// <summary>Retries allowed after the first failed read or parse.</summary>
    public const int MaxRetries = 3;

    private string _lastApplied = string.Empty;
    private long _suppressedUntil;
    private int _failures;

    /// <summary>Failed attempts since the last success.</summary>
    public int Failures => _failures;

    /// <summary>Records the text that is now running and clears the retry budget.</summary>
    public void MarkApplied(string? text)
    {
        _lastApplied = text ?? string.Empty;
        _failures = 0;
    }

    /// <summary>True when the file still holds exactly the text already running.</summary>
    public bool IsUnchanged(string? text) =>
        string.Equals(text ?? string.Empty, _lastApplied, StringComparison.Ordinal);

    /// <summary>
    /// Hides watcher events caused by the app's own write. The window is
    /// measured from <paramref name="nowMilliseconds"/>.
    /// </summary>
    public void Suppress(long nowMilliseconds, int durationMilliseconds) =>
        _suppressedUntil = nowMilliseconds + Math.Max(0, durationMilliseconds);

    /// <summary>True while a self-write suppression window is still open.</summary>
    public bool IsSuppressed(long nowMilliseconds) => nowMilliseconds < _suppressedUntil;

    /// <summary>
    /// Records a failed read or parse. Returns true while another attempt is
    /// allowed; false once the budget is exhausted.
    /// </summary>
    public bool RegisterFailure() => ++_failures <= MaxRetries;

    /// <summary>Clears the retry budget without changing the applied text.</summary>
    public void ResetFailures() => _failures = 0;
}
