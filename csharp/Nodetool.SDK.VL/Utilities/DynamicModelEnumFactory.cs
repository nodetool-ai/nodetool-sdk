using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using VL.Core;
using VL.Lib.Collections;
using Nodetool.SDK.Models;
using Nodetool.SDK.Values;

namespace Nodetool.SDK.VL.Utilities;

/// <summary>
/// Projects the current server model catalog onto stable compiler-visible
/// dynamic-enum types. Type identity depends only on compatibility, never on
/// the changing model list.
/// </summary>
internal static class DynamicModelEnumFactory
{
    private sealed record EnumMapping(
        string Compatibility,
        IReadOnlyDictionary<string, object> VisibleWireValues,
        IReadOnlyDictionary<string, object> HistoricalWireValues);

    private static readonly ConcurrentDictionary<Type, EnumMapping> ByType = new();
    private static readonly object CatalogUpdateLock = new();
    private static readonly object DefinitionUpdateLock = new();
    private static readonly MethodInfo ConfigureSlotMethod = typeof(
            DynamicModelEnumFactory)
        .GetMethod(
            nameof(ConfigureSlot),
            BindingFlags.NonPublic | BindingFlags.Static)!;
    private static SynchronizationContext? _synchronizationContext;
    public static void Configure(SynchronizationContext? synchronizationContext)
        => _synchronizationContext = synchronizationContext;

    public static bool IsModelType(string? value)
    {
        var type = value?.Trim().ToLowerInvariant();
        return type is
                "language_model" or "image_model" or "video_model" or
                "tts_model" or "asr_model" or "music_model" or
                "embedding_model" or "llama_model" or "llama_cpp_model" ||
            type?.StartsWith("hf.", StringComparison.Ordinal) == true ||
            type?.StartsWith("tjs.", StringComparison.Ordinal) == true;
    }

    public static Type? GetOrCreate(string? compatibility)
    {
        if (!IsModelType(compatibility))
            return null;

        var normalized = compatibility!.Trim().ToLowerInvariant();
        var markerType = CreateMarkerType(SHA256.HashData(
            Encoding.UTF8.GetBytes(normalized)));
        var enumType = typeof(ModelDynamicEnum<>).MakeGenericType(markerType);
        var mapping = ByType.GetOrAdd(
            enumType,
            _ => new EnumMapping(
                normalized,
                new Dictionary<string, object>(StringComparer.Ordinal),
                new Dictionary<string, object>(StringComparer.Ordinal)));
        ConfigureDefinition(markerType, mapping.VisibleWireValues);
        return enumType;
    }

    public static bool UpdateCatalog(ModelCatalogSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (CatalogUpdateLock)
        {
            if (!snapshot.LastSuccessfulRefreshUtc.HasValue)
                return false;

            var changed = false;

            foreach (var group in snapshot.Models
                         .Where(model => model.IsReady && IsModelType(model.Compatibility))
                         .GroupBy(model => model.Compatibility, StringComparer.OrdinalIgnoreCase))
            {
                changed |= UpdateCompatibility(group.Key, group.ToArray());
            }

            var active = snapshot.Models
                .Where(model => model.IsReady)
                .Select(model => model.Compatibility)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in ByType)
            {
                if (!active.Contains(pair.Value.Compatibility))
                    changed |= UpdateCompatibility(pair.Value.Compatibility, []);
            }

            return changed;
        }
    }

    public static object? GetDefaultValue(Type enumType)
    {
        if (!IsAppHostAvailable())
            return null;
        var entry = GetDefaultEntry(enumType);
        return entry.Length == 0
            ? null
            : Activator.CreateInstance(enumType, entry);
    }

    internal static string GetDefaultEntry<TMarker>()
        => GetDefaultEntry(typeof(ModelDynamicEnum<TMarker>));

    private static string GetDefaultEntry(Type enumType)
        => ByType.TryGetValue(enumType, out var mapping)
            ? mapping.VisibleWireValues.Keys.FirstOrDefault() ?? ""
            : "";

    public static bool TryToWireValue(object? value, out object? wireValue)
    {
        wireValue = null;
        if (value is not IDynamicEnum dynamicEnum ||
            !ByType.TryGetValue(value.GetType(), out var mapping))
        {
            return false;
        }

        if (mapping.HistoricalWireValues.TryGetValue(
                dynamicEnum.Value,
                out var mapped))
        {
            wireValue = mapped;
            return true;
        }
        wireValue = dynamicEnum.Tag ?? dynamicEnum.Value;
        return true;
    }

    public static bool TryFromWireValue(
        Type enumType,
        object? wireValue,
        out object? enumValue)
    {
        enumValue = null;
        if (!ByType.TryGetValue(enumType, out var mapping))
            return false;
        var identity = WireIdentity(wireValue);
        var entry = mapping.HistoricalWireValues.FirstOrDefault(pair =>
            string.Equals(
                WireIdentity(pair.Value),
                identity,
                StringComparison.Ordinal));
        if (string.IsNullOrEmpty(entry.Key))
            return TryRegisterProvisionalWireValue(
                enumType,
                mapping,
                wireValue,
                out enumValue);
        enumValue = Activator.CreateInstance(enumType, entry.Key);
        return enumValue != null;
    }

    private static string WireIdentity(object? value)
    {
        var json = System.Text.Json.JsonSerializer.SerializeToElement(value);
        if (json.ValueKind != System.Text.Json.JsonValueKind.Object)
            return json.ToString();
        return string.Join(
            "\u001f",
            new[] { "type", "provider", "id", "repo_id", "path" }
                .Select(name => json.TryGetProperty(name, out var property)
                    ? property.ToString()
                    : ""));
    }

    internal static void ResetCatalog()
    {
        lock (CatalogUpdateLock)
        {
            foreach (var pair in ByType)
                UpdateCompatibility(pair.Value.Compatibility, []);
        }
    }

    private static bool UpdateCompatibility(
        string compatibility,
        IReadOnlyList<ModelDescriptor> models)
    {
        var normalized = compatibility.Trim().ToLowerInvariant();
        var markerType = CreateMarkerType(SHA256.HashData(
            Encoding.UTF8.GetBytes(normalized)));
        var enumType = typeof(ModelDynamicEnum<>).MakeGenericType(markerType);
        ByType.TryGetValue(enumType, out var previous);
        var visible = CreateEntries(models);
        if (previous != null && EntriesEqual(previous.VisibleWireValues, visible))
            return false;

        var historical = previous?.HistoricalWireValues.ToDictionary(
                pair => pair.Key,
                pair => pair.Value,
                StringComparer.Ordinal) ??
            new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var pair in visible)
            historical[pair.Key] = pair.Value;
        var mapping = new EnumMapping(normalized, visible, historical);
        ByType[enumType] = mapping;
        ConfigureDefinition(markerType, visible);
        return true;
    }

    private static bool EntriesEqual(
        IReadOnlyDictionary<string, object> left,
        IReadOnlyDictionary<string, object> right)
    {
        if (left.Count != right.Count)
            return false;
        foreach (var pair in left)
        {
            if (!right.TryGetValue(pair.Key, out var value) ||
                !string.Equals(
                    System.Text.Json.JsonSerializer.Serialize(pair.Value),
                    System.Text.Json.JsonSerializer.Serialize(value),
                    StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    private static IReadOnlyDictionary<string, object> CreateEntries(
        IReadOnlyList<ModelDescriptor> models)
    {
        var entries = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var model in models
                     .OrderByDescending(model => model.Recommended)
                     .ThenByDescending(model => string.Equals(
                         model.Availability,
                         Nodetool.SDK.Api.Models.SdkModelAvailability.ReadyLocal,
                         StringComparison.Ordinal))
                     .ThenBy(model => model.DisplayName, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(model => model.Provider, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(model => model.Id, StringComparer.OrdinalIgnoreCase))
        {
            var label = CreateLabel(
                FirstNonEmpty(
                    model.DisplayName,
                    model.RepositoryId,
                    model.Id,
                    model.Path),
                FirstNonEmpty(model.Provider, model.RepositoryId, model.Id));
            var unique = MakeUniqueLabel(entries, label, model.Id);
            entries[unique] = model.Select().ToInputValue();
        }
        return entries;
    }

    private static bool TryRegisterProvisionalWireValue(
        Type enumType,
        EnumMapping expectedMapping,
        object? wireValue,
        out object? enumValue)
    {
        enumValue = null;
        var json = System.Text.Json.JsonSerializer.SerializeToElement(wireValue);
        if (json.ValueKind != System.Text.Json.JsonValueKind.Object ||
            !json.TryGetProperty("type", out var typeProperty) ||
            !string.Equals(
                typeProperty.GetString(),
                expectedMapping.Compatibility,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var displayName = GetJsonString(json, "name");
        var source = FirstNonEmpty(
            GetJsonString(json, "provider"),
            GetJsonString(json, "repo_id"),
            GetJsonString(json, "id"),
            GetJsonString(json, "path"));
        if (string.IsNullOrWhiteSpace(displayName) &&
            string.IsNullOrWhiteSpace(source))
        {
            return false;
        }

        lock (CatalogUpdateLock)
        {
            if (!ByType.TryGetValue(enumType, out var current) ||
                !string.Equals(
                    current.Compatibility,
                    expectedMapping.Compatibility,
                    StringComparison.Ordinal))
            {
                return false;
            }

            var identity = WireIdentity(wireValue);
            var existing = current.HistoricalWireValues.FirstOrDefault(pair =>
                string.Equals(WireIdentity(pair.Value), identity, StringComparison.Ordinal));
            if (!string.IsNullOrEmpty(existing.Key))
            {
                enumValue = Activator.CreateInstance(enumType, existing.Key);
                return enumValue != null;
            }

            var normalizedWireValue = NodeToolValueConverter.Convert(
                wireValue,
                typeof(object));
            if (normalizedWireValue == null)
                return false;

            var visible = current.VisibleWireValues.ToDictionary(
                pair => pair.Key,
                pair => pair.Value,
                StringComparer.Ordinal);
            var label = MakeUniqueLabel(
                visible,
                CreateLabel(displayName, source));
            visible[label] = normalizedWireValue;

            var historical = current.HistoricalWireValues.ToDictionary(
                pair => pair.Key,
                pair => pair.Value,
                StringComparer.Ordinal);
            historical[label] = normalizedWireValue;
            ByType[enumType] = current with
            {
                VisibleWireValues = visible,
                HistoricalWireValues = historical
            };
            ConfigureDefinition(enumType.GetGenericArguments()[0], visible);
            enumValue = Activator.CreateInstance(enumType, label);
            return enumValue != null;
        }
    }

    private static string CreateLabel(string? displayName, string? source)
    {
        var name = FirstNonEmpty(displayName, source, "Model")!;
        return string.IsNullOrWhiteSpace(source) ||
               string.Equals(name, source, StringComparison.OrdinalIgnoreCase)
            ? name
            : $"{name} — {source}";
    }

    private static string MakeUniqueLabel(
        IReadOnlyDictionary<string, object> entries,
        string label,
        string? disambiguator = null)
    {
        if (!entries.ContainsKey(label))
            return label;

        if (!string.IsNullOrWhiteSpace(disambiguator))
        {
            var qualified = $"{label} [{disambiguator.Trim()}]";
            if (!entries.ContainsKey(qualified))
                return qualified;
            label = qualified;
        }

        var unique = label;
        var suffix = 2;
        while (entries.ContainsKey(unique))
            unique = $"{label} ({suffix++})";
        return unique;
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    private static string? GetJsonString(
        System.Text.Json.JsonElement json,
        string propertyName)
        => json.TryGetProperty(propertyName, out var property) &&
           property.ValueKind == System.Text.Json.JsonValueKind.String
            ? property.GetString()
            : null;

    private static void ConfigureDefinition(
        Type markerType,
        IReadOnlyDictionary<string, object> entries)
    {
        if (!IsAppHostAvailable())
            return;

        void Apply()
        {
            try
            {
                var enumType = typeof(ModelDynamicEnum<>).MakeGenericType(markerType);
                if (!ByType.TryGetValue(enumType, out var current) ||
                    !ReferenceEquals(current.VisibleWireValues, entries))
                {
                    return;
                }
                ConfigureSlotMethod
                    .MakeGenericMethod(markerType)
                    .Invoke(null, [entries]);
            }
            catch (Exception exception)
            {
                VlLog.Error(
                    $"model enum update failed: " +
                    VlLog.SafeError(exception.GetBaseException()));
            }
        }
        var context = _synchronizationContext;
        if (context != null && SynchronizationContext.Current != context)
            context.Post(_ => Apply(), null);
        else
            Apply();
    }

    private static void ConfigureSlot<TMarker>(
        IReadOnlyDictionary<string, object> entries)
    {
        // Catalog refreshes from overlapping AppHosts can be posted onto
        // different synchronization contexts. The underlying vvvv enum
        // definition is process-global and its Clear/Add update is not atomic.
        lock (DefinitionUpdateLock)
        {
            var definition = ModelDynamicEnumDefinition<TMarker>.Instance;
            definition.BeginUpdate();
            try
            {
                definition.Clear();
                foreach (var entry in entries)
                    definition.AddEntry(entry.Key, entry.Value);
            }
            finally
            {
                definition.EndUpdate();
            }
        }
    }

    private static bool IsAppHostAvailable()
    {
        try
        {
            _ = AppHost.Global;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static Type CreateMarkerType(byte[] hash)
    {
        var markerAssembly = typeof(E00).Assembly;
        var markerNamespace = typeof(E00).Namespace;
        var bytes = new Type[4];
        for (var index = 0; index < bytes.Length; index++)
        {
            bytes[index] = markerAssembly.GetType(
                $"{markerNamespace}.E{hash[index]:X2}",
                throwOnError: true)!;
        }
        return typeof(EnumId<,,,>).MakeGenericType(bytes);
    }
}

public sealed class ModelDynamicEnumDefinition<TMarker>
    : ManualDynamicEnumDefinitionBase<ModelDynamicEnumDefinition<TMarker>>
{
}

public sealed class ModelDynamicEnum<TMarker>
    : DynamicEnumBase<
        ModelDynamicEnum<TMarker>,
        ModelDynamicEnumDefinition<TMarker>>
{
    public ModelDynamicEnum()
        : base(DynamicModelEnumFactory.GetDefaultEntry<TMarker>())
    {
    }

    public ModelDynamicEnum(string value) : base(value) { }
}
