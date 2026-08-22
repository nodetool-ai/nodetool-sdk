using System.Text.Json;
using System.Text.Json.Nodes;
using Nodetool.SDK.Api.Models;

namespace Nodetool.SDK.Tests.Contracts;

public sealed class SdkV1HttpGoldenConformanceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly IReadOnlyDictionary<string, Type> ResponseTypes =
        new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            ["capabilities"] = typeof(SdkCapabilitiesResponse),
            ["model_catalog"] = typeof(SdkModelCatalogResponse),
            ["model_download_list"] = typeof(SdkModelDownloadSnapshotResponse),
            ["model_download_start"] = typeof(SdkModelDownloadStateResponse),
            ["model_download_cancel"] = typeof(SdkModelDownloadStateResponse),
            ["node_type_inventory"] = typeof(NodeTypeInventoryResponse),
            ["preflight"] = typeof(SdkPreflightResponse),
            ["temporary_asset_upload"] = typeof(TemporaryAssetUploadResponse),
            ["workflow_interface"] = typeof(WorkflowInterfaceResponse),
            ["workflow_interfaces"] = typeof(WorkflowInterfacesResponse),
            ["workflow_summaries"] = typeof(WorkflowSummaryListResponse),
        };

    [Fact]
    public void EveryHttpGolden_DeserializesSuccessAndStableErrors()
    {
        var fixturePaths = HttpFixturePaths();
        var captureCount = 0;
        var structuredErrorCount = 0;

        foreach (var fixturePath in fixturePaths)
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(fixturePath));
            var root = fixture.RootElement;
            var operation = root.GetProperty("operation").GetString()
                ?? throw new InvalidDataException($"Missing operation in {fixturePath}");
            var responseType = ResponseTypes[operation];

            foreach (var capture in root.GetProperty("captures").EnumerateObject())
            {
                captureCount += 1;
                var body = capture.Value.GetProperty("response").GetProperty("body");
                Assert.NotEqual(JsonValueKind.Undefined, body.ValueKind);

                if (capture.NameEquals("success"))
                {
                    Assert.NotNull(JsonSerializer.Deserialize(
                        body.GetRawText(),
                        responseType,
                        JsonOptions));
                    continue;
                }

                // Routing-only 404/405 bodies are deliberately outside an
                // OpenAPI operation. Stable SDK errors carry code/detail.
                if (body.ValueKind == JsonValueKind.Object &&
                    body.TryGetProperty("code", out _))
                {
                    var error = JsonSerializer.Deserialize<ApiErrorResponse>(
                        body.GetRawText(),
                        JsonOptions);
                    Assert.NotNull(error);
                    Assert.False(string.IsNullOrWhiteSpace(error.Code));
                    Assert.False(string.IsNullOrWhiteSpace(error.Detail));
                    structuredErrorCount += 1;
                }
                else
                {
                    Assert.Equal(JsonValueKind.Object, body.ValueKind);
                }
            }
        }

        Assert.Equal(11, fixturePaths.Length);
        Assert.Equal(45, captureCount);
        Assert.Equal(27, structuredErrorCount);
    }

    [Fact]
    public void EveryHttpSuccess_IgnoresUnknownAdditionalResponseFields()
    {
        foreach (var fixturePath in HttpFixturePaths())
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(fixturePath));
            var root = fixture.RootElement;
            var operation = root.GetProperty("operation").GetString()
                ?? throw new InvalidDataException($"Missing operation in {fixturePath}");
            var successBody = root
                .GetProperty("captures")
                .GetProperty("success")
                .GetProperty("response")
                .GetProperty("body");
            var additiveBody = JsonNode.Parse(successBody.GetRawText())!.AsObject();
            additiveBody["future_server_field"] = new JsonObject
            {
                ["introduced_after_sdk_release"] = true,
            };

            Assert.NotNull(JsonSerializer.Deserialize(
                additiveBody.ToJsonString(),
                ResponseTypes[operation],
                JsonOptions));
        }
    }

    private static string[] HttpFixturePaths() => Directory
        .GetFiles(
            Path.Combine(SdkV1ContractFixture.BundleRoot, "fixtures", "sdk-v1"),
            "http-*.json")
        .Order(StringComparer.Ordinal)
        .ToArray();
}
