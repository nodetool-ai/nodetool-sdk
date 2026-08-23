using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Nodetool.SDK.Api.Models;
using Nodetool.SDK.Api.Wire;
using Nodetool.SDK.Configuration;

namespace Nodetool.SDK.Tests.Contracts;

public sealed class SdkV1WireContractTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    [Fact]
    public void GeneratedWireInventory_MatchesPinnedImplementedHttpOperations()
    {
        using var manifest = SdkV1ContractFixture.ReadDocument(
            "bundle",
            "schema",
            "sdk-v1.operations.json");
        var expected = manifest.RootElement
            .GetProperty("operations")
            .EnumerateArray()
            .Where(operation =>
                operation.GetProperty("transport").GetString() == "http" &&
                operation.GetProperty("status").GetString() == "implemented")
            .OrderBy(operation => operation.GetProperty("id").GetString(), StringComparer.Ordinal)
            .ToArray();
        var actual = SdkV1WireContract.HttpOperations
            .OrderBy(operation => operation.Id, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal("1", SdkV1WireContract.ProtocolVersion);
        Assert.Equal(
            "b9297a9cddb7778fcadbd7ef288a82761f64afe75369f54fd3ad3bcdccab9554",
            SdkV1WireContract.BundleDigest);
        Assert.Equal(11, actual.Length);
        Assert.Equal(expected.Length, actual.Length);

        for (var index = 0; index < expected.Length; index++)
        {
            var expectedOperation = expected[index];
            var actualOperation = actual[index];
            var expectedId = expectedOperation.GetProperty("id").GetString()!;
            var expectedMethod = expectedOperation.GetProperty("method").GetString()!;
            var expectedPath = expectedOperation.GetProperty("path").GetString()!;
            var request = expectedOperation.GetProperty("request");
            var requestKind = "none";
            string? requestSchema = null;
            var binaryRequest = false;
            if (request.TryGetProperty("body", out var body))
            {
                binaryRequest = body.TryGetProperty("binary", out var binary) && binary.GetBoolean();
                requestKind = binaryRequest ? "multipart" : "body";
                if (body.TryGetProperty("schema", out var bodySchema))
                {
                    requestSchema = bodySchema.GetString();
                }
            }
            else if (request.TryGetProperty("query", out var querySchema))
            {
                requestKind = "query";
                requestSchema = querySchema.GetString();
            }
            var response = expectedOperation.GetProperty("response");
            var responseSchema = response.GetProperty("schema").GetString()!;

            Assert.Equal(expectedId, actualOperation.Id);
            Assert.Equal(expectedMethod, actualOperation.Method);
            Assert.Equal(expectedPath, actualOperation.Path);
            Assert.Equal(requestKind, actualOperation.RequestKind);
            Assert.Equal(requestSchema, actualOperation.RequestSchema);
            Assert.Equal(responseSchema, actualOperation.ResponseSchema);
            Assert.Equal(
                int.Parse(response.GetProperty("status").GetString()!),
                actualOperation.ResponseStatus);
            Assert.Equal(binaryRequest, actualOperation.BinaryRequest);
            Assert.Equal(
                expectedOperation.GetProperty("errors")
                    .EnumerateArray()
                    .Select(error => error.GetProperty("status").GetString()!)
                    .Order(StringComparer.Ordinal),
                actualOperation.ErrorStatuses);
            Assert.Equal(RequiredProperties(requestSchema), actualOperation.RequiredRequestProperties);
            Assert.Equal(RequiredProperties(responseSchema), actualOperation.RequiredResponseProperties);
            AssertEnumsEqual(DirectEnums(requestSchema), actualOperation.RequestEnums);
            AssertEnumsEqual(DirectEnums(responseSchema), actualOperation.ResponseEnums);

            var constantPrefix = char.ToUpperInvariant(expectedId[0]) + expectedId[1..];
            Assert.Equal(expectedId, ConstantValue(constantPrefix + "Id"));
            Assert.Equal(expectedMethod, ConstantValue(constantPrefix + "Method"));
            Assert.Equal(expectedPath, ConstantValue(constantPrefix + "Path"));
        }
    }

    [Fact]
    public void PublicEndpointConstants_AreBackedByGeneratedWirePaths()
    {
        Assert.Equal(SdkV1WireContract.GetCapabilitiesPath, NodetoolConstants.Endpoints.SdkCapabilitiesV1);
        Assert.Equal(SdkV1WireContract.PreflightWorkflowPath, NodetoolConstants.Endpoints.SdkPreflightV1);
        Assert.Equal(SdkV1WireContract.ListModelsPath, NodetoolConstants.Endpoints.SdkModelsV1);
        Assert.Equal(SdkV1WireContract.ListModelDownloadsPath, NodetoolConstants.Endpoints.SdkModelDownloadsV1);
        Assert.Equal(SdkV1WireContract.CancelModelDownloadPath, NodetoolConstants.Endpoints.SdkModelDownloadCancelV1);
        Assert.Equal(SdkV1WireContract.GetNodeTypeInventoryPath, NodetoolConstants.Endpoints.NodeTypeInventoryV1);
        Assert.Equal(SdkV1WireContract.ListWorkflowSummariesPath, NodetoolConstants.Endpoints.WorkflowSummariesV1);
        Assert.Equal(
            SdkV1WireContract.GetWorkflowInterfaceFormat + "?version=1",
            NodetoolConstants.Endpoints.WorkflowInterfaceV1);
        Assert.Equal(SdkV1WireContract.GetWorkflowInterfacesPath, NodetoolConstants.Endpoints.WorkflowInterfacesV1);
        Assert.Equal(SdkV1WireContract.UploadTemporaryAssetPath, NodetoolConstants.Endpoints.TemporaryAssetUploadV1);
    }

    [Fact]
    public void EveryOperation_MapsSchemaPropertiesToExistingPublicDtos()
    {
        Assert.Equal(
            SdkV1WireContract.HttpOperations.Select(operation => operation.Id).Order(),
            SdkV1WireMappings.Operations.Keys.Order());

        foreach (var operation in SdkV1WireContract.HttpOperations)
        {
            var mapping = SdkV1WireMappings.Operations[operation.Id];
            Assert.Equal(typeof(ApiErrorResponse), mapping.ErrorType);
            AssertSchemaPropertiesAreMapped(operation.ResponseSchema, mapping.ResponseType);
            if (operation.RequestKind == "body")
            {
                Assert.NotNull(mapping.RequestType);
                AssertSchemaPropertiesAreMapped(operation.RequestSchema!, mapping.RequestType!);
            }
        }
    }

    [Fact]
    public void SupportedJsonRequests_ReencodeAndRetainRequiredWireFields()
    {
        var requestCount = 0;
        using var schemaValidator = new SdkV1JsonSchemaValidator();
        foreach (var (operation, successBody, requestBody) in HttpSuccesses())
        {
            _ = successBody;
            if (operation.RequestKind != "body")
            {
                continue;
            }

            var mapping = SdkV1WireMappings.Operations[operation.Id];
            var request = JsonSerializer.Deserialize(
                requestBody.GetRawText(),
                mapping.RequestType!,
                JsonOptions);
            Assert.NotNull(request);

            var encoded = SdkV1WireMappings.SerializeRequest(operation.Id, request!);
            using var encodedDocument = JsonDocument.Parse(encoded);
            var errors = schemaValidator.Validate(
                operation.RequestSchema!,
                encodedDocument.RootElement);
            Assert.True(
                errors.Count == 0,
                $"{operation.Id} request failed its pinned schema: {string.Join("; ", errors)}");
            foreach (var required in operation.RequiredRequestProperties)
            {
                Assert.True(
                    encodedDocument.RootElement.TryGetProperty(required, out _),
                    $"{operation.Id} omitted required request property '{required}'.");
            }
            requestCount += 1;
        }

        Assert.Equal(4, requestCount);
    }

    [Fact]
    public void MissingRequiredResponseFields_FailBeforePublicMapping()
    {
        foreach (var (operation, successBody, _) in HttpSuccesses())
        {
            var required = Assert.Single(operation.RequiredResponseProperties.Take(1));
            var missing = JsonNode.Parse(successBody.GetRawText())!.AsObject();
            Assert.True(missing.Remove(required));
            using var document = JsonDocument.Parse(missing.ToJsonString());

            Assert.Throws<InvalidDataException>(() =>
                SdkV1WireMappings.ValidateResponse(operation.Id, document.RootElement));
        }
    }

    [Fact]
    public void InvalidRootEnumValues_FailBeforePublicMapping()
    {
        var checkedEnums = 0;
        foreach (var (operation, successBody, _) in HttpSuccesses())
        {
            foreach (var property in operation.ResponseEnums.Keys)
            {
                var invalid = JsonNode.Parse(successBody.GetRawText())!.AsObject();
                invalid[property] = "__future_unsupported_value__";
                using var document = JsonDocument.Parse(invalid.ToJsonString());

                Assert.Throws<InvalidDataException>(() =>
                    SdkV1WireMappings.ValidateResponse(operation.Id, document.RootElement));
                checkedEnums += 1;
            }
        }

        Assert.Equal(8, checkedEnums);
    }

    private static IEnumerable<(SdkV1WireOperation Operation, JsonElement SuccessBody, JsonElement RequestBody)>
        HttpSuccesses()
    {
        var fixtureDirectory = Path.Combine(
            SdkV1ContractFixture.BundleRoot,
            "fixtures",
            "sdk-v1");
        foreach (var path in Directory.GetFiles(fixtureDirectory, "http-*.json").Order())
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(path));
            var route = fixture.RootElement.GetProperty("route");
            var method = route.GetProperty("method").GetString();
            var routePath = route.GetProperty("path").GetString()!
                .Split('?', 2)[0]
                .Replace(":id", "{id}", StringComparison.Ordinal);
            var operation = Assert.Single(
                SdkV1WireContract.HttpOperations,
                candidate => candidate.Method == method && candidate.Path == routePath);
            var success = fixture.RootElement
                .GetProperty("captures")
                .GetProperty("success");

            yield return (
                operation,
                success.GetProperty("response").GetProperty("body").Clone(),
                success.GetProperty("request").GetProperty("body").Clone());
        }
    }

    private static void AssertSchemaPropertiesAreMapped(string reference, Type type)
    {
        var schema = ResolveSchema(reference);
        var schemaProperties = schema.GetProperty("properties")
            .EnumerateObject()
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        var mappedProperties = type
            .GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Select(property =>
                property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ??
                JsonNamingPolicy.CamelCase.ConvertName(property.Name))
            .ToHashSet(StringComparer.Ordinal);

        Assert.All(schemaProperties, property => Assert.Contains(property, mappedProperties));
    }

    private static JsonElement ResolveSchema(string reference)
    {
        var parts = reference.Split('#', 2);
        using var bundle = SdkV1ContractFixture.ReadDocument(
            "bundle",
            "schema",
            parts[0]);
        var value = bundle.RootElement;
        foreach (var segment in parts[1].TrimStart('/').Split('/'))
        {
            value = value.GetProperty(segment.Replace("~1", "/").Replace("~0", "~"));
        }
        return value.Clone();
    }

    private static string ConstantValue(string fieldName) =>
        (string)(typeof(SdkV1WireContract)
            .GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic)
            ?.GetRawConstantValue()
            ?? throw new InvalidOperationException($"Missing generated constant {fieldName}."));

    private static string[] RequiredProperties(string? reference) =>
        reference is null
            ? []
            : ResolveSchema(reference).TryGetProperty("required", out var required)
                ? required.EnumerateArray()
                    .Select(value => value.GetString()!)
                    .Order(StringComparer.Ordinal)
                    .ToArray()
                : [];

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> DirectEnums(
        string? reference)
    {
        if (reference is null)
        {
            return new Dictionary<string, IReadOnlyList<string>>();
        }

        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var schema = ResolveSchema(reference);
        foreach (var property in schema.GetProperty("properties").EnumerateObject())
        {
            JsonElement enumValues = default;
            if (!property.Value.TryGetProperty("enum", out enumValues) &&
                property.Value.TryGetProperty("anyOf", out var alternatives))
            {
                foreach (var alternative in alternatives.EnumerateArray())
                {
                    if (alternative.TryGetProperty("enum", out enumValues))
                    {
                        break;
                    }
                }
            }
            if (enumValues.ValueKind != JsonValueKind.Array ||
                enumValues.EnumerateArray().Any(value => value.ValueKind != JsonValueKind.String))
            {
                continue;
            }
            result[property.Name] = enumValues
                .EnumerateArray()
                .Select(value => value.GetString()!)
                .Order(StringComparer.Ordinal)
                .ToArray();
        }
        return result;
    }

    private static void AssertEnumsEqual(
        IReadOnlyDictionary<string, IReadOnlyList<string>> expected,
        IReadOnlyDictionary<string, IReadOnlyList<string>> actual)
    {
        Assert.Equal(expected.Keys.Order(), actual.Keys.Order());
        foreach (var property in expected.Keys)
        {
            Assert.Equal(expected[property], actual[property]);
        }
    }
}
