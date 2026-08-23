using System.Collections.Immutable;
using System.Reactive.Subjects;
using Nodetool.SDK.VL.Utilities;
using VL.Core;

namespace Nodetool.SDK.VL.Factories;

/// <summary>
/// A node factory whose descriptions can be replaced after registration.
/// </summary>
/// <remarks>
/// VL's callback-based <c>RegisterNodeFactory</c> helper evaluates its
/// <see cref="NodeBuilding.FactoryImpl"/> once. That is a good fit for static
/// nodes, but not for NodeTool metadata that arrives asynchronously. This
/// factory keeps a stable identity while publishing a new immutable snapshot
/// and then notifying VL that the node browser/compiler must read it again.
/// </remarks>
internal sealed class DynamicNodeDescriptionFactory : IVLNodeDescriptionFactory
{
    private readonly object _lock = new();
    private readonly Func<IVLNodeDescriptionFactory, ImmutableArray<IVLNodeDescription>> _buildSnapshot;
    private readonly ISubject<object> _invalidated =
        Subject.Synchronize(new Subject<object>());
    private ImmutableArray<IVLNodeDescription> _nodeDescriptions =
        ImmutableArray<IVLNodeDescription>.Empty;
    private bool _initialized;

    public DynamicNodeDescriptionFactory(
        string identifier,
        Func<IVLNodeDescriptionFactory, ImmutableArray<IVLNodeDescription>> buildSnapshot,
        string? filePath = null)
    {
        Identifier = identifier ?? throw new ArgumentNullException(nameof(identifier));
        _buildSnapshot = buildSnapshot ?? throw new ArgumentNullException(nameof(buildSnapshot));
        FilePath = filePath ?? typeof(DynamicNodeDescriptionFactory).Assembly.Location;
    }

    public string Identifier { get; }

    public string? FilePath { get; }

    public ImmutableArray<IVLNodeDescription> NodeDescriptions
    {
        get
        {
            EnsureInitialized();
            lock (_lock)
                return _nodeDescriptions;
        }
    }

    public IObservable<object> Invalidated => _invalidated;

    public IVLNodeDescriptionFactory? ForPath(string path) => null;

    public void Export(ExportContext exportContext)
    {
    }

    /// <summary>
    /// Builds the initial snapshot without emitting an invalidation event.
    /// </summary>
    public void EnsureInitialized()
    {
        lock (_lock)
        {
            if (_initialized)
                return;

            _nodeDescriptions = BuildSnapshot();
            _initialized = true;
        }
    }

    /// <summary>
    /// Replaces the current descriptions and asks VL to re-read the factory.
    /// </summary>
    public void Refresh()
    {
        lock (_lock)
        {
            _nodeDescriptions = BuildSnapshot();
            _initialized = true;
        }

        _invalidated.OnNext(new object());
    }

    private ImmutableArray<IVLNodeDescription> BuildSnapshot()
    {
        try
        {
            var next = _buildSnapshot(this);
            if (next.IsDefault)
                next = ImmutableArray<IVLNodeDescription>.Empty;
            return next;
        }
        catch (Exception ex)
        {
            VlLog.Error(
                $"{Identifier}: dynamic factory refresh failed: " +
                $"{ex.GetType().Name}: {VlLog.SafeError(ex)}");
            return _nodeDescriptions;
        }
    }
}
