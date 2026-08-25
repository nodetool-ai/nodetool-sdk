using System.Text.Json.Serialization;
using MessagePack;

namespace Nodetool.Types.Fal;

// Stable nested request records mirrored from the checked-in FAL type source.
// Keep these discriminator-free: provider APIs expect the object fields only.

[MessagePackObject]
public sealed class AudioTimeSpan
{
    [Key(0), JsonPropertyName("start")]
    public float? Start { get; set; }

    [Key(1), JsonPropertyName("end")]
    public float? End { get; set; }
}

[MessagePackObject]
public sealed class ChronoLoraWeight
{
    [Key(0), JsonPropertyName("path")]
    public string? Path { get; set; }

    [Key(1), JsonPropertyName("scale")]
    public float? Scale { get; set; }
}

[MessagePackObject]
public sealed class ControlLoraWeight
{
    [Key(0), JsonPropertyName("path")]
    public string? Path { get; set; }

    [Key(1), JsonPropertyName("scale")]
    public float? Scale { get; set; }
}

[MessagePackObject]
public sealed class ControlNetUnion
{
    [Key(0), JsonPropertyName("path")]
    public string? Path { get; set; }

    [Key(1), JsonPropertyName("conditioning_scale")]
    public float? ConditioningScale { get; set; }
}

[MessagePackObject]
public sealed class DialogueBlock
{
    [Key(0), JsonPropertyName("speaker")]
    public string? Speaker { get; set; }

    [Key(1), JsonPropertyName("text")]
    public string? Text { get; set; }
}

[MessagePackObject]
public sealed class EasyControlWeight
{
    [Key(0), JsonPropertyName("scale")]
    public float? Scale { get; set; }
}

[MessagePackObject]
public sealed class Embedding
{
    [Key(0), JsonPropertyName("path")]
    public string? Path { get; set; }

    [Key(1), JsonPropertyName("tokens")]
    public List<string>? Tokens { get; set; }
}

[MessagePackObject]
public sealed class Frame
{
    [Key(0), JsonPropertyName("index")]
    public int? Index { get; set; }

    [Key(1), JsonPropertyName("data")]
    public object? Data { get; set; }
}

[MessagePackObject]
public sealed class GuidanceInput
{
    [Key(0), JsonPropertyName("guidance_data")]
    public object? GuidanceData { get; set; }
}

[MessagePackObject]
public sealed class ImageConditioningInput
{
    [Key(0), JsonPropertyName("image_url")]
    public string? ImageUrl { get; set; }

    [Key(1), JsonPropertyName("conditioning_scale")]
    public float? ConditioningScale { get; set; }
}

[MessagePackObject]
public sealed class ImageInput
{
    [Key(0), JsonPropertyName("image_url")]
    public string? ImageUrl { get; set; }
}

[MessagePackObject]
public sealed class KeyframeTransition
{
    [Key(0), JsonPropertyName("frame")]
    public int? Frame { get; set; }

    [Key(1), JsonPropertyName("transition_type")]
    public string? TransitionType { get; set; }
}

[MessagePackObject]
public sealed class MoondreamInputParam
{
    [Key(0), JsonPropertyName("param_data")]
    public object? ParamData { get; set; }
}

[MessagePackObject]
public sealed class PronunciationDictionaryLocator
{
    [Key(0), JsonPropertyName("dictionary_id")]
    public string? DictionaryId { get; set; }
}

[MessagePackObject]
public sealed class ReferenceImageInput
{
    [Key(0), JsonPropertyName("image_url")]
    public string? ImageUrl { get; set; }
}

[MessagePackObject]
public sealed class SemanticImageInput
{
    [Key(0), JsonPropertyName("image_url")]
    public string? ImageUrl { get; set; }
}

[MessagePackObject]
public sealed class Speaker
{
    [Key(0), JsonPropertyName("speaker_id")]
    public string? SpeakerId { get; set; }

    [Key(1), JsonPropertyName("voice")]
    public string? Voice { get; set; }
}

[MessagePackObject]
public sealed class Track
{
    [Key(0), JsonPropertyName("track_id")]
    public string? TrackId { get; set; }

    [Key(1), JsonPropertyName("track_data")]
    public object? TrackData { get; set; }
}

[MessagePackObject]
public sealed class Turn
{
    [Key(0), JsonPropertyName("role")]
    public string? Role { get; set; }

    [Key(1), JsonPropertyName("content")]
    public string? Content { get; set; }
}

[MessagePackObject]
public sealed class VibeVoiceSpeaker
{
    [Key(0), JsonPropertyName("speaker_id")]
    public string? SpeakerId { get; set; }

    [Key(1), JsonPropertyName("voice_style")]
    public string? VoiceStyle { get; set; }
}

[MessagePackObject]
public sealed class VideoConditioningInput
{
    [Key(0), JsonPropertyName("video_url")]
    public string? VideoUrl { get; set; }

    [Key(1), JsonPropertyName("conditioning_scale")]
    public float? ConditioningScale { get; set; }
}
