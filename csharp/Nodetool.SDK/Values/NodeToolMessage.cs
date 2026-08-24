using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nodetool.SDK.Values;

/// <summary>
/// Role of a message supplied to a NodeTool chat or agent input.
/// </summary>
[JsonConverter(typeof(NodeToolMessageRoleJsonConverter))]
public enum NodeToolMessageRole
{
    System,
    User,
    Assistant,
    Tool
}

/// <summary>
/// Writes message roles using NodeTool's lowercase wire literals.
/// </summary>
public sealed class NodeToolMessageRoleJsonConverter
    : JsonStringEnumConverter<NodeToolMessageRole>
{
    public NodeToolMessageRoleJsonConverter()
        : base(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false)
    {
    }
}

/// <summary>
/// Host-neutral chat message accepted by NodeTool message inputs.
/// </summary>
/// <remarks>
/// <see cref="Content"/> is usually text, but remains open so callers can pass
/// the structured content blocks supported by model providers.
/// </remarks>
public sealed record NodeToolMessage
{
    [JsonPropertyName("role")]
    public NodeToolMessageRole Role { get; init; } = NodeToolMessageRole.User;

    [JsonPropertyName("content")]
    public object? Content { get; init; }

    [JsonPropertyName("tool_calls")]
    public IReadOnlyList<object?>? ToolCalls { get; init; }

    [JsonPropertyName("tool_call_id")]
    public string? ToolCallId { get; init; }

    [JsonPropertyName("is_error")]
    public bool? IsError { get; init; }

    [JsonPropertyName("thread_id")]
    public string? ThreadId { get; init; }
}
