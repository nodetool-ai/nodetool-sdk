using System.Text.Json;
using Nodetool.SDK.Api.Models;

namespace Nodetool.SDK.Api.Wire;

internal sealed record SdkV1WireTypeMapping(
    Type? RequestType,
    Type ResponseType,
    Type ErrorType);

internal static class SdkV1WireMappings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    internal static IReadOnlyDictionary<string, SdkV1WireTypeMapping> Operations { get; } =
        new Dictionary<string, SdkV1WireTypeMapping>(StringComparer.Ordinal)
        {
            [SdkV1WireContract.CancelModelDownloadId] = new(
                typeof(SdkModelDownloadCancelRequest),
                typeof(SdkModelDownloadStateResponse),
                typeof(ApiErrorResponse)),
            [SdkV1WireContract.GetCapabilitiesId] = new(
                null,
                typeof(SdkCapabilitiesResponse),
                typeof(ApiErrorResponse)),
            [SdkV1WireContract.GetNodeTypeInventoryId] = new(
                null,
                typeof(NodeTypeInventoryResponse),
                typeof(ApiErrorResponse)),
            [SdkV1WireContract.GetWorkflowInterfaceId] = new(
                null,
                typeof(WorkflowInterfaceResponse),
                typeof(ApiErrorResponse)),
            [SdkV1WireContract.GetWorkflowInterfacesId] = new(
                typeof(WorkflowInterfacesRequest),
                typeof(WorkflowInterfacesResponse),
                typeof(ApiErrorResponse)),
            [SdkV1WireContract.ListModelDownloadsId] = new(
                typeof(SdkModelDownloadQuery),
                typeof(SdkModelDownloadSnapshotResponse),
                typeof(ApiErrorResponse)),
            [SdkV1WireContract.ListModelsId] = new(
                typeof(SdkModelCatalogQuery),
                typeof(SdkModelCatalogResponse),
                typeof(ApiErrorResponse)),
            [SdkV1WireContract.ListWorkflowSummariesId] = new(
                null,
                typeof(WorkflowSummaryListResponse),
                typeof(ApiErrorResponse)),
            [SdkV1WireContract.PreflightWorkflowId] = new(
                typeof(SdkPreflightRequest),
                typeof(SdkPreflightResponse),
                typeof(ApiErrorResponse)),
            [SdkV1WireContract.StartModelDownloadId] = new(
                typeof(SdkModelDownloadStartRequest),
                typeof(SdkModelDownloadStateResponse),
                typeof(ApiErrorResponse)),
            [SdkV1WireContract.UploadTemporaryAssetId] = new(
                null,
                typeof(TemporaryAssetUploadResponse),
                typeof(ApiErrorResponse)),
        };

    internal static T DeserializeResponse<T>(string operationId, string json)
    {
        var operation = Operation(operationId);
        var mapping = Mapping(operationId);
        if (mapping.ResponseType != typeof(T))
        {
            throw new InvalidOperationException(
                $"Operation '{operationId}' maps to {mapping.ResponseType.Name}, not {typeof(T).Name}.");
        }

        using var document = JsonDocument.Parse(json);
        ValidateRoot(
            document.RootElement,
            operation.RequiredResponseProperties,
            operation.ResponseEnums,
            $"{operationId} response");
        return JsonSerializer.Deserialize<T>(json, JsonOptions)
            ?? throw new InvalidDataException(
                $"The SDK response for '{operationId}' was empty or malformed.");
    }

    internal static string SerializeRequest(string operationId, object request)
    {
        var operation = Operation(operationId);
        var mapping = Mapping(operationId);
        if (mapping.RequestType is null || !mapping.RequestType.IsInstanceOfType(request))
        {
            throw new InvalidOperationException(
                $"Operation '{operationId}' does not map request type {request.GetType().Name}.");
        }

        var json = JsonSerializer.Serialize(request, mapping.RequestType, JsonOptions);
        using var document = JsonDocument.Parse(json);
        ValidateRoot(
            document.RootElement,
            operation.RequiredRequestProperties,
            operation.RequestEnums,
            $"{operationId} request");
        return json;
    }

    internal static void ValidateResponse(string operationId, JsonElement response)
    {
        var operation = Operation(operationId);
        ValidateRoot(
            response,
            operation.RequiredResponseProperties,
            operation.ResponseEnums,
            $"{operationId} response");
    }

    private static SdkV1WireTypeMapping Mapping(string operationId) =>
        Operations.TryGetValue(operationId, out var mapping)
            ? mapping
            : throw new InvalidOperationException(
                $"Unknown implemented SDK v1 HTTP operation '{operationId}'.");

    private static SdkV1WireOperation Operation(string operationId) =>
        SdkV1WireContract.HttpOperations.FirstOrDefault(
            operation => string.Equals(operation.Id, operationId, StringComparison.Ordinal))
        ?? throw new InvalidOperationException(
            $"Unknown implemented SDK v1 HTTP operation '{operationId}'.");

    private static void ValidateRoot(
        JsonElement value,
        IReadOnlyList<string> requiredProperties,
        IReadOnlyDictionary<string, IReadOnlyList<string>> enums,
        string label)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"The {label} must be a JSON object.");
        }

        foreach (var property in requiredProperties)
        {
            if (!value.TryGetProperty(property, out _))
            {
                throw new InvalidDataException(
                    $"The {label} is missing required property '{property}'.");
            }
        }

        foreach (var (property, allowedValues) in enums)
        {
            if (!value.TryGetProperty(property, out var member) ||
                member.ValueKind is JsonValueKind.Null)
            {
                continue;
            }
            if (member.ValueKind != JsonValueKind.String ||
                !allowedValues.Contains(member.GetString()!, StringComparer.Ordinal))
            {
                throw new InvalidDataException(
                    $"The {label} contains unsupported '{property}' value '{member}'.");
            }
        }
    }
}
