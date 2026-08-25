using System.Text.Json;
using System.Text.Json.Nodes;
using VL.Core;
using VL.Core.CompilerServices;

namespace Nodetool.SDK.VL.Factories;

/// <summary>
/// Small host-facing utility surface for the portable JSON pin types.
/// </summary>
internal static class JsonNodeFactory
{
    public static IEnumerable<IVLNodeDescription> CreateNodes(
        IVLNodeDescriptionFactory? factory)
    {
        if (factory == null)
            yield break;

        var parse = CreateParseNode(factory);
        if (parse != null)
            yield return parse;
        var serialize = CreateSerializeNode(factory);
        if (serialize != null)
            yield return serialize;
        var get = CreateGetNode(factory);
        if (get != null)
            yield return get;
        var set = CreateSetNode(factory);
        if (set != null)
            yield return set;
    }

    internal static (JsonObject Value, bool IsValid, string Error) Parse(
        string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return (new JsonObject(), true, string.Empty);
        try
        {
            var node = JsonNode.Parse(json);
            return node is JsonObject value
                ? (value, true, string.Empty)
                : (new JsonObject(), false, "JSON value must be an object.");
        }
        catch (JsonException ex)
        {
            return (new JsonObject(), false, ex.Message);
        }
    }

    internal static string Serialize(JsonNode? value, bool indented)
        => (value ?? new JsonObject()).ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = indented
        });

    internal static (JsonNode Value, bool Found) Get(
        JsonObject? value,
        string? key)
    {
        if (value != null &&
            !string.IsNullOrWhiteSpace(key) &&
            value.TryGetPropertyValue(key, out var result) &&
            result != null)
        {
            return (result, true);
        }
        return (new JsonObject(), false);
    }

    internal static JsonObject Set(
        JsonObject? value,
        string? key,
        JsonNode? item)
    {
        var result = value?.DeepClone().AsObject() ?? new JsonObject();
        if (!string.IsNullOrWhiteSpace(key))
            result[key] = item?.DeepClone();
        return result;
    }

    private static IVLNodeDescription? CreateParseNode(
        IVLNodeDescriptionFactory factory)
        => factory.NewNodeDescription(
            name: "Parse",
            category: "Nodetool.JSON",
            fragmented: false,
            bc =>
            {
                var input = bc.Pin("JSON", typeof(string), "", "JSON text", "Object-shaped JSON text.");
                var value = bc.Pin("Value", typeof(JsonObject), new JsonObject(), "Parsed JSON object", "Typed portable JSON object.");
                var valid = bc.Pin("IsValid", typeof(bool), true, "Parse status", "True when the input is empty or valid object-shaped JSON.");
                var error = bc.Pin("Error", typeof(string), "", "Parse error", "Empty when parsing succeeds.");
                return bc.Node(
                    inputs: [input],
                    outputs: [value, valid, error],
                    newNode: ibc =>
                    {
                        var lastJson = "";
                        var state = Parse(string.Empty);
                        return ibc.Node(
                            inputs: [ibc.Input<string>(json =>
                            {
                                json ??= "";
                                if (string.Equals(json, lastJson, StringComparison.Ordinal))
                                    return;
                                lastJson = json;
                                state = Parse(json);
                            }, "")],
                            outputs:
                            [
                                ibc.Output<JsonObject>(() => state.Value),
                                ibc.Output<bool>(() => state.IsValid),
                                ibc.Output<string>(() => state.Error)
                            ]);
                    },
                    summary: "Parse JSON object text",
                    remarks: "Produces the same JsonObject type used by NodeTool dict pins.");
            });

    private static IVLNodeDescription? CreateSerializeNode(
        IVLNodeDescriptionFactory factory)
        => factory.NewNodeDescription(
            name: "Serialize",
            category: "Nodetool.JSON",
            fragmented: false,
            bc =>
            {
                var value = bc.Pin("Value", typeof(JsonNode), new JsonObject(), "JSON value", "A typed JSON object or nested value.");
                var indented = bc.Pin("Indented", typeof(bool), false, "Pretty-print", "Add whitespace for readability.");
                var json = bc.Pin("JSON", typeof(string), "{}", "JSON text", "Serialized JSON text.");
                return bc.Node(
                    inputs: [value, indented],
                    outputs: [json],
                    newNode: ibc =>
                    {
                        JsonNode current = new JsonObject();
                        var pretty = false;
                        var rendered = Serialize(current, pretty);
                        void Refresh() => rendered = Serialize(current, pretty);
                        return ibc.Node(
                            inputs:
                            [
                                ibc.Input<JsonNode>(item =>
                                {
                                    item ??= new JsonObject();
                                    if (ReferenceEquals(item, current))
                                        return;
                                    current = item;
                                    Refresh();
                                }, current),
                                ibc.Input<bool>(item =>
                                {
                                    if (item == pretty)
                                        return;
                                    pretty = item;
                                    Refresh();
                                }, false)
                            ],
                            outputs: [ibc.Output<string>(() => rendered)]);
                    },
                    summary: "Serialize a JSON value");
            });

    private static IVLNodeDescription? CreateGetNode(
        IVLNodeDescriptionFactory factory)
        => factory.NewNodeDescription(
            name: "Get",
            category: "Nodetool.JSON",
            fragmented: false,
            bc =>
            {
                var value = bc.Pin("Value", typeof(JsonObject), new JsonObject(), "JSON object", "Object to inspect.");
                var key = bc.Pin("Key", typeof(string), "", "Property name", "Exact JSON property name.");
                var result = bc.Pin("Result", typeof(JsonNode), new JsonObject(), "Property value", "The nested JSON value, or an empty object when missing.");
                var found = bc.Pin("Found", typeof(bool), false, "Property status", "True when the property exists and is not JSON null.");
                return bc.Node(
                    inputs: [value, key],
                    outputs: [result, found],
                    newNode: ibc =>
                    {
                        JsonObject current = new();
                        var currentKey = "";
                        var state = Get(current, currentKey);
                        void Refresh() => state = Get(current, currentKey);
                        return ibc.Node(
                            inputs:
                            [
                                ibc.Input<JsonObject>(item =>
                                {
                                    item ??= new JsonObject();
                                    if (ReferenceEquals(item, current))
                                        return;
                                    current = item;
                                    Refresh();
                                }, current),
                                ibc.Input<string>(item =>
                                {
                                    item ??= "";
                                    if (string.Equals(item, currentKey, StringComparison.Ordinal))
                                        return;
                                    currentKey = item;
                                    Refresh();
                                }, "")
                            ],
                            outputs:
                            [
                                ibc.Output<JsonNode>(() => state.Value),
                                ibc.Output<bool>(() => state.Found)
                            ]);
                    },
                    summary: "Get a JSON object property");
            });

    private static IVLNodeDescription? CreateSetNode(
        IVLNodeDescriptionFactory factory)
        => factory.NewNodeDescription(
            name: "Set",
            category: "Nodetool.JSON",
            fragmented: false,
            bc =>
            {
                var value = bc.Pin("Value", typeof(JsonObject), new JsonObject(), "JSON object", "Source object; it is not mutated.");
                var key = bc.Pin("Key", typeof(string), "", "Property name", "Property to add or replace.");
                var item = bc.Pin("Item", typeof(JsonNode), new JsonObject(), "Property value", "Nested JSON value.");
                var result = bc.Pin("Result", typeof(JsonObject), new JsonObject(), "Updated object", "A cloned object containing the updated property.");
                return bc.Node(
                    inputs: [value, key, item],
                    outputs: [result],
                    newNode: ibc =>
                    {
                        JsonObject current = new();
                        var currentKey = "";
                        JsonNode currentItem = new JsonObject();
                        var resultValue = Set(current, currentKey, currentItem);
                        void Refresh() => resultValue = Set(current, currentKey, currentItem);
                        return ibc.Node(
                            inputs:
                            [
                                ibc.Input<JsonObject>(entry =>
                                {
                                    entry ??= new JsonObject();
                                    if (ReferenceEquals(entry, current))
                                        return;
                                    current = entry;
                                    Refresh();
                                }, current),
                                ibc.Input<string>(entry =>
                                {
                                    entry ??= "";
                                    if (string.Equals(entry, currentKey, StringComparison.Ordinal))
                                        return;
                                    currentKey = entry;
                                    Refresh();
                                }, ""),
                                ibc.Input<JsonNode>(entry =>
                                {
                                    entry ??= new JsonObject();
                                    if (ReferenceEquals(entry, currentItem))
                                        return;
                                    currentItem = entry;
                                    Refresh();
                                }, currentItem)
                            ],
                            outputs: [ibc.Output<JsonObject>(() => resultValue)]);
                    },
                    summary: "Set a JSON object property");
            });
}
