using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nodetool.SDK.Api;
using Nodetool.SDK.Api.Models;
using Nodetool.SDK.Types;

namespace Nodetool.SDK.Diagnostics;

public sealed record NodeToolTypeCoverageEntry(
    string Signature,
    string Type,
    string? TypeName,
    NodeToolTypeSupportKind Support,
    string? ClrType,
    int InputUses,
    int OutputUses,
    int NodeCount,
    IReadOnlyDictionary<string, int> Sources,
    IReadOnlyList<NodeTypeUsageExample> Examples,
    string Reason)
{
    public int TotalUses => InputUses + OutputUses;
}

public sealed record NodeToolTypeCoverageSummary(
    NodeToolTypeSupportKind Support,
    int Signatures,
    int Uses);

public sealed record NodeToolTypeCoverageReport(
    int Version,
    long RegistryRevision,
    int NodeCount,
    IReadOnlyList<NodeToolTypeCoverageSummary> Summary,
    IReadOnlyList<NodeToolTypeCoverageEntry> Entries)
{
    public int UnsupportedSignatures => Entries.Count(entry =>
        entry.Support == NodeToolTypeSupportKind.Unsupported);

    public string ToJson(bool indented = true)
        => JsonSerializer.Serialize(this, new JsonSerializerOptions
        {
            WriteIndented = indented,
            Converters = { new JsonStringEnumConverter() }
        });

    public string ToMarkdown()
    {
        var output = new StringBuilder();
        output.AppendLine("# NodeTool SDK type coverage");
        output.AppendLine();
        output.AppendLine($"Registry revision: `{RegistryRevision}`  ");
        output.AppendLine($"Nodes: `{NodeCount}`  ");
        output.AppendLine($"Signatures: `{Entries.Count}`  ");
        output.AppendLine($"Unsupported signatures: `{UnsupportedSignatures}`");
        output.AppendLine();
        output.AppendLine("## Summary");
        output.AppendLine();
        output.AppendLine("| Support | Signatures | Uses |");
        output.AppendLine("| --- | ---: | ---: |");
        foreach (var item in Summary)
        {
            output.AppendLine(
                $"| {item.Support} | {item.Signatures} | {item.Uses} |");
        }
        output.AppendLine();
        output.AppendLine("## Inventory");
        output.AppendLine();
        output.AppendLine(
            "| Signature | Support | CLR type | Inputs | Outputs | Example |");
        output.AppendLine("| --- | --- | --- | ---: | ---: | --- |");
        foreach (var entry in Entries)
        {
            var example = entry.Examples.FirstOrDefault();
            var exampleText = example == null
                ? string.Empty
                : $"{example.NodeType} ({example.Direction}: {example.Pin})";
            output.AppendLine(
                $"| `{Escape(entry.Signature)}` | {entry.Support} | " +
                $"`{Escape(entry.ClrType ?? "-")}` | {entry.InputUses} | " +
                $"{entry.OutputUses} | {Escape(exampleText)} |");
        }
        return output.ToString();
    }

    private static string Escape(string value)
        => value.Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("`", "'", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
}

public static class NodeToolTypeCoverage
{
    public static async Task<NodeToolTypeCoverageReport> FetchAsync(
        INodetoolClient client,
        Func<string, Type?>? structuredTypeResolver = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var usages = new List<NodeTypeUsage>();
        NodeTypeInventoryResponse? firstPage = null;
        var cursor = 0;
        while (true)
        {
            var page = await client.GetNodeTypeInventoryAsync(
                    cursor,
                    100,
                    cancellationToken)
                .ConfigureAwait(false);
            firstPage ??= page;
            usages.AddRange(page.Types);
            if (!page.NextCursor.HasValue || page.NextCursor.Value <= cursor)
                break;
            cursor = page.NextCursor.Value;
        }

        return Create(
            firstPage?.Version ?? 1,
            firstPage?.RegistryRevision ?? 0,
            firstPage?.NodeCount ?? 0,
            usages,
            structuredTypeResolver);
    }

    public static NodeToolTypeCoverageReport Create(
        int version,
        long registryRevision,
        int nodeCount,
        IEnumerable<NodeTypeUsage> usages,
        Func<string, Type?>? structuredTypeResolver = null)
    {
        ArgumentNullException.ThrowIfNull(usages);
        var entries = usages
            .Select(usage => CreateEntry(usage, structuredTypeResolver))
            .OrderBy(entry => SupportOrder(entry.Support))
            .ThenByDescending(entry => entry.TotalUses)
            .ThenBy(entry => entry.Signature, StringComparer.Ordinal)
            .ToArray();
        var summary = Enum.GetValues<NodeToolTypeSupportKind>()
            .Select(support => new NodeToolTypeCoverageSummary(
                support,
                entries.Count(entry => entry.Support == support),
                entries.Where(entry => entry.Support == support)
                    .Sum(entry => entry.TotalUses)))
            .Where(item => item.Signatures > 0)
            .ToArray();
        return new NodeToolTypeCoverageReport(
            version,
            registryRevision,
            nodeCount,
            summary,
            entries);
    }

    private static NodeToolTypeCoverageEntry CreateEntry(
        NodeTypeUsage usage,
        Func<string, Type?>? structuredTypeResolver)
    {
        var classification = NodeToolTypeClassifier.Classify(
            usage.Type,
            usage.TypeName,
            usage.Values.Count > 0,
            structuredTypeResolver);
        return new NodeToolTypeCoverageEntry(
            usage.Signature,
            usage.Type,
            usage.TypeName,
            classification.Kind,
            classification.ClrType?.FullName,
            usage.InputUses,
            usage.OutputUses,
            usage.NodeCount,
            new Dictionary<string, int>(usage.Sources, StringComparer.Ordinal),
            usage.Examples.ToArray(),
            classification.Reason);
    }

    private static int SupportOrder(NodeToolTypeSupportKind support)
        => support switch
        {
            NodeToolTypeSupportKind.Unsupported => 0,
            NodeToolTypeSupportKind.IntentionalGeneric => 1,
            NodeToolTypeSupportKind.GeneratedDto => 2,
            NodeToolTypeSupportKind.PortableContract => 3,
            NodeToolTypeSupportKind.Native => 4,
            NodeToolTypeSupportKind.DynamicSelection => 5,
            _ => 6
        };
}
