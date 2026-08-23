using Nodetool.SDK.WebSocket;

namespace Nodetool.SDK.Tests.WebSocket;

public sealed class MessagePackWebSocketClientTests
{
    [Fact]
    public void PongTimestamp_UsesWireCompatibleNumber()
    {
        var pong = MessagePackWebSocketClient.CreatePongMessage();

        Assert.Equal("pong", pong["type"]);
        Assert.IsType<double>(pong["ts"]);
    }
}
