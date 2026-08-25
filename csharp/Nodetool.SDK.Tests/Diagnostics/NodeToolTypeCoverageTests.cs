using System.Text.Json;
using System.Text.Json.Serialization;
using Nodetool.SDK.Diagnostics;
using Nodetool.SDK.Types;

namespace Nodetool.SDK.Tests.Diagnostics;

public class NodeToolTypeCoverageTests
{
    private static readonly HashSet<string> AllowedUnsupportedTypes = new(
        StringComparer.Ordinal)
    {
        "animationclip", "cv", "diarizationsegment", "dimensionentry",
        "embeditem", "eventsegment", "flux3keyframe", "imageframe",
        "imagereference", "imagestylereference", "model_3d_model",
        "moodboard", "objectdescription", "seed2minimessage",
        "speechtimestamp", "style", "trackpoint", "trajectorypoint",
        "transcriptionword", "validation",
        "whisperchunk"
    };

    [Fact]
    public void ReferenceInventory_HasNoUnexpectedUnsupportedTypes()
    {
        var fixture = ReadFixture();
        var registry = new NodeToolTypeRegistry();
        registry.RegisterAllTypes(typeof(Nodetool.Types.Core.Date).Assembly);

        var unsupported = fixture.Types
            .Select(item => new
            {
                Fixture = item,
                Classification = NodeToolTypeClassifier.Classify(
                    item.Type,
                    item.TypeName,
                    item.HasValues,
                    registry.GetType)
            })
            .Where(item => item.Classification.Kind ==
                NodeToolTypeSupportKind.Unsupported)
            .ToArray();
        var unexpected = unsupported
            .Where(item => !AllowedUnsupportedTypes.Contains(item.Fixture.Type))
            .Select(item =>
                $"{item.Fixture.Type}" +
                (string.IsNullOrWhiteSpace(item.Fixture.TypeName)
                    ? ""
                    : $" ({item.Fixture.TypeName})") +
                (string.IsNullOrWhiteSpace(item.Fixture.Example)
                    ? ""
                    : $" in {item.Fixture.Example}"))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(3438, fixture.NodeCount);
        Assert.Equal(240, fixture.Types.Count);
        Assert.True(
            unexpected.Length == 0,
            "Unexpected unsupported NodeTool types: " +
            string.Join(", ", unexpected));
    }

    private static CoverageFixture ReadFixture()
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "Fixtures",
            "node-type-coverage-baseline.json");
        return JsonSerializer.Deserialize<CoverageFixture>(File.ReadAllText(path))
            ?? throw new InvalidOperationException("Could not read type coverage fixture.");
    }

    private sealed class CoverageFixture
    {
        [JsonPropertyName("node_count")]
        public int NodeCount { get; set; }

        [JsonPropertyName("types")]
        public List<CoverageType> Types { get; set; } = new();
    }

    private sealed class CoverageType
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("type_name")]
        public string? TypeName { get; set; }

        [JsonPropertyName("has_values")]
        public bool HasValues { get; set; }

        [JsonPropertyName("example")]
        public string? Example { get; set; }
    }
}
