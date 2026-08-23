using Nodetool.SDK.Api.Models;

namespace Nodetool.SDK.VL.Utilities;

/// <summary>
/// Projects server metadata features that do not have a direct VL equivalent
/// onto stable VL pins.
/// </summary>
internal static class VlNodeMetadataAdapter
{
    internal const string ConcatNodeType = "nodetool.text.Concat";
    internal const string ConcatInputsPin = "inputs";

    public static void AddSyntheticInputs(NodeMetadataResponse metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (!metadata.SupportsDynamicInputs ||
            !string.Equals(
                metadata.NodeType,
                ConcatNodeType,
                StringComparison.Ordinal) ||
            metadata.Properties.Any(property =>
                string.Equals(
                    property.Name,
                    ConcatInputsPin,
                    StringComparison.Ordinal)))
        {
            return;
        }

        metadata.Properties.Add(new NodeProperty
        {
            Name = ConcatInputsPin,
            Title = "Inputs",
            Description = "Text values to concatenate in order.",
            Type = new NodeTypeDefinition
            {
                Type = "list",
                TypeArgs = [new NodeTypeDefinition { Type = "str" }]
            },
            Default = Array.Empty<string>()
        });
    }
}
