using Nodetool.SDK.Values;
using VL.Core;
using VL.Core.CompilerServices;

namespace Nodetool.SDK.VL.Factories;

/// <summary>
/// Host-facing constructors for structured message pins.
/// </summary>
internal static class MessageNodeFactory
{
    public static IVLNodeDescription? CreateMessageNode(
        IVLNodeDescriptionFactory? factory)
    {
        return factory?.NewNodeDescription(
            name: "Message",
            category: "Nodetool.Agents",
            fragmented: false,
            bc =>
            {
                var rolePin = bc.Pin(
                    "Role",
                    typeof(NodeToolMessageRole),
                    NodeToolMessageRole.User,
                    "Message role",
                    "Choose System, User, Assistant, or Tool.");
                var contentPin = bc.Pin(
                    "Content",
                    typeof(string),
                    "",
                    "Message text",
                    "Text content for this conversation turn.");
                var toolCallIdPin = bc.Pin(
                    "ToolCallId",
                    typeof(string),
                    "",
                    "Tool call ID",
                    "Required when Role is Tool; leave empty for ordinary messages.");
                var isErrorPin = bc.Pin(
                    "IsError",
                    typeof(bool),
                    false,
                    "Tool error",
                    "Marks a Tool message as an error result.");
                var messagePin = bc.Pin(
                    "Message",
                    typeof(NodeToolMessage),
                    new NodeToolMessage(),
                    "NodeTool message",
                    "Connect this value, or a Spread of these values, to a message/history pin.");

                return bc.Node(
                    inputs: [rolePin, contentPin, toolCallIdPin, isErrorPin],
                    outputs: [messagePin],
                    newNode: ibc =>
                    {
                        var role = NodeToolMessageRole.User;
                        var content = "";
                        var toolCallId = "";
                        var isError = false;
                        return ibc.Node(
                            inputs:
                            [
                                ibc.Input<NodeToolMessageRole>(value => role = value),
                                ibc.Input<string>(value => content = value ?? ""),
                                ibc.Input<string>(value => toolCallId = value ?? ""),
                                ibc.Input<bool>(value => isError = value)
                            ],
                            outputs:
                            [
                                ibc.Output<NodeToolMessage>(() => CreateMessage(
                                    role,
                                    content,
                                    toolCallId,
                                    isError))
                            ]);
                    },
                    summary: "Create a chat-history message",
                    remarks: "Produces the portable C# SDK message type used by NodeTool agent and workflow message pins.");
            });
    }

    internal static NodeToolMessage CreateMessage(
        NodeToolMessageRole role,
        string? content,
        string? toolCallId,
        bool isError)
        => new()
        {
            Role = role,
            Content = content ?? "",
            ToolCallId = string.IsNullOrWhiteSpace(toolCallId)
                ? null
                : toolCallId,
            IsError = isError ? true : null
        };
}
