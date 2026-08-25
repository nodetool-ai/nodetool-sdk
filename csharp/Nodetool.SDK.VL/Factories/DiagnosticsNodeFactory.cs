using System.Collections.Immutable;
using VL.Core;
using VL.Core.CompilerServices;
using Nodetool.SDK.VL.Services;
using Nodetool.SDK.VL.Utilities;
using Nodetool.SDK.VL.Factories;
using Nodetool.SDK.Configuration;
using Nodetool.SDK.Execution;

namespace Nodetool.SDK.VL.Factories;

/// <summary>
/// Factory for creating diagnostic and connection VL nodes.
/// </summary>
internal static class DiagnosticsNodeFactory
{
    /// <summary>
    /// Gets a VL node factory that provides the basic diagnostic nodes (Connect, ConnectionStatus).
    /// This factory is intentionally lightweight and does not call the Nodetool API.
    /// </summary>
    public static NodeBuilding.FactoryImpl GetFactory(IVLNodeDescriptionFactory vlSelfFactory)
    {
        VlLog.Debug(
            $"DiagnosticsNodeFactory: resolving for " +
            $"{vlSelfFactory?.GetType().Name ?? "null"}");

        if (vlSelfFactory == null)
            return NodeBuilding.NewFactoryImpl(ImmutableArray<IVLNodeDescription>.Empty);

        var nodeDescriptions = new List<IVLNodeDescription>();
        AddDiagnosticsNodes(vlSelfFactory, nodeDescriptions);

        VlLog.Debug(
            $"DiagnosticsNodeFactory: resolved {nodeDescriptions.Count} descriptions");
        return NodeBuilding.NewFactoryImpl(ImmutableArray.CreateRange(nodeDescriptions));
    }

    /// <summary>
    /// Creates the Connect node description.
    /// </summary>
    public static IVLNodeDescription? CreateConnectNode(IVLNodeDescriptionFactory vlSelfFactory)
    {
        return vlSelfFactory?.NewNodeDescription(
            name: "Connect",
            category: "Nodetool",
            fragmented: false,
            bc =>
            {
                // Input pins
                var baseUrlPin = bc.Pin(
                    "BaseUrl",
                    typeof(string),
                    NodetoolConstants.Defaults.WorkerUrl,
                    "🌐 Server URL",
                    $"WebSocket URL of the NodeTool server (e.g., {NodetoolConstants.Defaults.WorkerUrl})");
                var apiKeyPin = bc.Pin("ApiKey", typeof(string), "",
                    "🔑 API Key", "Optional API key for authentication");
                var autoReconnectPin = bc.Pin("AutoReconnect", typeof(bool), true,
                    "🔄 Auto Reconnect", "Automatically reconnect on connection loss");
                var reconnectTriggerPin = bc.Pin("Reconnect", typeof(bool), false,
                    "⚡ Reconnect", "Trigger to force reconnection");

                var executionTimeoutPin = bc.Pin("ExecutionTimeoutSeconds", typeof(int),
                    NodeToolClientProvider.DefaultExecutionTimeoutSeconds,
                    "Execution timeout",
                    "Default maximum duration of workflow and node runs in seconds. "
                    + $"Clamped to 1-{NodeToolClientProvider.MaximumExecutionTimeoutSeconds}; individual execution nodes can override it.");
                var inlineMediaLimitPin = bc.Pin("InlineMediaLimitBytes", typeof(int),
                    NodeToolClientProvider.DefaultInlineMediaLimitBytes,
                    "Inline media limit",
                    "Media larger than this byte count is uploaded as an asset before execution. Use 0 to upload all binary media.");
                var loadNodesPin = bc.Pin("LoadNodes", typeof(bool), true,
                    "Load individual nodes",
                    "Publish individual NodeTool nodes in the vvvv node browser. Disable this when only workflows are needed.");
                var showAllNodesPin = bc.Pin("ShowAllNodes", typeof(bool), false,
                    "Show all individual nodes",
                    "Include workflow infrastructure, native-vvvv equivalents, hidden nodes, and deprecated nodes. Leave disabled for a curated node menu.");
                var loadWorkflowsPin = bc.Pin("LoadWorkflows", typeof(bool), true,
                    "Load workflows",
                    "Publish NodeTool workflows in the vvvv node browser. Disable this when only individual nodes are needed.");
                var refreshDiscoveryPin = bc.Pin("RefreshDiscovery", typeof(bool), false,
                    "Refresh discovery",
                    "Refresh the enabled node and workflow catalogs without restarting vvvv.");
                var persistencePin = new VlPinDescription(
                    "Persistence",
                    typeof(WorkflowPersistence),
                    WorkflowPersistence.None,
                    "Execution persistence",
                    "None keeps only the live in-memory session and writes no job history; Job persists the run and graph in NodeTool.",
                    isVisible: false);
                var eventDetailPin = new VlPinDescription(
                    "EventDetail",
                    typeof(WorkflowEventDetail),
                    WorkflowEventDetail.Full,
                    "Execution event detail",
                    "Select Full, Outputs, or Terminal events when advertised by the server.",
                    isVisible: false);
                var assetPersistencePin = new VlPinDescription(
                    "AssetPersistence",
                    typeof(WorkflowAssetPersistence),
                    WorkflowAssetPersistence.Temporary,
                    "Asset persistence",
                    "Temporary is the SDK default and disables generated-asset autosave. Auto explicitly enables normal persistent asset behavior.",
                    isVisible: false);

                // Output pins
                var isConnectedPin = bc.Pin("IsConnected", typeof(bool), false,
                    "✅ Connected", "True when connected to the server");
                var statusPin = bc.Pin("Status", typeof(string), "disconnected",
                    "📊 Status", "Current connection status");
                var lastErrorPin = bc.Pin("LastError", typeof(string), "",
                    "❌ Last Error", "Last error message if connection failed");

                return bc.Node(
                    inputs: new IVLPinDescription[] {
                        baseUrlPin, apiKeyPin, autoReconnectPin,
                        reconnectTriggerPin, executionTimeoutPin,
                        inlineMediaLimitPin,
                        loadNodesPin, showAllNodesPin, loadWorkflowsPin,
                        refreshDiscoveryPin,
                        persistencePin, eventDetailPin, assetPersistencePin
                    },
                    outputs: new IVLPinDescription[] { isConnectedPin, statusPin, lastErrorPin },
                    newNode: ibc =>
                    {
                        bool lastReconnectState = false;
                        bool lastRefreshDiscoveryState = false;
                        bool hasConnected = false;
                        string lastUrl = "";
                        string lastApiKey = "";

                        return ibc.Node(
                            inputs: new IVLPin[]
                            {
                                ibc.Input<string>(
                                    val =>
                                    {
                                        // Handle URL changes - only update if value changed
                                        if (!string.IsNullOrEmpty(val) && val != lastUrl)
                                        {
                                            lastUrl = val;
                                            // Update config (do not create client here)
                                            NodeToolClientProvider.Configure(lastUrl, lastApiKey, disposeExistingClient: true);
                                        }
                                    },
                                    NodetoolConstants.Defaults.WorkerUrl),
                                ibc.Input<string>(
                                    val =>
                                    {
                                        // Handle API key changes - store for use with URL
                                        if (val != lastApiKey)
                                        {
                                            lastApiKey = val ?? "";

                                            if (!string.IsNullOrEmpty(lastUrl))
                                                NodeToolClientProvider.Configure(lastUrl, lastApiKey, disposeExistingClient: true);
                                        }
                                    },
                                    ""),
                                ibc.Input<bool>(
                                    NodeToolClientProvider.SetAutoReconnect,
                                    true),
                                ibc.Input<bool>(
                                    val =>
                                    {
                                        // Reconnect trigger
                                        if (val && !lastReconnectState)
                                            _ = NodeToolClientProvider.ReconnectAsync();
                                        lastReconnectState = val;

                                        // Also trigger initial connection if not connected yet
                                        if (!hasConnected && !NodeToolClientProvider.IsConnected)
                                        {
                                            hasConnected = true;
                                            _ = NodeToolClientProvider.ConnectAsync();
                                        }
                                    },
                                    false),
                                ibc.Input<int>(
                                    NodeToolClientProvider.SetExecutionTimeoutSeconds,
                                    NodeToolClientProvider.DefaultExecutionTimeoutSeconds),
                                ibc.Input<int>(
                                    NodeToolClientProvider.SetInlineMediaLimitBytes,
                                    NodeToolClientProvider.DefaultInlineMediaLimitBytes),
                                ibc.Input<bool>(
                                    NodeToolClientProvider.SetLoadNodes,
                                    true),
                                ibc.Input<bool>(
                                    NodeToolClientProvider.SetShowAllNodes,
                                    false),
                                ibc.Input<bool>(
                                    NodeToolClientProvider.SetLoadWorkflows,
                                    true),
                                ibc.Input<bool>(
                                    val =>
                                    {
                                        if (val && !lastRefreshDiscoveryState)
                                            NodeToolClientProvider.RefreshDiscovery();
                                        lastRefreshDiscoveryState = val;
                                    },
                                    false),
                                ibc.Input<WorkflowPersistence>(
                                    NodeToolClientProvider.SetWorkflowPersistence,
                                    WorkflowPersistence.None),
                                ibc.Input<WorkflowEventDetail>(
                                    NodeToolClientProvider.SetWorkflowEventDetail,
                                    WorkflowEventDetail.Full),
                                ibc.Input<WorkflowAssetPersistence>(
                                    NodeToolClientProvider.SetWorkflowAssetPersistence,
                                    WorkflowAssetPersistence.Temporary)
                            },
                            outputs: new IVLPin[]
                            {
                                ibc.Output<bool>(() => NodeToolClientProvider.IsConnected),
                                ibc.Output<string>(() => NodeToolClientProvider.Status),
                                ibc.Output<string>(() => NodeToolClientProvider.LastError ?? "")
                            }
                        );
                    },
                    summary: "Connect to NodeTool server",
                    remarks: "Establishes a WebSocket connection to the NodeTool server. The connection is shared across all NodeTool nodes"
                );
            }
        );
    }

    /// <summary>
    /// Creates the ConnectionStatus node description.
    /// </summary>
    public static IVLNodeDescription? CreateConnectionStatusNode(IVLNodeDescriptionFactory vlSelfFactory)
    {
        return vlSelfFactory?.NewNodeDescription(
            name: "ConnectionStatus",
            category: "Nodetool.Diagnostics",
            fragmented: false,
            bc =>
            {
                var isConnectedPin = bc.Pin("IsConnected", typeof(bool), false,
                    "✅ Connected", "Whether the client is connected");
                var statusPin = bc.Pin("Status", typeof(string), "disconnected",
                    "📊 Status", "Current connection status string");
                var lastErrorPin = bc.Pin("LastError", typeof(string), "",
                    "❌ Last Error", "Last error message if any");

                return bc.Node(
                    inputs: Enumerable.Empty<IVLPinDescription>(),
                    outputs: new IVLPinDescription[] { isConnectedPin, statusPin, lastErrorPin },
                    newNode: ibc => ibc.Node(
                        inputs: Enumerable.Empty<IVLPin>(),
                        outputs: new IVLPin[]
                        {
                            ibc.Output<bool>(() => NodeToolClientProvider.IsConnected),
                            ibc.Output<string>(() => NodeToolClientProvider.Status),
                            ibc.Output<string>(() => NodeToolClientProvider.LastError ?? "")
                        }
                    ),
                    summary: "Get NodeTool connection status",
                    remarks: "Reports the current connection status of the shared NodeTool client"
                );
            }
        );
    }

    /// <summary>
    /// Add all diagnostic nodes to a factory.
    /// </summary>
    public static void AddDiagnosticsNodes(IVLNodeDescriptionFactory? vlSelfFactory, List<IVLNodeDescription> nodeDescriptions)
    {
        if (vlSelfFactory == null)
        {
            VlLog.Error("DiagnosticsNodeFactory: vlSelfFactory is null");
            return;
        }

        // Connect node
        var connectNode = CreateConnectNode(vlSelfFactory);
        if (connectNode != null)
        {
            nodeDescriptions.Add(connectNode);
        }

        // Connection status node
        var statusNode = CreateConnectionStatusNode(vlSelfFactory);
        if (statusNode != null)
        {
            nodeDescriptions.Add(statusNode);
        }

        var assetAsFileNode = AssetNodeFactory.CreateAssetAsFileNode(vlSelfFactory);
        if (assetAsFileNode != null)
        {
            nodeDescriptions.Add(assetAsFileNode);
        }

        var uploadAssetNode = AssetNodeFactory.CreateUploadAssetNode(vlSelfFactory);
        if (uploadAssetNode != null)
        {
            nodeDescriptions.Add(uploadAssetNode);
        }

        var saveAssetNode = AssetNodeFactory.CreateSaveAssetNode(vlSelfFactory);
        if (saveAssetNode != null)
        {
            nodeDescriptions.Add(saveAssetNode);
        }

        var messageNode = MessageNodeFactory.CreateMessageNode(vlSelfFactory);
        if (messageNode != null)
        {
            nodeDescriptions.Add(messageNode);
        }

        nodeDescriptions.AddRange(JsonNodeFactory.CreateNodes(vlSelfFactory));

        var typeCoverageNode = TypeCoverageNodeFactory.CreateNode(vlSelfFactory);
        if (typeCoverageNode != null)
            nodeDescriptions.Add(typeCoverageNode);
    }
}
