namespace Nodetool.SDK.Api.Wire;

internal sealed record SdkV1WireOperation(
    string Id,
    string Method,
    string Path,
    string RequestKind,
    string? RequestSchema,
    string ResponseSchema,
    int ResponseStatus,
    bool BinaryRequest,
    IReadOnlyList<string> ErrorStatuses,
    IReadOnlyList<string> RequiredRequestProperties,
    IReadOnlyList<string> RequiredResponseProperties,
    IReadOnlyDictionary<string, IReadOnlyList<string>> RequestEnums,
    IReadOnlyDictionary<string, IReadOnlyList<string>> ResponseEnums)
{
    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> NoEnums { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
}
