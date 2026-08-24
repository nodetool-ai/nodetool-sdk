using Nodetool.SDK.Values;
using Nodetool.SDK.VL.Factories;
using Xunit;

namespace Nodetool.SDK.VL.UnitTests;

public sealed class MessageNodeFactoryTests
{
    [Fact]
    public void CreateMessage_PreservesUsefulHistoryFields()
    {
        var message = MessageNodeFactory.CreateMessage(
            NodeToolMessageRole.Tool,
            "result",
            "call-1",
            true);

        Assert.Equal(NodeToolMessageRole.Tool, message.Role);
        Assert.Equal("result", message.Content);
        Assert.Equal("call-1", message.ToolCallId);
        Assert.True(message.IsError);
    }

    [Fact]
    public void CreateMessage_OmitsEmptyOptionalFields()
    {
        var message = MessageNodeFactory.CreateMessage(
            NodeToolMessageRole.User,
            null,
            " ",
            false);

        Assert.Equal("", message.Content);
        Assert.Null(message.ToolCallId);
        Assert.Null(message.IsError);
    }
}
