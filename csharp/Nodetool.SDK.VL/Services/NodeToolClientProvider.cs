using Nodetool.SDK.Api;
using Nodetool.SDK.Api.Models;
using Nodetool.SDK.Assets;
using Nodetool.SDK.Connection;
using Nodetool.SDK.Configuration;
using Nodetool.SDK.Execution;
using Nodetool.SDK.VL.Factories;
using Nodetool.SDK.VL.Utilities;
using VL.Core;

namespace Nodetool.SDK.VL.Services;

/// <summary>
/// Provides a shared NodeTool execution client for VL nodes.
/// This ensures all nodes use the same connection.
/// </summary>
public static class NodeToolClientProvider
{
    public const int DefaultExecutionTimeoutSeconds = 300;
    public const int MaximumExecutionTimeoutSeconds = 86400;
    public const int DefaultInlineMediaLimitBytes =
        MediaInputPreparer.DefaultInlineLimitBytes;
    public const int MaximumInlineMediaLimitBytes = 64 * 1024 * 1024;

    private static readonly object _lock = new();
    private static readonly VlNodeToolHostSettings _processSettings = new();
    private static readonly NodeToolConnectionSession _processConnectionSession =
        new(_processSettings.CreateProfile());
    private static readonly INodeToolExecutionClient _nullClient = new NullNodeToolExecutionClient();

    static NodeToolClientProvider()
    {
        _processConnectionSession.StatusChanged +=
            OnClientStatusChanged;
    }

    private static NodeToolConnectionSession Session
    {
        get
        {
            try
            {
                var hostSession =
                    AppHost.CurrentOrGlobal.Services.GetService(
                        typeof(NodeToolConnectionSession))
                    as NodeToolConnectionSession;
                if (hostSession is { IsDisposed: false })
                    return hostSession;
            }
            catch
            {
                // Unit tests and design-time factory calls may not have a
                // current AppHost. They use the process-wide discovery session.
            }

            return _processConnectionSession;
        }
    }

    private static VlNodeToolHostSettings Settings
    {
        get
        {
            try
            {
                var hostSettings =
                    AppHost.CurrentOrGlobal.Services.GetService(
                        typeof(VlNodeToolHostSettings))
                    as VlNodeToolHostSettings;
                if (hostSettings != null)
                    return hostSettings;
            }
            catch
            {
                // Unit tests and design-time factory calls use process-wide settings.
            }

            return _processSettings;
        }
    }

    /// <summary>
    /// Creates a connection session suitable for AppHost-managed ownership.
    /// </summary>
    internal static NodeToolConnectionSession CreateHostSession(
        VlNodeToolHostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var session = new NodeToolConnectionSession(
            settings.CreateProfile());
        session.StatusChanged += OnClientStatusChanged;
        return session;
    }

    /// <summary>
    /// Applies current Connect-node settings to an AppHost-owned session. The
    /// facade resolves the service from the current AppHost and never owns it.
    /// </summary>
    internal static void UseHostSession(
        NodeToolConnectionSession connectionSession,
        VlNodeToolHostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(connectionSession);
        ArgumentNullException.ThrowIfNull(settings);
        lock (_lock)
        {
            connectionSession.Configure(settings.CreateProfile());
        }
    }

    /// <summary>
    /// Current connection status.
    /// </summary>
    public static string Status =>
        Settings.ConfigurationError is null
            ? Session.Status
            : "error";

    /// <summary>
    /// Last error message if connection failed.
    /// </summary>
    public static string? LastError =>
        Settings.ConfigurationError ??
        Session.LastError ??
        Session.CurrentClient?.LastError;

    /// <summary>
    /// Whether the client is currently connected.
    /// </summary>
    public static bool IsConnected => Session.IsConnected;

    /// <summary>
    /// Current worker URL as configured by the Connect node.
    /// </summary>
    public static string CurrentWorkerUrl => Settings.WorkerUrl;

    /// <summary>
    /// Current API base URL derived from the worker URL (ws/wss → http/https).
    /// Used for workflow/node metadata discovery.
    /// </summary>
    public static Uri? CurrentApiBaseUrl => Settings.ApiBaseUrl;

    /// <summary>
    /// Current auth token / API key configured via the Connect node (if any).
    /// Used for HTTP requests (assets/workflow discovery) and WS payload auth token.
    /// </summary>
    public static string? CurrentAuthToken => Settings.ApiKey;

    /// <summary>
    /// Process-wide API endpoint used by the global vvvv node browser.
    /// Execution sessions remain scoped to their AppHost.
    /// </summary>
    internal static Uri DiscoveryApiBaseUrl =>
        _processSettings.ApiBaseUrl;

    /// <summary>
    /// Process-wide authentication used for node, workflow, and model discovery.
    /// </summary>
    internal static string? DiscoveryAuthToken =>
        _processSettings.ApiKey;

    /// <summary>
    /// Default timeout used by VL execution nodes. Individual nodes can override it.
    /// </summary>
    public static int ExecutionTimeoutSeconds =>
        Settings.ExecutionTimeoutSeconds;

    /// <summary>
    /// Maximum media payload embedded in a run_job frame. Larger values are uploaded first.
    /// </summary>
    public static int InlineMediaLimitBytes =>
        Settings.InlineMediaLimitBytes;

    public static bool LoadNodes => _processSettings.LoadNodes;

    public static bool ShowAllNodes => _processSettings.ShowAllNodes;

    public static bool LoadWorkflows => _processSettings.LoadWorkflows;

    public static WorkflowExecutionOptions ExecutionOptions =>
        Settings.ExecutionOptions;

    public static void SetAutoReconnect(bool enabled)
    {
        Settings.SetAutoReconnect(enabled);
        Session.SetAutoReconnect(enabled);
    }

    public static void SetLoadNodes(bool enabled)
    {
        Settings.SetLoadNodes(enabled);
        _processSettings.SetLoadNodes(enabled);
        NodesFactory.SetEnabled(enabled);
    }

    public static void SetLoadWorkflows(bool enabled)
    {
        Settings.SetLoadWorkflows(enabled);
        _processSettings.SetLoadWorkflows(enabled);
        WorkflowNodeFactory.SetEnabled(enabled);
    }

    public static void SetShowAllNodes(bool enabled)
    {
        Settings.SetShowAllNodes(enabled);
        _processSettings.SetShowAllNodes(enabled);
        NodesFactory.SetShowAllNodes(enabled);
    }

    public static void RefreshDiscovery()
    {
        if (_processSettings.LoadNodes)
            NodesFactory.RequestRefresh();
        if (_processSettings.LoadWorkflows)
            WorkflowNodeFactory.RequestRefresh();
    }

    public static void SetWorkflowPersistence(WorkflowPersistence value)
        => Settings.SetWorkflowPersistence(value);

    public static void SetWorkflowEventDetail(WorkflowEventDetail value)
        => Settings.SetWorkflowEventDetail(value);

    public static void SetWorkflowAssetPersistence(
        WorkflowAssetPersistence value)
        => Settings.SetWorkflowAssetPersistence(value);

    /// <summary>
    /// Runs one generated VL node through the host-owned portable connection
    /// session. Capability negotiation and wire-default handling remain in the
    /// base SDK rather than being duplicated by the VL adapter.
    /// </summary>
    internal static Task<IExecutionSession> ExecuteNodeAsync(
        string nodeType,
        Dictionary<string, object>? inputs,
        CancellationToken cancellationToken = default)
        => Session.ExecuteNodeAsync(
            nodeType,
            inputs,
            Settings.ExecutionOptions,
            cancellationToken);

    internal static async Task<bool> SupportsTemporaryAssetUploadAsync(
        CancellationToken cancellationToken = default)
    {
        if (Settings.ExecutionOptions.AssetPersistence !=
            WorkflowAssetPersistence.Temporary)
        {
            return false;
        }

        var capabilities = await Session
            .GetSdkCapabilitiesAsync(cancellationToken)
            .ConfigureAwait(false);
        return capabilities.Profiles.TryGetValue(
                "temporary_asset_upload",
                out var status) &&
            string.Equals(status, "available", StringComparison.Ordinal);
    }

    /// <summary>
    /// Updates the shared execution timeout without resetting discovery or the connection.
    /// </summary>
    public static void SetExecutionTimeoutSeconds(int timeoutSeconds)
    {
        Settings.SetExecutionTimeoutSeconds(timeoutSeconds);
    }

    /// <summary>
    /// Resolves a per-node timeout. Zero or a negative value inherits the shared default.
    /// </summary>
    public static int ResolveExecutionTimeoutSeconds(int perNodeTimeoutSeconds)
        => perNodeTimeoutSeconds > 0
            ? Math.Clamp(perNodeTimeoutSeconds, 1, MaximumExecutionTimeoutSeconds)
            : Settings.ExecutionTimeoutSeconds;

    public static void SetInlineMediaLimitBytes(int limitBytes)
    {
        Settings.SetInlineMediaLimitBytes(limitBytes);
    }

    /// <summary>
    /// Event raised when connection status changes.
    /// </summary>
    public static event Action<string>? StatusChanged;

    /// <summary>
    /// Get or create the shared execution client.
    /// </summary>
    /// <param name="serverUrl">Server URL (default: ws://127.0.0.1:7777)</param>
    /// <param name="apiKey">Optional API key</param>
    /// <returns>The shared execution client.</returns>
    internal static INodeToolExecutionClient GetClient(string? serverUrl = null, string? apiKey = null)
    {
        lock (_lock)
        {
            var settings = Settings;
            var url = NormalizeServerUrl(
                serverUrl ?? settings.WorkerUrl);
            var key = NormalizeApiKey(
                apiKey ?? settings.ApiKey);

            // If settings changed, dispose current client but DO NOT eagerly create a new one here.
            // This is important for VL: default value injection should never fail node instantiation.
            if (url != settings.WorkerUrl ||
                key != settings.ApiKey)
            {
                Configure(url, key, disposeExistingClient: true);
            }

            return Session.CurrentClient ?? _nullClient;
        }
    }

    /// <summary>
    /// Updates the connection configuration without forcing client creation.
    /// Safe to call during VL default value injection.
    /// </summary>
    public static void Configure(string serverUrl, string? apiKey, bool disposeExistingClient = true)
    {
        lock (_lock)
        {
            var settings = Settings;
            var session = Session;
            var normalizedUrl = NormalizeServerUrl(serverUrl);
            var normalizedApiKey = NormalizeApiKey(apiKey);
            var hostConfigurationChanged =
                !string.Equals(
                    normalizedUrl,
                    settings.WorkerUrl,
                    StringComparison.Ordinal) ||
                !string.Equals(
                    normalizedApiKey,
                    settings.ApiKey,
                    StringComparison.Ordinal);
            var discoveryConfigurationChanged =
                !string.Equals(
                    normalizedUrl,
                    _processSettings.WorkerUrl,
                    StringComparison.Ordinal) ||
                !string.Equals(
                    normalizedApiKey,
                    _processSettings.ApiKey,
                    StringComparison.Ordinal);

            try
            {
                if (hostConfigurationChanged)
                {
                    settings.Configure(
                        normalizedUrl,
                        normalizedApiKey);
                    session.Configure(settings.CreateProfile());
                }

                if (discoveryConfigurationChanged &&
                    !ReferenceEquals(settings, _processSettings))
                {
                    _processSettings.Configure(
                        normalizedUrl,
                        normalizedApiKey);
                    _processConnectionSession.Configure(
                        _processSettings.CreateProfile());
                }
            }
            catch (Exception ex)
            {
                settings.SetConfigurationError(
                    $"Invalid URL: {VlLog.SafeError(ex, normalizedApiKey)}");
                return;
            }

            if (!discoveryConfigurationChanged)
                return;

            VlReadinessLog.Reset();
            VlReadinessLog.MarkRegistered();
            WorkflowNodeFactory.Reset();
            NodesFactory.Reset();
            VlModelCatalogService.Reset();

            StatusChanged?.Invoke(Status);
        }
    }

    /// <summary>
    /// Connect the shared client to the server.
    /// </summary>
    /// <returns>True if connected successfully.</returns>
    public static async Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await Session.GetConnectedClientAsync(
                cancellationToken);
            StatusChanged?.Invoke(Status);
            return true;
        }
        catch (Exception ex)
        {
            var safeError =
                LastError ??
                VlLog.SafeError(ex, CurrentAuthToken);
            VlLog.Error(
                $"connect failed to '{CurrentWorkerUrl}': {safeError}");
            StatusChanged?.Invoke(Status);
            return false;
        }
    }

    /// <summary>
    /// Borrows the HTTP API client owned by the current AppHost connection
    /// session. Callers must not dispose the returned client.
    /// </summary>
    internal static Task<INodetoolClient> GetApiClientAsync(
        CancellationToken cancellationToken = default)
        => Session.GetApiClientAsync(cancellationToken);

    /// <summary>
    /// Borrows the HTTP client for the process-wide node-browser catalog.
    /// </summary>
    internal static Task<INodetoolClient> GetDiscoveryApiClientAsync(
        CancellationToken cancellationToken = default)
        => _processConnectionSession.GetApiClientAsync(cancellationToken);

    internal static Task<SdkCapabilitiesResponse> GetSdkCapabilitiesAsync(
        CancellationToken cancellationToken = default)
        => Session.GetSdkCapabilitiesAsync(cancellationToken);

    /// <summary>
    /// Disconnect the shared client.
    /// </summary>
    public static async Task DisconnectAsync()
    {
        await Session.DisconnectAsync();
        StatusChanged?.Invoke(Status);
    }

    /// <summary>
    /// Reconnect the client (disconnect then connect).
    /// </summary>
    public static async Task<bool> ReconnectAsync(CancellationToken cancellationToken = default)
    {
        await DisconnectAsync();
        var connected = await ConnectAsync(cancellationToken);
        if (connected)
            RefreshDiscovery();
        return connected;
    }

    /// <summary>
    /// Reset the client (dispose and recreate on next GetClient call).
    /// </summary>
    public static void Reset()
    {
        lock (_lock)
        {
            var session = Session;
            session.Reset();
            if (!ReferenceEquals(session, _processConnectionSession))
                _processConnectionSession.Reset();
            VlReadinessLog.Reset();
            VlReadinessLog.MarkRegistered();
            WorkflowNodeFactory.Reset();
            NodesFactory.Reset();
            VlModelCatalogService.Reset();
            StatusChanged?.Invoke(Status);
        }
    }

    private static void OnClientStatusChanged(string status)
    {
        StatusChanged?.Invoke(status);
    }

    private static string NormalizeServerUrl(string serverUrl)
    {
        var value = serverUrl.Trim();
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            return value;

        var builder = new UriBuilder(uri);
        if (builder.Path == "/")
            builder.Path = "";

        var normalized = builder.Uri.AbsoluteUri;
        return string.IsNullOrEmpty(builder.Query) && string.IsNullOrEmpty(builder.Fragment)
            ? normalized.TrimEnd('/')
            : normalized;
    }

    private static string? NormalizeApiKey(string? apiKey)
        => string.IsNullOrWhiteSpace(apiKey) ? null : apiKey;

    private sealed class NullNodeToolExecutionClient : INodeToolExecutionClient
    {
        public bool IsConnected => false;
        public string ConnectionStatus => "disconnected";
        public string? LastError => NodeToolClientProvider.LastError;
        public string? ExecutionTargetId => null;
        public event Action<string>? ConnectionStatusChanged;

        public Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
        {
            ConnectionStatusChanged?.Invoke(ConnectionStatus);
            return Task.FromResult(false);
        }

        public Task DisconnectAsync() => Task.CompletedTask;

        public Task<IExecutionSession> ExecuteWorkflowAsync(string workflowId, Dictionary<string, object>? inputs = null, WorkflowExecutionOptions? executionOptions = null, CancellationToken cancellationToken = default)
            => Task.FromException<IExecutionSession>(new InvalidOperationException("Not connected."));

        public Task<IExecutionSession> ExecuteGraphAsync(
            Nodetool.SDK.Types.Graph graph,
            Dictionary<string, object>? inputs = null,
            WorkflowExecutionOptions? executionOptions = null,
            CancellationToken cancellationToken = default)
            => Task.FromException<IExecutionSession>(
                new InvalidOperationException("Not connected."));

        public Task<IExecutionSession> ExecuteNodeAsync(
            string nodeType,
            Dictionary<string, object>? inputs = null,
            WorkflowExecutionOptions? executionOptions = null,
            CancellationToken cancellationToken = default)
            => Task.FromException<IExecutionSession>(
                new InvalidOperationException("Not connected."));

        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
