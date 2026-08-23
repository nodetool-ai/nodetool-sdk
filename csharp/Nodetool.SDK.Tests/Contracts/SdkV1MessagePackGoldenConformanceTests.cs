using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using MessagePack;
using MessagePack.Resolvers;
using Nodetool.SDK.Types;
using Nodetool.SDK.WebSocket;

namespace Nodetool.SDK.Tests.Contracts;

public sealed class SdkV1MessagePackGoldenConformanceTests
{
    private static readonly MessagePackSerializerOptions MessagePackOptions =
        MessagePackSerializerOptions.Standard.WithResolver(
            CompositeResolver.Create(
                ContractlessStandardResolver.Instance,
                StandardResolver.Instance));

    [Fact]
    public void EveryExecutionFrame_DecodesToItsPublishedBytes()
    {
        using var fixture = ExecutionFixture();
        var frames = fixture.RootElement.GetProperty("frames").EnumerateArray().ToArray();

        foreach (var frame in frames)
        {
            var bytes = Convert.FromHexString(
                frame.GetProperty("messagepack_hex").GetString()!);
            var decoded = MessagePackSerializer.Deserialize<Dictionary<string, object?>>(
                bytes,
                MessagePackOptions);

            Assert.True(
                JsonNode.DeepEquals(
                    JsonNode.Parse(frame.GetProperty("message").GetRawText()),
                    JsonSerializer.SerializeToNode(Normalize(decoded))),
                $"Execution frame did not match its golden bytes: {frame.GetProperty("name").GetString()}");
        }

        Assert.Equal(15, frames.Length);
        Assert.Equal(6, frames.Count(frame =>
            frame.GetProperty("direction").GetString() == "client"));
        Assert.Equal(9, frames.Count(frame =>
            frame.GetProperty("direction").GetString() == "server"));
    }

    [Fact]
    public void EveryServerExecutionFrame_IsConsumedByTheProductionDecoder()
    {
        using var fixture = ExecutionFixture();
        using var client = new MessagePackWebSocketClient();

        foreach (var frame in fixture.RootElement
                     .GetProperty("frames")
                     .EnumerateArray()
                     .Where(frame => frame.GetProperty("direction").GetString() == "server"))
        {
            var message = frame.GetProperty("message");
            var bytes = Convert.FromHexString(
                frame.GetProperty("messagepack_hex").GetString()!);
            var decoded = client.DeserializeMessagePack(bytes);

            Assert.NotNull(decoded);
            if (!message.TryGetProperty("type", out var typeElement))
            {
                Assert.IsType<Dictionary<string, object?>>(decoded);
                continue;
            }

            var expectedType = typeElement.GetString();
            Assert.IsType(ExpectedDecodedType(expectedType), decoded);
        }
    }

    private static Type ExpectedDecodedType(string? type) => type switch
    {
        "job_update" => typeof(JobUpdate),
        "node_update" => typeof(NodeUpdate),
        "node_progress" => typeof(NodeProgress),
        "output_update" => typeof(OutputUpdate),
        "chunk" => typeof(ChunkMessage),
        _ => typeof(Dictionary<string, object?>),
    };

    private static JsonDocument ExecutionFixture() => JsonDocument.Parse(
        File.ReadAllText(Path.Combine(
            SdkV1ContractFixture.BundleRoot,
            "fixtures",
            "sdk-v1",
            "execution-wire.json")));

    private static object? Normalize(object? value)
    {
        if (value is null || value is string || value is bool || value is byte[])
        {
            return value;
        }
        if (value is sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal)
        {
            return value;
        }
        if (value is IDictionary dictionary)
        {
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (DictionaryEntry item in dictionary)
            {
                result[Convert.ToString(
                    item.Key,
                    System.Globalization.CultureInfo.InvariantCulture)!] = Normalize(item.Value);
            }
            return result;
        }
        if (value is IEnumerable sequence)
        {
            return sequence.Cast<object?>().Select(Normalize).ToArray();
        }
        return value;
    }
}
