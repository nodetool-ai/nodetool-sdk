using System.Threading;

namespace Nodetool.SDK.Utilities.Execution;

/// <summary>
/// Tracks active consumers and reports sustained inactivity after a grace period.
/// </summary>
internal sealed class WorkflowDescriptionLifetime
{
    private static readonly TimeSpan DefaultInactivityGrace =
        TimeSpan.FromSeconds(30);
    private readonly Action _becameInactive;
    private readonly TimeSpan _inactivityGrace;
    private int _activeInstances;
    private int _generation;

    internal WorkflowDescriptionLifetime(
        Action becameInactive,
        TimeSpan? inactivityGrace = null)
    {
        _becameInactive = becameInactive ?? throw new ArgumentNullException(
            nameof(becameInactive));
        _inactivityGrace = inactivityGrace ?? DefaultInactivityGrace;
    }

    internal int ActiveInstances => Volatile.Read(ref _activeInstances);

    internal IDisposable Acquire()
    {
        Interlocked.Increment(ref _generation);
        Interlocked.Increment(ref _activeInstances);
        return new Lease(this);
    }

    private void Release()
    {
        if (Interlocked.Decrement(ref _activeInstances) == 0)
        {
            var generation = Interlocked.Increment(ref _generation);
            _ = NotifyIfStillInactiveAsync(generation);
        }
    }

    private async Task NotifyIfStillInactiveAsync(int generation)
    {
        if (_inactivityGrace > TimeSpan.Zero)
            await Task.Delay(_inactivityGrace).ConfigureAwait(false);
        if (Volatile.Read(ref _activeInstances) == 0 &&
            Volatile.Read(ref _generation) == generation)
        {
            _becameInactive();
        }
    }

    private sealed class Lease : IDisposable
    {
        private WorkflowDescriptionLifetime? _owner;

        internal Lease(WorkflowDescriptionLifetime owner)
        {
            _owner = owner;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _owner, null)?.Release();
        }
    }
}
