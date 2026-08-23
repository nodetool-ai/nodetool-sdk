using System.Collections.Immutable;
using System.Reactive.Linq;
using Nodetool.SDK.VL.Factories;
using VL.Core;
using Xunit;

namespace Nodetool.SDK.VL.UnitTests;

public sealed class DynamicNodeDescriptionFactoryTests
{
    [Fact]
    public void Refresh_ReplacesSnapshotAndInvalidatesStableFactory()
    {
        var revision = 1;
        var invalidationCount = 0;
        var factory = new DynamicNodeDescriptionFactory(
            "Test.Dynamic",
            owner => ImmutableArray.Create(
                owner.NewNodeDescription(
                    $"Revision{revision}",
                    "Test",
                    fragmented: false,
                    context => context.Node(
                        inputs: [],
                        outputs: [],
                        newNode: instance => instance.Node([], [])))));
        using var subscription = factory.Invalidated.Subscribe(
            _ => invalidationCount++);

        var first = Assert.Single(factory.NodeDescriptions);
        Assert.Equal("Revision1", first.Name);
        Assert.Same(factory, first.Factory);
        Assert.Equal(0, invalidationCount);

        revision = 2;
        factory.Refresh();

        var second = Assert.Single(factory.NodeDescriptions);
        Assert.Equal("Revision2", second.Name);
        Assert.Same(factory, second.Factory);
        Assert.NotSame(first, second);
        Assert.Equal(1, invalidationCount);
    }
}
