using Nodetool.SDK.Diagnostics;
using Nodetool.SDK.Types;
using Nodetool.SDK.VL.Services;
using Nodetool.SDK.VL.Utilities;
using VL.Core;
using VL.Core.CompilerServices;

namespace Nodetool.SDK.VL.Factories;

internal static class TypeCoverageNodeFactory
{
    public static IVLNodeDescription? CreateNode(
        IVLNodeDescriptionFactory? factory)
        => factory?.NewNodeDescription(
            name: "TypeCoverage",
            category: "Nodetool.Diagnostics",
            fragmented: false,
            bc =>
            {
                var refresh = bc.Pin(
                    "Refresh",
                    typeof(bool),
                    false,
                    "Refresh type coverage",
                    "Fetch the SDK type inventory on a rising edge.");
                var summary = bc.Pin(
                    "Summary",
                    typeof(string),
                    "Not loaded",
                    "Coverage summary",
                    "Signature and use counts grouped by support policy.");
                var unsupported = bc.Pin(
                    "UnsupportedTypes",
                    typeof(string),
                    "",
                    "Unsupported type tokens",
                    "Explicit schema-less or not-yet-mapped type tokens.");
                var unsupportedCount = bc.Pin(
                    "UnsupportedCount",
                    typeof(int),
                    0,
                    "Unsupported signatures",
                    "Number of unsupported inventory signatures.");
                var loading = bc.Pin(
                    "IsLoading",
                    typeof(bool),
                    false,
                    "Audit in progress",
                    "True while inventory pages are being fetched.");
                var error = bc.Pin(
                    "Error",
                    typeof(string),
                    "",
                    "Audit error",
                    "Empty after a successful audit.");

                return bc.Node(
                    inputs: [refresh],
                    outputs:
                    [
                        summary,
                        unsupported,
                        unsupportedCount,
                        loading,
                        error
                    ],
                    newNode: ibc =>
                    {
                        var stateLock = new object();
                        var lastRefresh = false;
                        var currentSummary = "Not loaded";
                        var currentUnsupported = "";
                        var currentUnsupportedCount = 0;
                        var isLoading = false;
                        var currentError = "";
                        long requestVersion = 0;

                        void StartRefresh()
                        {
                            var version = Interlocked.Increment(ref requestVersion);
                            lock (stateLock)
                            {
                                isLoading = true;
                                currentError = "";
                            }
                            _ = RunAsync();

                            async Task RunAsync()
                            {
                                try
                                {
                                    var client = await NodeToolClientProvider
                                        .GetApiClientAsync()
                                        .ConfigureAwait(false);
                                    var report = await NodeToolTypeCoverage.FetchAsync(
                                            client,
                                            VlStructuredTypeMapping.GetGeneratedType)
                                        .ConfigureAwait(false);
                                    if (version != Interlocked.Read(ref requestVersion))
                                        return;
                                    var summaryText = string.Join(
                                        " | ",
                                        report.Summary.Select(item =>
                                            $"{item.Support}: {item.Signatures} signatures / {item.Uses} uses"));
                                    var unsupportedText = string.Join(
                                        ", ",
                                        report.Entries
                                            .Where(entry => entry.Support ==
                                                NodeToolTypeSupportKind.Unsupported)
                                            .Select(entry => entry.Type)
                                            .Distinct(StringComparer.Ordinal)
                                            .Order(StringComparer.Ordinal));
                                    lock (stateLock)
                                    {
                                        currentSummary = summaryText;
                                        currentUnsupported = unsupportedText;
                                        currentUnsupportedCount =
                                            report.UnsupportedSignatures;
                                        isLoading = false;
                                    }
                                }
                                catch (Exception ex)
                                {
                                    if (version != Interlocked.Read(ref requestVersion))
                                        return;
                                    lock (stateLock)
                                    {
                                        isLoading = false;
                                        currentError = VlLog.SafeError(ex);
                                    }
                                }
                            }
                        }

                        return ibc.Node(
                            inputs:
                            [
                                ibc.Input<bool>(value =>
                                {
                                    if (value && !lastRefresh)
                                        StartRefresh();
                                    lastRefresh = value;
                                })
                            ],
                            outputs:
                            [
                                ibc.Output<string>(() =>
                                {
                                    lock (stateLock) return currentSummary;
                                }),
                                ibc.Output<string>(() =>
                                {
                                    lock (stateLock) return currentUnsupported;
                                }),
                                ibc.Output<int>(() =>
                                {
                                    lock (stateLock) return currentUnsupportedCount;
                                }),
                                ibc.Output<bool>(() =>
                                {
                                    lock (stateLock) return isLoading;
                                }),
                                ibc.Output<string>(() =>
                                {
                                    lock (stateLock) return currentError;
                                })
                            ]);
                    },
                    summary: "Inspect C# and vvvv coverage of live NodeTool types",
                    remarks:
                        "This is a read-only SDK v1 inventory audit. Intentional generic values are reported separately from unsupported types.");
            });
}
