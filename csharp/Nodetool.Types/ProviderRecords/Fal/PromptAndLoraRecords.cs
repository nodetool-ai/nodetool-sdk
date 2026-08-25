using System.Text.Json.Serialization;
using MessagePack;

namespace Nodetool.Types.Fal;

/// <summary>
/// Stable nested FAL records mirrored from packages/fal-nodes/src/fal-types.ts.
/// They intentionally have no NodeTool type discriminator because they are
/// nested provider request values, not BaseType values.
/// </summary>
[MessagePackObject]
public sealed class LoRAInput
{
    [Key(0), JsonPropertyName("path")]
    public string? Path { get; set; }

    [Key(1), JsonPropertyName("scale")]
    public float? Scale { get; set; }
}

[MessagePackObject]
public sealed class RGBColor
{
    [Key(0), JsonPropertyName("r")]
    public float? R { get; set; }

    [Key(1), JsonPropertyName("g")]
    public float? G { get; set; }

    [Key(2), JsonPropertyName("b")]
    public float? B { get; set; }
}

[MessagePackObject]
public sealed class BoxPrompt
{
    [Key(0), JsonPropertyName("x")]
    public float? X { get; set; }

    [Key(1), JsonPropertyName("y")]
    public float? Y { get; set; }

    [Key(2), JsonPropertyName("width")]
    public float? Width { get; set; }

    [Key(3), JsonPropertyName("height")]
    public float? Height { get; set; }
}

[MessagePackObject]
public sealed class BoxPromptBase
{
    [Key(0), JsonPropertyName("x")]
    public float? X { get; set; }

    [Key(1), JsonPropertyName("y")]
    public float? Y { get; set; }

    [Key(2), JsonPropertyName("width")]
    public float? Width { get; set; }

    [Key(3), JsonPropertyName("height")]
    public float? Height { get; set; }
}

[MessagePackObject]
public sealed class BBoxPromptBase
{
    [Key(0), JsonPropertyName("x")]
    public float? X { get; set; }

    [Key(1), JsonPropertyName("y")]
    public float? Y { get; set; }

    [Key(2), JsonPropertyName("width")]
    public float? Width { get; set; }

    [Key(3), JsonPropertyName("height")]
    public float? Height { get; set; }
}

[MessagePackObject]
public sealed class PointPrompt
{
    [Key(0), JsonPropertyName("x")]
    public float? X { get; set; }

    [Key(1), JsonPropertyName("y")]
    public float? Y { get; set; }

    [Key(2), JsonPropertyName("label")]
    public int? Label { get; set; }
}

[MessagePackObject]
public sealed class PointPromptBase
{
    [Key(0), JsonPropertyName("x")]
    public float? X { get; set; }

    [Key(1), JsonPropertyName("y")]
    public float? Y { get; set; }
}
