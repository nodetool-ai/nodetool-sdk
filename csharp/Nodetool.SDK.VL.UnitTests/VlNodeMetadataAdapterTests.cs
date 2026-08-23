using Nodetool.SDK.Api.Models;
using Nodetool.SDK.VL.Utilities;
using Xunit;

namespace Nodetool.SDK.VL.UnitTests;

public sealed class VlNodeMetadataAdapterTests
{
    [Fact]
    public void AddSyntheticInputs_AddsConcatSpreadInputOnce()
    {
        var metadata = new NodeMetadataResponse
        {
            NodeType = VlNodeMetadataAdapter.ConcatNodeType,
            SupportsDynamicInputs = true
        };

        VlNodeMetadataAdapter.AddSyntheticInputs(metadata);
        VlNodeMetadataAdapter.AddSyntheticInputs(metadata);

        var input = Assert.Single(metadata.Properties);
        Assert.Equal(VlNodeMetadataAdapter.ConcatInputsPin, input.Name);
        Assert.Equal("list", input.Type.Type);
        Assert.Equal("str", Assert.Single(input.Type.TypeArgs!).Type);
    }

    [Fact]
    public void AddSyntheticInputs_DoesNotGuessForOtherDynamicNodes()
    {
        var metadata = new NodeMetadataResponse
        {
            NodeType = "nodetool.code.Code",
            SupportsDynamicInputs = true
        };

        VlNodeMetadataAdapter.AddSyntheticInputs(metadata);

        Assert.Empty(metadata.Properties);
    }
}
