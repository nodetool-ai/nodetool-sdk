using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using MessagePack;
using MessagePack.Resolvers;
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
    public void EveryWebSocketGolden_DecodesToItsPublishedMeaning()
    {
        var fixturePaths = WebSocketFixturePaths();
        using var client = new MessagePackWebSocketClient();

        foreach (var fixturePath in fixturePaths)
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(fixturePath));
            var root = fixture.RootElement;
            var requestBytes = Convert.FromHexString(
                root.GetProperty("messagepack_request_hex").GetString()!);
            var responseBytes = Convert.FromHexString(
                root.GetProperty("messagepack_response_hex").GetString()!);

            var request = MessagePackSerializer.Deserialize<Dictionary<string, object?>>(
                requestBytes,
                MessagePackOptions);
            var response = Assert.IsType<Dictionary<string, object?>>(
                client.DeserializeMessagePack(responseBytes));

            Assert.True(JsonNode.DeepEquals(
                JsonNode.Parse(root.GetProperty("request").GetRawText()),
                JsonSerializer.SerializeToNode(Normalize(request))));
            Assert.True(JsonNode.DeepEquals(
                JsonNode.Parse(root.GetProperty("response").GetRawText()),
                JsonSerializer.SerializeToNode(Normalize(response))));
        }

        Assert.Equal(8, fixturePaths.Length);
    }

    [Fact]
    public void EverySupportedRequestEnvelope_PreservesCommandAndCorrelation()
    {
        foreach (var fixturePath in WebSocketFixturePaths())
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(fixturePath));
            var expected = fixture.RootElement.GetProperty("request");
            var command = expected.GetProperty("command").GetString()!;
            var requestId = expected.GetProperty("request_id").GetString()!;
            var data = JsonSerializer.Deserialize<Dictionary<string, object?>>(
                expected.GetProperty("data").GetRawText())!;

            var envelope = MessagePackWebSocketClient.CreateRequestEnvelope(
                command,
                data,
                requestId);

            Assert.Equal(command, envelope["command"]);
            Assert.Equal(requestId, envelope["request_id"]);
            Assert.Same(data, envelope["data"]);
        }
    }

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
                result[Convert.ToString(item.Key, System.Globalization.CultureInfo.InvariantCulture)!] =
                    Normalize(item.Value);
            }
            return result;
        }
        if (value is IEnumerable sequence)
        {
            return sequence.Cast<object?>().Select(Normalize).ToArray();
        }
        return value;
    }

    private static string[] WebSocketFixturePaths() => Directory
        .GetFiles(
            Path.Combine(SdkV1ContractFixture.BundleRoot, "fixtures", "sdk-v1"),
            "ws-*.json")
        .Order(StringComparer.Ordinal)
        .ToArray();
}
