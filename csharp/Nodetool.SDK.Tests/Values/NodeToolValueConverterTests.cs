using System.Text.Json;
using System.Text.Json.Nodes;
using Nodetool.SDK.Types;
using Nodetool.SDK.Values;
using Nodetool.SDK.Types.Assets;

namespace Nodetool.SDK.Tests.Values;

public class NodeToolValueConverterTests
{
    [Fact]
    public void JsonMap_ConvertsToHostNeutralClrTree()
    {
        using var document = JsonDocument.Parse(
            """{"name":"test","values":[1,true]}""");

        var converted = NodeToolValueConverter.Convert(
            document.RootElement,
            typeof(object));

        var map = Assert.IsType<Dictionary<string, object?>>(converted);
        Assert.Equal("test", map["name"]);
        Assert.Equal(
            new object?[] { 1, true },
            Assert.IsType<object?[]>(map["values"]));
    }

    [Fact]
    public void NodeToolList_ConvertsRecursivelyToTypedArray()
    {
        var value = NodeToolValue.From(new object[] { "1", 2L, 3.0 });

        var converted = NodeToolValueConverter.Convert(value, typeof(int[]));

        Assert.Equal(new[] { 1, 2, 3 }, Assert.IsType<int[]>(converted));
    }

    [Fact]
    public void ReadOnlyListTarget_ReturnsAssignableTypedCollection()
    {
        var converted = NodeToolValueConverter.Convert(
            new object[] { 1L, 2L },
            typeof(IReadOnlyList<int>));

        Assert.Equal(
            new[] { 1, 2 },
            Assert.IsAssignableFrom<IReadOnlyList<int>>(converted));
    }

    [Fact]
    public void FractionalInteger_ReturnsStableError()
    {
        var success = NodeToolValueConverter.TryConvert(
            1.5,
            typeof(int),
            out _,
            out var error);

        Assert.False(success);
        Assert.Equal("fractional_integer", error?.Code);
    }

    [Fact]
    public void IntegerOverflow_ReturnsStableError()
    {
        var success = NodeToolValueConverter.TryConvert(
            (long)int.MaxValue + 1,
            typeof(int),
            out _,
            out var error);

        Assert.False(success);
        Assert.Equal("numeric_overflow", error?.Code);
    }

    [Fact]
    public void CollectionItemError_ContainsIndexAndUnderlyingCode()
    {
        var success = NodeToolValueConverter.TryConvert(
            new object[] { 1, 2.5 },
            typeof(int[]),
            out _,
            out var error);

        Assert.False(success);
        Assert.Equal("collection_item_fractional_integer", error?.Code);
        Assert.Contains("item 1", error?.Message);
    }

    [Fact]
    public void StructuredMap_ConvertsToClrRecord()
    {
        var converted = NodeToolValueConverter.Convert(
            new Dictionary<string, object?>
            {
                ["name"] = "alpha",
                ["count"] = 3L
            },
            typeof(TestRecord));

        var record = Assert.IsType<TestRecord>(converted);
        Assert.Equal("alpha", record.Name);
        Assert.Equal(3, record.Count);
    }

    [Fact]
    public void NormalizeForTransport_RecursesThroughCollectionsAndAssets()
    {
        var value = new object[]
        {
            new AudioRef { Uri = "asset://audio-1", AssetId = "audio-1" },
            new Dictionary<string, object?>
            {
                ["nested"] = new[] { 1, 2 }
            }
        };

        var normalized = Assert.IsType<object?[]>(
            NodeToolValueConverter.NormalizeForTransport(value));

        var asset = Assert.IsType<Dictionary<string, object?>>(normalized[0]);
        Assert.Equal("audio-1", asset["asset_id"]);
        var map = Assert.IsType<Dictionary<string, object?>>(normalized[1]);
        Assert.Equal(
            new object?[] { 1, 2 },
            Assert.IsType<object?[]>(map["nested"]));
    }

    [Fact]
    public void NormalizeForTransport_ConvertsTypedMessageToWireMap()
    {
        var normalized = Assert.IsType<Dictionary<string, object?>>(
            NodeToolValueConverter.NormalizeForTransport(
                new NodeToolMessage
                {
                    Role = NodeToolMessageRole.Assistant,
                    Content = "Hello",
                    ToolCallId = null,
                    IsError = null
                }));

        Assert.Equal("assistant", normalized["role"]);
        Assert.Equal("Hello", normalized["content"]);
        Assert.DoesNotContain("tool_call_id", normalized);
        Assert.DoesNotContain("is_error", normalized);
    }

    [Fact]
    public void Date_RoundTripsThroughPortableWireMap()
    {
        var expected = new DateOnly(2026, 8, 25);

        var wire = Assert.IsType<Dictionary<string, object?>>(
            NodeToolValueConverter.NormalizeForTransport(expected));
        var converted = NodeToolValueConverter.Convert(wire, typeof(DateOnly));

        Assert.Equal("date", wire["type"]);
        Assert.Equal(expected, Assert.IsType<DateOnly>(converted));
    }

    [Fact]
    public void Datetime_RoundTripsOffsetAndMicroseconds()
    {
        var expected = new DateTimeOffset(
                2026,
                8,
                25,
                12,
                34,
                56,
                TimeSpan.FromHours(2))
            .AddTicks(1234560);

        var wire = Assert.IsType<Dictionary<string, object?>>(
            NodeToolValueConverter.NormalizeForTransport(expected));
        var converted = NodeToolValueConverter.Convert(
            wire,
            typeof(DateTimeOffset));

        Assert.Equal(7200d, wire["utc_offset"]);
        Assert.Equal(123456, wire["microsecond"]);
        Assert.Equal(expected, Assert.IsType<DateTimeOffset>(converted));
    }

    [Fact]
    public void Datetime_NegativeOffsetKeepsItsSignInTimezoneLabel()
    {
        var expected = new DateTimeOffset(
            2026,
            8,
            25,
            12,
            0,
            0,
            TimeSpan.FromMinutes(-330));

        var wire = Assert.IsType<Dictionary<string, object?>>(
            NodeToolValueConverter.NormalizeForTransport(expected));

        Assert.Equal("-05:30", wire["tzinfo"]);
        Assert.Equal(-19800d, wire["utc_offset"]);
    }

    [Fact]
    public void JsonObject_RoundTripsWithoutObjectFallback()
    {
        var expected = JsonNode.Parse("""{"name":"test","count":2}""")!
            .AsObject();

        var wire = Assert.IsType<Dictionary<string, object?>>(
            NodeToolValueConverter.NormalizeForTransport(expected));
        var converted = Assert.IsType<JsonObject>(
            NodeToolValueConverter.Convert(wire, typeof(JsonObject)));

        Assert.Equal("test", converted["name"]?.GetValue<string>());
        Assert.Equal(2, converted["count"]?.GetValue<int>());
    }

    [Fact]
    public void PortableCoreValue_RoundTripsThroughWireMap()
    {
        var expected = new NodeToolImageSize { Width = 1920, Height = 1080 };

        var wire = Assert.IsType<Dictionary<string, object?>>(
            NodeToolValueConverter.NormalizeForTransport(expected));
        var converted = Assert.IsType<NodeToolImageSize>(
            NodeToolValueConverter.Convert(wire, typeof(NodeToolImageSize)));

        Assert.Equal("image_size", wire["type"]);
        Assert.Equal(expected.Width, converted.Width);
        Assert.Equal(expected.Height, converted.Height);
    }

    [Fact]
    public void EditorDocumentReference_RoundTripsInlineData()
    {
        var expected = new ScriptRef
        {
            Id = "script-1",
            Data = new Dictionary<string, object?> { ["title"] = "Intro" }
        };

        var wire = Assert.IsType<Dictionary<string, object?>>(
            NodeToolValueConverter.NormalizeForTransport(expected));
        var converted = Assert.IsType<ScriptRef>(
            NodeToolValueConverter.Convert(wire, typeof(ScriptRef)));

        Assert.Equal("script", wire["type"]);
        Assert.Equal("script-1", converted.Id);
        Assert.NotNull(converted.Data);
    }

    [Fact]
    public void ProviderCatalogRecord_NormalizesToProviderFieldMap()
    {
        var normalized = Assert.IsType<Dictionary<string, object?>>(
            NodeToolValueConverter.NormalizeForTransport(
                new Nodetool.Types.Fal.LoRAInput
                {
                    Path = "model/lora.safetensors",
                    Scale = 0.75f
                }));

        Assert.Equal("model/lora.safetensors", normalized["path"]);
        Assert.Equal(0.75m, normalized["scale"]);
        Assert.DoesNotContain("type", normalized);
        Assert.DoesNotContain("Path", normalized);
    }

    private sealed class TestRecord
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
    }
}
