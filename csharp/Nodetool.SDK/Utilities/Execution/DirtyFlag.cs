using System.Threading;

namespace Nodetool.SDK.Utilities.Execution;

/// <summary>
/// Coalesces one or more invalidations into a single pending update.
/// </summary>
internal sealed class DirtyFlag
{
    private int _dirty = 1;

    internal void Mark() => Volatile.Write(ref _dirty, 1);

    internal bool TryConsume()
        => Interlocked.Exchange(ref _dirty, 0) != 0;
}
