using System.Text.Json.Nodes;
using Nodetool.SDK.VL.Factories;
using Xunit;

namespace Nodetool.SDK.VL.UnitTests;

public class JsonNodeFactoryTests
{
    [Fact]
    public void Parse_AcceptsObjectsAndReportsOtherShapes()
    {
        var valid = JsonNodeFactory.Parse("""{"answer":42}""");
        var invalid = JsonNodeFactory.Parse("[1,2]");

        Assert.True(valid.IsValid);
        Assert.Equal(42, valid.Value["answer"]?.GetValue<int>());
        Assert.False(invalid.IsValid);
        Assert.NotEmpty(invalid.Error);
    }

    [Fact]
    public void GetAndSet_DoNotMutateSourceObject()
    {
        var source = JsonNode.Parse("""{"name":"before"}""")!.AsObject();
        var changed = JsonNodeFactory.Set(
            source,
            "name",
            JsonValue.Create("after"));
        var found = JsonNodeFactory.Get(changed, "name");

        Assert.Equal("before", source["name"]?.GetValue<string>());
        Assert.Equal("after", found.Value.GetValue<string>());
        Assert.True(found.Found);
    }

    [Fact]
    public void Serialize_UsesRequestedFormatting()
    {
        var value = JsonNode.Parse("""{"answer":42}""");

        Assert.Equal("{\"answer\":42}", JsonNodeFactory.Serialize(value, false));
        Assert.Contains(Environment.NewLine, JsonNodeFactory.Serialize(value, true));
    }
}
