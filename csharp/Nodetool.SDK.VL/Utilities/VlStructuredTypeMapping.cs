using System.Reflection;
using Nodetool.SDK.Types;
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
        foreach (var candidate in new[] { typeName, type }
                     .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
                     .Select(candidate => candidate!)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            // Message is part of the portable SDK because host applications
            // need to construct it, not merely inspect a generated catalog DTO.
            if (string.Equals(candidate, "message", StringComparison.OrdinalIgnoreCase))
                return (typeof(NodeToolMessage), null);

            if (GeneratedTypes.Value.GetType(candidate) is { } resolvedType)
                return (resolvedType, null);
        }

        return (typeof(object), null);
    }

    private static NodeToolTypeRegistry CreateGeneratedTypeRegistry()
    {
        var registry = new NodeToolTypeRegistry();
        registry.RegisterAllTypes(Assembly.Load("Nodetool.Types"));
        return registry;
    }
}
