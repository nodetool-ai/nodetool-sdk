using System.Text.Json.Nodes;
using Nodetool.SDK.Types.Assets;
using Nodetool.SDK.Values;

namespace Nodetool.SDK.Types;

public enum NodeToolTypeSupportKind
{
    Native,
    PortableContract,
    GeneratedDto,
    DynamicSelection,
    IntentionalGeneric,
    Unsupported
}

public sealed record NodeToolTypeClassification(
    string TypeToken,
    string? TypeName,
    NodeToolTypeSupportKind Kind,
    Type? ClrType,
    string Reason)
{
    public bool UsesFallback =>
        Kind is NodeToolTypeSupportKind.IntentionalGeneric or
            NodeToolTypeSupportKind.Unsupported;
}

/// <summary>
/// Host-neutral policy for classifying NodeTool metadata. Host adapters may
/// project the resulting portable CLR type to a native image, path, enum, or
/// collection type, but should not maintain a second semantic type policy.
/// </summary>
public static class NodeToolTypeClassifier
{
    private static readonly HashSet<string> DynamicModelTypes = new(
        StringComparer.Ordinal)
    {
        "language_model",
        "image_model",
        "video_model",
        "tts_model",
        "asr_model",
        "music_model",
        "embedding_model",
        "llama_model",
        "llama_cpp_model"
    };

    public static NodeToolTypeClassification Classify(
        string? type,
        string? typeName = null,
        bool hasDeclaredValues = false,
        Func<string, Type?>? structuredTypeResolver = null)
    {
        var token = Normalize(type);
        var declaredName = string.IsNullOrWhiteSpace(typeName)
            ? null
            : typeName.Trim();

        if (hasDeclaredValues || token == "enum")
        {
            return Result(
                token,
                declaredName,
                NodeToolTypeSupportKind.DynamicSelection,
                null,
                "The declared choices are projected by the host adapter.");
        }

        if (IsDynamicModelType(token))
        {
            return Result(
                token,
                declaredName,
                NodeToolTypeSupportKind.DynamicSelection,
                null,
                "The connected server model catalog supplies the choices.");
        }

        if (structuredTypeResolver != null &&
            declaredName != null &&
            token is "object" or "dict" or "map" or "record_type" &&
            structuredTypeResolver(declaredName) is { } namedType)
        {
            return Result(
                token,
                declaredName,
                NodeToolTypeSupportKind.GeneratedDto,
                namedType,
                $"Resolved by the generated type catalog as {namedType.FullName}.");
        }

        var known = token switch
        {
            "str" or "string" or "text" or "chunk" or "tool_name" =>
                Native(token, declaredName, typeof(string)),
            "int" or "integer" => Native(token, declaredName, typeof(int)),
            "float" or "number" => Native(token, declaredName, typeof(float)),
            "bool" or "boolean" => Native(token, declaredName, typeof(bool)),
            "bytes" => Native(token, declaredName, typeof(byte[])),
            "file" or "file_path" => Native(token, declaredName, typeof(string)),
            "date" => Native(token, declaredName, typeof(DateOnly)),
            "datetime" => Native(token, declaredName, typeof(DateTimeOffset)),
            "image_size" => Portable(
                token,
                declaredName,
                typeof(NodeToolImageSize)),
            "color" => Portable(token, declaredName, typeof(NodeToolColor)),
            "dict" or "map" or "record_type" =>
                Native(token, declaredName, typeof(JsonObject)),
            "json" => Portable(token, declaredName, typeof(JsonRef)),
            "dataframe" => Portable(token, declaredName, typeof(DataframeRef)),
            "script" => Portable(token, declaredName, typeof(ScriptRef)),
            "timeline" => Portable(token, declaredName, typeof(TimelineRef)),
            "sketch" => Portable(token, declaredName, typeof(SketchRef)),
            "message" => Portable(token, declaredName, typeof(NodeToolMessage)),
            "image" => Portable(token, declaredName, typeof(ImageRef)),
            "audio" => Portable(token, declaredName, typeof(AudioRef)),
            "video" => Portable(token, declaredName, typeof(VideoRef)),
            "document" => Portable(token, declaredName, typeof(DocumentRef)),
            "asset" or "asset_ref" =>
                Portable(token, declaredName, typeof(GenericAssetRef)),
            "folder" => Portable(token, declaredName, typeof(FolderRef)),
            "model_ref" => Portable(token, declaredName, typeof(ModelRef)),
            "model_3d" => Portable(token, declaredName, typeof(Model3DRef)),
            "font" => Portable(token, declaredName, typeof(FontRef)),
            "list" or "array" or "tuple" => Result(
                token,
                declaredName,
                NodeToolTypeSupportKind.Native,
                null,
                "The host chooses its typed collection representation."),
            _ => null
        };
        if (known != null)
            return known;

        if (structuredTypeResolver != null)
        {
            foreach (var candidate in new[] { declaredName, type }
                         .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
                         .Select(candidate => candidate!.Trim())
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (structuredTypeResolver(candidate) is { } generatedType)
                {
                    return Result(
                        token,
                        declaredName,
                        NodeToolTypeSupportKind.GeneratedDto,
                        generatedType,
                        $"Resolved by the generated type catalog as {generatedType.FullName}.");
                }
            }
        }

        if (token is "any" or "object" or "union" or "oneof" or "either" or "none")
        {
            return Result(
                token,
                declaredName,
                NodeToolTypeSupportKind.IntentionalGeneric,
                typeof(object),
                "The metadata does not declare one stable CLR shape.");
        }

        return Result(
            token,
            declaredName,
            NodeToolTypeSupportKind.Unsupported,
            typeof(object),
            "No portable mapping or generated structured type is available.");
    }

    public static bool IsDynamicModelType(string? type)
    {
        var token = Normalize(type);
        return DynamicModelTypes.Contains(token) ||
               token.StartsWith("hf.", StringComparison.Ordinal) ||
               token.StartsWith("tjs.", StringComparison.Ordinal);
    }

    private static string Normalize(string? value)
        => value?.Trim().ToLowerInvariant() ?? string.Empty;

    private static NodeToolTypeClassification Native(
        string token,
        string? typeName,
        Type clrType)
        => Result(
            token,
            typeName,
            NodeToolTypeSupportKind.Native,
            clrType,
            $"Uses the native CLR type {clrType.FullName}.");

    private static NodeToolTypeClassification Portable(
        string token,
        string? typeName,
        Type clrType)
        => Result(
            token,
            typeName,
            NodeToolTypeSupportKind.PortableContract,
            clrType,
            $"Uses the portable SDK contract {clrType.FullName}.");

    private static NodeToolTypeClassification Result(
        string token,
        string? typeName,
        NodeToolTypeSupportKind kind,
        Type? clrType,
        string reason)
        => new(token, typeName, kind, clrType, reason);
}
