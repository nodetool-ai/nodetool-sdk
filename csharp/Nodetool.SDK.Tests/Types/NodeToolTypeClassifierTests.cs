using System.Text.Json.Nodes;
using Nodetool.SDK.Types;
using Nodetool.SDK.Types.Assets;

namespace Nodetool.SDK.Tests.Types;

public class NodeToolTypeClassifierTests
{
    [Theory]
    [InlineData("date", typeof(DateOnly))]
    [InlineData("datetime", typeof(DateTimeOffset))]
    [InlineData("dict", typeof(JsonObject))]
    [InlineData("record_type", typeof(JsonObject))]
    [InlineData("json", typeof(JsonRef))]
    [InlineData("image_size", typeof(NodeToolImageSize))]
    [InlineData("color", typeof(NodeToolColor))]
    [InlineData("dataframe", typeof(DataframeRef))]
    [InlineData("script", typeof(ScriptRef))]
    [InlineData("timeline", typeof(TimelineRef))]
    [InlineData("sketch", typeof(SketchRef))]
    public void EasyPortableTypes_HaveConcreteClrTypes(
        string token,
        Type expectedType)
    {
        var result = NodeToolTypeClassifier.Classify(token);

        Assert.Equal(expectedType, result.ClrType);
        Assert.False(result.UsesFallback);
    }

    [Fact]
    public void NamedObject_UsesGeneratedResolverBeforeGenericFallback()
    {
        var result = NodeToolTypeClassifier.Classify(
            "object",
            "CalendarEvent",
            structuredTypeResolver: candidate =>
                candidate == "CalendarEvent" ? typeof(TestRecord) : null);

        Assert.Equal(NodeToolTypeSupportKind.GeneratedDto, result.Kind);
        Assert.Equal(typeof(TestRecord), result.ClrType);
    }

    [Theory]
    [InlineData("any")]
    [InlineData("object")]
    [InlineData("union")]
    public void OpenShapes_AreIntentionalFallbacks(string token)
    {
        var result = NodeToolTypeClassifier.Classify(token);

        Assert.Equal(NodeToolTypeSupportKind.IntentionalGeneric, result.Kind);
        Assert.True(result.UsesFallback);
    }

    [Theory]
    [InlineData("language_model")]
    [InlineData("hf.text_to_image")]
    [InlineData("tjs.text_generation")]
    public void ModelCompatibility_IsDynamicSelection(string token)
    {
        Assert.Equal(
            NodeToolTypeSupportKind.DynamicSelection,
            NodeToolTypeClassifier.Classify(token).Kind);
    }

    private sealed class TestRecord;
}
