namespace Nodetool.SDK.Utilities.Execution;

/// <summary>
/// Tracks per-output failures and applies bounded exponential retry delays.
/// A changed output signature can be attempted immediately.
/// </summary>
internal sealed class MediaOutputRetryGate
{
    private readonly Dictionary<string, Failure> _failures =
        new(StringComparer.Ordinal);

    internal bool CanAttempt(
        string outputName,
        string signature,
        DateTimeOffset now)
    {
        if (!_failures.TryGetValue(outputName, out var failure))
            return true;
        if (!string.Equals(failure.Signature, signature, StringComparison.Ordinal))
        {
            _failures.Remove(outputName);
            return true;
        }
        return now >= failure.RetryAfter;
    }

    internal TimeSpan RecordFailure(
        string outputName,
        string signature,
        DateTimeOffset now)
    {
        var failureCount =
            _failures.TryGetValue(outputName, out var previous) &&
            string.Equals(previous.Signature, signature, StringComparison.Ordinal)
                ? previous.FailureCount + 1
                : 1;
        var delay = RetryDelay(failureCount);
        _failures[outputName] = new Failure(
            signature,
            failureCount,
            now + delay);
        return delay;
    }

    internal void RecordSuccess(string outputName)
        => _failures.Remove(outputName);

    internal static TimeSpan RetryDelay(int failureCount)
    {
        var exponent = Math.Clamp(failureCount - 1, 0, 5);
        return TimeSpan.FromSeconds(1 << exponent);
    }

    private sealed record Failure(
        string Signature,
        int FailureCount,
        DateTimeOffset RetryAfter);
}
