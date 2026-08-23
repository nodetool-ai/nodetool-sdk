using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Nodetool.SDK.Tests.Contracts;

/// <summary>
/// Focused Draft 2020-12 evaluator for the validation keywords emitted by the
/// pinned SDK schemas. It deliberately has no network or NuGet dependency.
/// </summary>
internal sealed class SdkV1JsonSchemaValidator : IDisposable
{
    private readonly Dictionary<string, JsonDocument> _documents =
        new(StringComparer.Ordinal);

    public IReadOnlyList<string> Validate(string reference, JsonElement value)
    {
        var parts = reference.Split('#', 2);
        var root = Document(parts[0]).RootElement;
        var schema = parts.Length == 1 || parts[1].Length == 0
            ? root
            : ResolvePointer(root, parts[1]);
        var errors = new List<string>();
        Evaluate(schema, value, root, "$", errors);
        return errors;
    }

    public void Dispose()
    {
        foreach (var document in _documents.Values)
        {
            document.Dispose();
        }
        _documents.Clear();
    }

    private JsonDocument Document(string filename)
    {
        if (_documents.TryGetValue(filename, out var existing))
        {
            return existing;
        }
        var document = SdkV1ContractFixture.ReadDocument(
            "bundle",
            "schema",
            filename);
        _documents.Add(filename, document);
        return document;
    }

    private static void Evaluate(
        JsonElement schema,
        JsonElement value,
        JsonElement documentRoot,
        string path,
        List<string> errors)
    {
        if (schema.ValueKind == JsonValueKind.True)
        {
            return;
        }
        if (schema.ValueKind == JsonValueKind.False)
        {
            errors.Add($"{path}: schema is false");
            return;
        }

        if (schema.TryGetProperty("$ref", out var reference))
        {
            var referenceValue = reference.GetString()!;
            if (!referenceValue.StartsWith('#'))
            {
                errors.Add($"{path}: unsupported external schema reference {referenceValue}");
                return;
            }
            Evaluate(
                ResolvePointer(documentRoot, referenceValue[1..]),
                value,
                documentRoot,
                path,
                errors);
        }

        if (schema.TryGetProperty("allOf", out var allOf))
        {
            foreach (var option in allOf.EnumerateArray())
            {
                Evaluate(option, value, documentRoot, path, errors);
            }
        }
        if (schema.TryGetProperty("anyOf", out var anyOf) &&
            !anyOf.EnumerateArray().Any(option => IsValid(option, value, documentRoot, path)))
        {
            errors.Add($"{path}: no anyOf alternative matched");
            return;
        }
        if (schema.TryGetProperty("oneOf", out var oneOf) &&
            oneOf.EnumerateArray().Count(option => IsValid(option, value, documentRoot, path)) != 1)
        {
            errors.Add($"{path}: expected exactly one matching oneOf alternative");
            return;
        }
        if (schema.TryGetProperty("not", out var notSchema) &&
            IsValid(notSchema, value, documentRoot, path))
        {
            errors.Add($"{path}: matched forbidden schema");
        }

        if (schema.TryGetProperty("const", out var constant) &&
            !JsonEquals(constant, value))
        {
            errors.Add($"{path}: value does not match const");
        }
        if (schema.TryGetProperty("enum", out var enumValues) &&
            !enumValues.EnumerateArray().Any(candidate => JsonEquals(candidate, value)))
        {
            errors.Add($"{path}: value is not in enum");
        }

        if (schema.TryGetProperty("type", out var typeSchema) &&
            !MatchesType(typeSchema, value))
        {
            errors.Add($"{path}: expected type {typeSchema.GetRawText()}");
            return;
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            EvaluateObject(schema, value, documentRoot, path, errors);
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            EvaluateArray(schema, value, documentRoot, path, errors);
        }
        else if (value.ValueKind == JsonValueKind.String)
        {
            EvaluateString(schema, value.GetString()!, path, errors);
        }
        else if (value.ValueKind == JsonValueKind.Number)
        {
            EvaluateNumber(schema, value, path, errors);
        }
    }

    private static void EvaluateObject(
        JsonElement schema,
        JsonElement value,
        JsonElement documentRoot,
        string path,
        List<string> errors)
    {
        if (schema.TryGetProperty("required", out var required))
        {
            foreach (var property in required.EnumerateArray())
            {
                var name = property.GetString()!;
                if (!value.TryGetProperty(name, out _))
                {
                    errors.Add($"{path}: missing required property '{name}'");
                }
            }
        }

        var propertySchemas = schema.TryGetProperty("properties", out var properties)
            ? properties
            : default;
        foreach (var property in value.EnumerateObject())
        {
            if (propertySchemas.ValueKind == JsonValueKind.Object &&
                propertySchemas.TryGetProperty(property.Name, out var propertySchema))
            {
                Evaluate(
                    propertySchema,
                    property.Value,
                    documentRoot,
                    $"{path}.{property.Name}",
                    errors);
                continue;
            }

            if (schema.TryGetProperty("additionalProperties", out var additional))
            {
                if (additional.ValueKind == JsonValueKind.False)
                {
                    errors.Add($"{path}: additional property '{property.Name}' is not allowed");
                }
                else if (additional.ValueKind == JsonValueKind.Object)
                {
                    Evaluate(
                        additional,
                        property.Value,
                        documentRoot,
                        $"{path}.{property.Name}",
                        errors);
                }
            }
        }

        var count = value.EnumerateObject().Count();
        CheckIntegerLimit(schema, "minProperties", count, (actual, limit) => actual >= limit, path, errors);
        CheckIntegerLimit(schema, "maxProperties", count, (actual, limit) => actual <= limit, path, errors);
    }

    private static void EvaluateArray(
        JsonElement schema,
        JsonElement value,
        JsonElement documentRoot,
        string path,
        List<string> errors)
    {
        var items = value.EnumerateArray().ToArray();
        CheckIntegerLimit(schema, "minItems", items.Length, (actual, limit) => actual >= limit, path, errors);
        CheckIntegerLimit(schema, "maxItems", items.Length, (actual, limit) => actual <= limit, path, errors);
        if (schema.TryGetProperty("items", out var itemSchema))
        {
            for (var index = 0; index < items.Length; index++)
            {
                Evaluate(itemSchema, items[index], documentRoot, $"{path}[{index}]", errors);
            }
        }
        if (schema.TryGetProperty("uniqueItems", out var unique) && unique.GetBoolean())
        {
            var distinct = items.Select(item => item.GetRawText()).Distinct(StringComparer.Ordinal).Count();
            if (distinct != items.Length)
            {
                errors.Add($"{path}: array items must be unique");
            }
        }
    }

    private static void EvaluateString(
        JsonElement schema,
        string value,
        string path,
        List<string> errors)
    {
        CheckIntegerLimit(schema, "minLength", value.Length, (actual, limit) => actual >= limit, path, errors);
        CheckIntegerLimit(schema, "maxLength", value.Length, (actual, limit) => actual <= limit, path, errors);
        if (schema.TryGetProperty("pattern", out var pattern) &&
            !Regex.IsMatch(value, pattern.GetString()!, RegexOptions.CultureInvariant))
        {
            errors.Add($"{path}: string does not match required pattern");
        }
    }

    private static void EvaluateNumber(
        JsonElement schema,
        JsonElement value,
        string path,
        List<string> errors)
    {
        var number = value.GetDecimal();
        if (schema.TryGetProperty("minimum", out var minimum) && number < minimum.GetDecimal())
        {
            errors.Add($"{path}: number is below minimum");
        }
        if (schema.TryGetProperty("maximum", out var maximum) && number > maximum.GetDecimal())
        {
            errors.Add($"{path}: number is above maximum");
        }
    }

    private static void CheckIntegerLimit(
        JsonElement schema,
        string keyword,
        int actual,
        Func<int, int, bool> predicate,
        string path,
        List<string> errors)
    {
        if (schema.TryGetProperty(keyword, out var limit) &&
            !predicate(actual, limit.GetInt32()))
        {
            errors.Add($"{path}: failed {keyword} {limit.GetInt32().ToString(CultureInfo.InvariantCulture)}");
        }
    }

    private static bool IsValid(
        JsonElement schema,
        JsonElement value,
        JsonElement documentRoot,
        string path)
    {
        var errors = new List<string>();
        Evaluate(schema, value, documentRoot, path, errors);
        return errors.Count == 0;
    }

    private static bool MatchesType(JsonElement typeSchema, JsonElement value)
    {
        if (typeSchema.ValueKind == JsonValueKind.Array)
        {
            return typeSchema.EnumerateArray().Any(type => MatchesType(type, value));
        }
        return typeSchema.GetString() switch
        {
            "null" => value.ValueKind == JsonValueKind.Null,
            "object" => value.ValueKind == JsonValueKind.Object,
            "array" => value.ValueKind == JsonValueKind.Array,
            "string" => value.ValueKind == JsonValueKind.String,
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "number" => value.ValueKind == JsonValueKind.Number,
            "integer" => value.ValueKind == JsonValueKind.Number &&
                value.TryGetDecimal(out var number) && decimal.Truncate(number) == number,
            _ => false,
        };
    }

    private static JsonElement ResolvePointer(JsonElement root, string pointer)
    {
        var value = root;
        foreach (var segment in pointer.TrimStart('/').Split('/'))
        {
            value = value.GetProperty(segment.Replace("~1", "/").Replace("~0", "~"));
        }
        return value;
    }

    private static bool JsonEquals(JsonElement left, JsonElement right) =>
        JsonNode.DeepEquals(
            JsonNode.Parse(left.GetRawText()),
            JsonNode.Parse(right.GetRawText()));
}
