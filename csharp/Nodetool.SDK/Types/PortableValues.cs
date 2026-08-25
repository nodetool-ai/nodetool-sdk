using System.Text.Json.Serialization;

namespace Nodetool.SDK.Types;

/// <summary>
/// Pixel dimensions used by NodeTool's core image-size inputs and outputs.
/// </summary>
public sealed class NodeToolImageSize : BaseType
{
    public override string Type => "image_size";

    [JsonPropertyName("width")]
    public int? Width { get; set; }

    [JsonPropertyName("height")]
    public int? Height { get; set; }

    static NodeToolImageSize()
    {
        RegisterType(typeof(NodeToolImageSize), "image_size");
    }
}

/// <summary>
/// CSS-compatible color value used by NodeTool's core color pins.
/// </summary>
public sealed class NodeToolColor : BaseType
{
    public override string Type => "color";

    [JsonPropertyName("value")]
    public string? Value { get; set; }

    static NodeToolColor()
    {
        RegisterType(typeof(NodeToolColor), "color");
    }
}

/// <summary>
/// Shared shape for editor-owned documents that may be referenced by id or
/// transported inline.
/// </summary>
public abstract class NodeToolDocumentStateRef : BaseType
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("data")]
    public object? Data { get; set; }
}

public sealed class ScriptRef : NodeToolDocumentStateRef
{
    public override string Type => "script";

    static ScriptRef()
    {
        RegisterType(typeof(ScriptRef), "script");
    }
}

public sealed class TimelineRef : NodeToolDocumentStateRef
{
    public override string Type => "timeline";

    static TimelineRef()
    {
        RegisterType(typeof(TimelineRef), "timeline");
    }
}

public sealed class SketchRef : NodeToolDocumentStateRef
{
    public override string Type => "sketch";

    static SketchRef()
    {
        RegisterType(typeof(SketchRef), "sketch");
    }
}
