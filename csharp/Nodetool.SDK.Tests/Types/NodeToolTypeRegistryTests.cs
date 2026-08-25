using Nodetool.SDK.Types;

namespace Nodetool.SDK.Tests.Types;

public class NodeToolTypeRegistryTests
{
    [Fact]
    public void RegistrationDiscoversMessagePackTypesWithoutConstructingAttributes()
    {
        var registry = new NodeToolTypeRegistry();

        registry.RegisterAllTypes(typeof(Nodetool.Types.Core.Date).Assembly);

        Assert.Equal(typeof(Nodetool.Types.Core.Date), registry.GetType("date"));
    }

    [Fact]
    public void ProviderRecordWithoutDiscriminator_ResolvesByClrAlias()
    {
        var registry = new NodeToolTypeRegistry();

        registry.RegisterAllTypes(typeof(Nodetool.Types.Fal.LoRAInput).Assembly);

        Assert.Equal(
            typeof(Nodetool.Types.Fal.LoRAInput),
            registry.GetType("lorainput"));
        Assert.Null(registry.GetTypeName(typeof(Nodetool.Types.Fal.LoRAInput)));
    }
}
