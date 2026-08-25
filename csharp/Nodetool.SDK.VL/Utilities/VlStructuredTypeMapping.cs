using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json.Nodes;
using Nodetool.SDK.Types;
using Nodetool.SDK.Types.Assets;
using Nodetool.SDK.Values;

namespace Nodetool.SDK.VL.Utilities;

/// <summary>
/// Resolves structured NodeTool metadata to one stable CLR type for both
/// workflow pins and individual-node pins.
/// </summary>
internal static class VlStructuredTypeMapping
{
    private static readonly Lazy<NodeToolTypeRegistry> GeneratedTypes =
        new(CreateGeneratedTypeRegistry);

    public static (Type Type, object? DefaultValue) Resolve(
        string? type,
        string? typeName)
    {
        var classification = Classify(type, typeName);
        var clrType = classification.ClrType ?? typeof(object);
        object? defaultValue = clrType == typeof(string)
            ? string.Empty
            : clrType == typeof(byte[])
                ? Array.Empty<byte>()
                : clrType == typeof(JsonObject)
                    ? new JsonObject()
                    : typeof(BaseType).IsAssignableFrom(clrType) || clrType.IsValueType
                        ? Activator.CreateInstance(clrType)
                        : null;
        return (clrType, defaultValue);
    }

    public static NodeToolTypeClassification Classify(
        string? type,
        string? typeName,
        bool hasDeclaredValues = false)
        => NodeToolTypeClassifier.Classify(
            type,
            typeName,
            hasDeclaredValues,
            candidate => GeneratedTypes.Value.GetType(candidate));

    internal static Type? GetGeneratedType(string candidate)
        => GeneratedTypes.Value.GetType(candidate);

    private static NodeToolTypeRegistry CreateGeneratedTypeRegistry()
    {
        var registry = new NodeToolTypeRegistry();
        try
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(candidate => string.Equals(
                    candidate.GetName().Name,
                    "Nodetool.Types",
                    StringComparison.Ordinal));
            if (assembly == null)
            {
                var adapterDirectory = Path.GetDirectoryName(
                    typeof(VlStructuredTypeMapping).Assembly.Location);
                var assemblyPath = string.IsNullOrWhiteSpace(adapterDirectory)
                    ? null
                    : Path.Combine(adapterDirectory, "Nodetool.Types.dll");
                if (assemblyPath != null && File.Exists(assemblyPath))
                {
                    assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(
                        assemblyPath);
                }
            }

            if (assembly != null)
                registry.RegisterAllTypes(assembly);
            else
                registry.RegisterAllTypes();
        }
        catch (FileNotFoundException)
        {
            registry.RegisterAllTypes();
        }
        catch (FileLoadException)
        {
            registry.RegisterAllTypes();
        }
        return registry;
    }
}
