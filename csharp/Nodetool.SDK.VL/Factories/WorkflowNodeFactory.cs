using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;
using VL.Core;
using VL.Core.CompilerServices;
using Nodetool.SDK.VL.Models;
using Nodetool.SDK.VL.Services;
using Nodetool.SDK.VL.Nodes;
using Nodetool.SDK.Configuration;
using Microsoft.Extensions.Logging;
using Nodetool.SDK.VL.Utilities;
using System.Security.Cryptography;
using System.Text;

namespace Nodetool.SDK.VL.Factories
{
    /// <summary>
    /// Factory that creates VL node descriptions from Nodetool workflow metadata
    /// </summary>
    internal static class WorkflowNodeFactory
    {
        private sealed record CachedNodeDescription(
            string RevisionKey,
            string InterfaceIdentity,
            string BaseNodeName,
            string NodeName,
            IVLNodeDescriptionFactory Factory,
            WorkflowNodeDescription Description);

        private sealed record WorkflowFetchResult(
            ImmutableList<WorkflowDetail> Workflows,
            string StatusMessage,
            DateTimeOffset? LastSuccessfulRefreshUtc,
            string ServerVersion,
            string InterfaceSource,
            string LastError,
            string DiscoveryTransport);

        private static NodeBuilding.FactoryImpl? _factoryImpl = null;
        private static IVLNodeDescriptionFactory? _factoryOwner;
        private static readonly object _lock = new object();
        private static readonly TimeSpan DiscoveryTimeout = TimeSpan.FromSeconds(30);
        // Existing workflow nodes must be present for the document's first
        // compilation. Dynamic invalidation remains responsible for later
        // rediscovery and interface revisions.
        private static readonly TimeSpan InitialSnapshotGrace =
            DiscoveryTimeout + TimeSpan.FromSeconds(1);
        private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan RefreshDebounce = TimeSpan.FromMilliseconds(250);
        private static readonly ISubject<object> FactoryInvalidated =
            Subject.Synchronize(new Subject<object>());
        private static readonly Lazy<DynamicNodeDescriptionFactory>
            DynamicFactory = new(() =>
            {
                var factory = new DynamicNodeDescriptionFactory(
                    "Nodetool.Workflows",
                    owner => GetFactory(owner).Nodes);
                factory.EnsureInitialized();
                return factory;
            });
        private static CancellationTokenSource _refreshCancellation = new();
        private static Task? _refreshTask;
        private static long _refreshRequestVersion;
        private static bool _forceRefreshRequested;
        private static long _resetGeneration;
        private static bool _hasSuccessfulSnapshot;
        private static bool _factoryWasRequested;
        private static bool _enabled = true;
        private static SynchronizationContext? _synchronizationContext;

        // Cached data from the Nodetool API
        private static ImmutableList<WorkflowDetail> _fetchedWorkflows = ImmutableList<WorkflowDetail>.Empty;
        private static string _apiStatusMessage = "API data not fetched.";
        private static string _processingSummary = "Workflow processing summary not yet available.";
        private static DateTimeOffset? _lastSuccessfulRefreshUtc;
        private static string _serverVersion = "unknown";
        private static string _interfaceSource = "unknown";
        private static string _lastError = "";
        private static readonly Dictionary<string, CachedNodeDescription> _descriptionCache = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, List<CachedNodeDescription>> _descriptionHistory = new(StringComparer.Ordinal);

        // Public getters for status/debugging
        public static string CurrentApiStatusMessage => _apiStatusMessage;
        public static string CurrentProcessingSummary => _processingSummary;

        public static void Configure(
            SynchronizationContext? synchronizationContext)
        {
            lock (_lock)
            {
                _synchronizationContext = synchronizationContext;
            }
        }

        public static void RequestRefresh()
        {
            lock (_lock)
            {
                if (!_enabled)
                    return;
                _apiStatusMessage = _fetchedWorkflows.Count > 0
                    ? "Workflow refresh requested; current nodes remain available."
                    : "Workflow refresh requested.";
                _forceRefreshRequested = true;
                _refreshRequestVersion++;
                if (_factoryWasRequested)
                    StartRefreshLoopLocked();
            }
        }

        public static void SetEnabled(bool enabled)
        {
            lock (_lock)
            {
                if (_enabled == enabled)
                    return;
                _enabled = enabled;
            }

            Reset();
        }

        public static void Reset()
        {
            CancellationTokenSource cancellation;
            lock (_lock)
            {
                var retainedWorkflowCount = _fetchedWorkflows.Count;
                cancellation = _refreshCancellation;
                _refreshCancellation = new CancellationTokenSource();
                _refreshTask = null;
                _refreshRequestVersion = 0;
                // A connection reset may target a restarted server at the same
                // URL. Do not reuse process-wide descriptors from that server.
                _forceRefreshRequested = true;
                _resetGeneration++;
                _hasSuccessfulSnapshot = false;
                _factoryWasRequested = false;
                _factoryImpl = null;
                _factoryOwner = null;
                _lastError = "";
                _apiStatusMessage = retainedWorkflowCount > 0
                    ? $"Connection changed; retaining {retainedWorkflowCount} workflow nodes until discovery refresh completes."
                    : "Connection changed; workflow discovery refresh pending.";
            }

            cancellation.Cancel();
            cancellation.Dispose();
            SignalFactoryInvalidated();
        }

        /// <summary>
        /// Gets the VL node factory, initializing if necessary
        /// </summary>
        public static NodeBuilding.FactoryImpl GetFactory(IVLNodeDescriptionFactory vlSelfFactory)
        {
            if (vlSelfFactory == null)
            {
                VlLog.Error("WorkflowNodeFactory: vlSelfFactory is null");
                return NodeBuilding.NewFactoryImpl(
                    ImmutableArray<IVLNodeDescription>.Empty,
                    FactoryInvalidated);
            }

            Task? initialRefreshTask = null;
            lock (_lock)
            {
                _factoryWasRequested = true;
                EnsureFactoryOwnerLocked(vlSelfFactory);
                if (_factoryImpl != null)
                    return _factoryImpl;
                if (!_enabled)
                {
                    _factoryImpl = NodeBuilding.NewFactoryImpl(
                        ImmutableArray<IVLNodeDescription>.Empty,
                        FactoryInvalidated);
                    return _factoryImpl;
                }

                if (!_hasSuccessfulSnapshot)
                {
                    QueueRefreshLocked();
                    if (_fetchedWorkflows.Count == 0)
                        initialRefreshTask = _refreshTask;
                }
            }

            WaitForInitialSnapshot(initialRefreshTask);

            lock (_lock)
            {
                EnsureFactoryOwnerLocked(vlSelfFactory);
                if (_factoryImpl != null)
                    return _factoryImpl;
                _factoryImpl = BuildFactoryLocked(vlSelfFactory);
                return _factoryImpl;
            }
        }

        private static void WaitForInitialSnapshot(Task? refreshTask)
        {
            if (refreshTask is null)
                return;

            try
            {
                refreshTask.Wait(InitialSnapshotGrace);
            }
            catch (AggregateException ex)
            {
                VlLog.Error(
                    $"WorkflowNodeFactory: initial refresh failed: " +
                    VlLog.SafeError(ex.GetBaseException()));
            }
        }

        private static NodeBuilding.FactoryImpl BuildFactoryLocked(
            IVLNodeDescriptionFactory vlSelfFactory)
        {
            try
            {
                var allDescriptions = new List<IVLNodeDescription>();
                var nodeNames = BuildStableNodeNames(_fetchedWorkflows);
                int successfullyProcessedCount = 0;
                int failedToProcessCount = 0;
                int reusedDescriptionCount = 0;

                foreach (var workflow in _fetchedWorkflows)
                {
                    if (workflow == null)
                    {
                        failedToProcessCount++;
                        continue;
                    }

                    try
                    {
                        var baseNodeName = nodeNames[workflow];
                        var interfaceIdentity =
                            CreateInterfaceIdentityToken(workflow);
                        var vlNodeName = baseNodeName;
                        var revisionKey = CreateDescriptionRevisionKey(workflow);
                        WorkflowNodeDescription workflowNodeDescription;
                        if (_descriptionCache.TryGetValue(workflow.Id, out var cachedDescription) &&
                            ReferenceEquals(cachedDescription.Factory, vlSelfFactory) &&
                            string.Equals(cachedDescription.BaseNodeName, baseNodeName, StringComparison.Ordinal) &&
                            string.Equals(cachedDescription.InterfaceIdentity, interfaceIdentity, StringComparison.Ordinal))
                        {
                            vlNodeName = cachedDescription.NodeName;
                        }
                        else if (cachedDescription != null &&
                                 ReferenceEquals(cachedDescription.Factory, vlSelfFactory))
                        {
                            if (cachedDescription.Description.ActiveInstanceCount > 0)
                            {
                                if (!_descriptionHistory.TryGetValue(
                                        workflow.Id,
                                        out var history))
                                {
                                    history = [];
                                    _descriptionHistory[workflow.Id] = history;
                                }
                                if (!history.Any(item =>
                                        string.Equals(
                                            item.NodeName,
                                            cachedDescription.NodeName,
                                            StringComparison.Ordinal)))
                                {
                                    history.Add(cachedDescription);
                                }
                                vlNodeName = string.Equals(
                                    cachedDescription.BaseNodeName,
                                    baseNodeName,
                                    StringComparison.Ordinal)
                                        ? $"{baseNodeName}__{interfaceIdentity}"
                                        : baseNodeName;
                            }
                        }

                        if (_descriptionHistory.TryGetValue(
                                workflow.Id,
                                out var retainedDescriptions))
                        {
                            allDescriptions.AddRange(retainedDescriptions
                                .Where(item => ReferenceEquals(
                                    item.Factory,
                                    vlSelfFactory))
                                .Select(item => item.Description));
                        }

                        if (cachedDescription != null &&
                            ReferenceEquals(cachedDescription.Factory, vlSelfFactory) &&
                            string.Equals(cachedDescription.NodeName, vlNodeName, StringComparison.Ordinal) &&
                            string.Equals(cachedDescription.RevisionKey, revisionKey, StringComparison.Ordinal))
                        {
                            workflowNodeDescription = cachedDescription.Description;
                            reusedDescriptionCount++;
                        }
                        else
                        {
                            workflowNodeDescription = new WorkflowNodeDescription(
                                workflow,
                                vlNodeName,
                                "Nodetool Workflows",
                                vlSelfFactory,
                                OnDescriptionBecameInactive);
                            _descriptionCache[workflow.Id] = new CachedNodeDescription(
                                revisionKey,
                                interfaceIdentity,
                                baseNodeName,
                                vlNodeName,
                                vlSelfFactory,
                                workflowNodeDescription);
                        }

                        allDescriptions.Add(workflowNodeDescription);
                        successfullyProcessedCount++;
                    }
                    catch (Exception ex)
                    {
                        failedToProcessCount++;
                        VlLog.Error($"WorkflowNodeFactory: error processing workflow '{workflow.Name}': {VlLog.SafeError(ex)}");
                    }
                }

                _processingSummary = $"Processed {successfullyProcessedCount} workflows successfully "
                    + $"(reused descriptions: {reusedDescriptionCount}, failed: {failedToProcessCount}) "
                    + $"from {_fetchedWorkflows.Count} total definitions.";
                var activeWorkflowIds = _fetchedWorkflows
                    .Select(workflow => workflow.Id)
                    .ToHashSet(StringComparer.Ordinal);
                foreach (var removedId in _descriptionCache.Keys
                    .Where(id => !activeWorkflowIds.Contains(id))
                    .ToArray())
                {
                    _descriptionCache.Remove(removedId);
                    _descriptionHistory.Remove(removedId);
                }
                VlLog.Debug(_processingSummary);

                try
                {
                    var statusNode = vlSelfFactory.NewNodeDescription(
                        name: "WorkflowAPIStatus",
                        category: "Nodetool Workflows",
                        fragmented: false,
                        bc =>
                        {
                            var statusPin = bc.Pin("Status", typeof(string));
                            var summaryPin = bc.Pin("ProcessingSummary", typeof(string));
                            var workflowCountPin = bc.Pin("WorkflowCount", typeof(int));
                            var refreshPin = bc.Pin("Refresh", typeof(bool), false,
                                "Refresh workflow discovery",
                                "Request fresh workflow metadata. Current nodes remain available if refresh fails.");
                            var lastRefreshPin = bc.Pin("LastRefreshUtc", typeof(string));
                            var serverVersionPin = bc.Pin("ServerVersion", typeof(string));
                            var interfaceSourcePin = bc.Pin("InterfaceSource", typeof(string));
                            var lastErrorPin = bc.Pin("LastError", typeof(string));

                            return bc.Node(
                                inputs: new IVLPinDescription[] { refreshPin },
                                outputs: new IVLPinDescription[] {
                                    statusPin, summaryPin, workflowCountPin, lastRefreshPin,
                                    serverVersionPin, interfaceSourcePin, lastErrorPin
                                },
                                newNode: ibc =>
                                {
                                    var lastRefreshState = false;
                                    return ibc.Node(
                                        inputs: new IVLPin[] {
                                            ibc.Input<bool>(value =>
                                            {
                                                if (value && !lastRefreshState)
                                                    RequestRefresh();
                                                lastRefreshState = value;
                                            })
                                        },
                                        outputs: new IVLPin[] {
                                            ibc.Output<string>(() => _apiStatusMessage),
                                            ibc.Output<string>(() => _processingSummary),
                                            ibc.Output<int>(() => _fetchedWorkflows.Count),
                                            ibc.Output<string>(() => _lastSuccessfulRefreshUtc?.ToString("O") ?? ""),
                                            ibc.Output<string>(() => _serverVersion),
                                            ibc.Output<string>(() => _interfaceSource),
                                            ibc.Output<string>(() => _lastError)
                                        });
                                });
                        });

                    if (statusNode != null)
                        allDescriptions.Add(statusNode);
                    else
                        VlLog.Error("WorkflowNodeFactory: failed to create WorkflowAPIStatus node");
                }
                catch (Exception ex)
                {
                    VlLog.Error($"WorkflowNodeFactory: error creating WorkflowAPIStatus node: {VlLog.SafeError(ex)}");
                }

                var factory = NodeBuilding.NewFactoryImpl(
                    ImmutableArray.CreateRange(allDescriptions),
                    FactoryInvalidated);
                if (_hasSuccessfulSnapshot)
                    VlReadinessLog.MarkWorkflowFactoryResolved();
                return factory;
            }
            catch (Exception ex)
            {
                VlLog.Error($"WorkflowNodeFactory: factory build failed: {ex.GetType().Name}: {VlLog.SafeError(ex)}");
                return NodeBuilding.NewFactoryImpl(
                    ImmutableArray<IVLNodeDescription>.Empty,
                    FactoryInvalidated);
            }
        }

        private static void EnsureFactoryOwnerLocked(
            IVLNodeDescriptionFactory vlSelfFactory)
        {
            if (ReferenceEquals(_factoryOwner, vlSelfFactory)) return;

            // Descriptions are scoped to the IVLNodeDescriptionFactory that
            // created them. Keep discovery data across host reloads, but
            // rebuild the factory implementation for the current host.
            _factoryOwner = vlSelfFactory;
            _factoryImpl = null;
        }

        public static IVLNodeDescriptionFactory GetDynamicFactory() =>
            DynamicFactory.Value;

        private static void OnDescriptionBecameInactive(
            WorkflowNodeDescription description)
        {
            var changed = false;
            lock (_lock)
            {
                foreach (var entry in _descriptionHistory.ToArray())
                {
                    changed |= entry.Value.RemoveAll(item =>
                        ReferenceEquals(item.Description, description)) > 0;
                    if (entry.Value.Count == 0)
                        _descriptionHistory.Remove(entry.Key);
                }

                if (changed)
                    _factoryImpl = null;
            }

            if (changed)
                SignalFactoryInvalidated();
        }

        private static void QueueRefreshLocked()
        {
            _refreshRequestVersion++;
            StartRefreshLoopLocked();
        }

        private static void StartRefreshLoopLocked()
        {
            if (_refreshTask is { IsCompleted: false })
                return;

            var generation = _resetGeneration;
            var cancellationToken = _refreshCancellation.Token;
            _refreshTask = Task.Run(
                () => RunRefreshLoopAsync(generation, cancellationToken),
                CancellationToken.None);
        }

        private static async Task RunRefreshLoopAsync(
            long generation,
            CancellationToken cancellationToken)
        {
            long processedVersion = 0;
            var consecutiveEmptySnapshots = 0;
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    long requestedVersion;
                    bool forceRefresh;
                    lock (_lock)
                    {
                        if (generation != _resetGeneration)
                            return;

                        requestedVersion = _refreshRequestVersion;
                        if (requestedVersion == processedVersion)
                            return;
                    }

                    await Task.Delay(RefreshDebounce, cancellationToken).ConfigureAwait(false);

                    lock (_lock)
                    {
                        if (generation != _resetGeneration)
                            return;
                        processedVersion = _refreshRequestVersion;
                        forceRefresh = _forceRefreshRequested;
                        _forceRefreshRequested = false;
                    }

                    try
                    {
                        var result = await FetchWorkflowMetadataAsync(
                                forceRefresh,
                                cancellationToken)
                            .ConfigureAwait(false);
                        bool retainForConfirmation;
                        var hadPublishedFactory = false;
                        lock (_lock)
                        {
                            if (generation != _resetGeneration)
                                return;

                            retainForConfirmation = ShouldRetainSnapshotForConfirmation(
                                result.Workflows.Count,
                                consecutiveEmptySnapshots);
                            if (retainForConfirmation)
                            {
                                consecutiveEmptySnapshots++;
                                _apiStatusMessage = _fetchedWorkflows.Count > 0
                                    ? $"Discovery returned an empty workflow snapshot; retaining {_fetchedWorkflows.Count} workflow nodes while confirming."
                                    : "Discovery returned an empty workflow snapshot; confirming before publishing.";
                                _lastError = "Unconfirmed empty workflow discovery snapshot.";
                            }
                            else
                            {
                                hadPublishedFactory = _factoryImpl is not null;
                                consecutiveEmptySnapshots = result.Workflows.Count == 0
                                    ? consecutiveEmptySnapshots + 1
                                    : 0;
                                _fetchedWorkflows = result.Workflows;
                                _apiStatusMessage = result.StatusMessage;
                                _lastSuccessfulRefreshUtc = result.LastSuccessfulRefreshUtc;
                                _serverVersion = result.ServerVersion;
                                _interfaceSource = result.InterfaceSource;
                                _lastError = result.LastError;
                                _hasSuccessfulSnapshot = true;
                                _factoryImpl = null;
                            }
                        }

                        if (retainForConfirmation)
                        {
                            VlLog.Debug(
                                "WorkflowNodeFactory: ignored an unconfirmed empty discovery snapshot; "
                                + "the current factory remains available.");
                            await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
                            lock (_lock)
                            {
                                if (generation != _resetGeneration)
                                    return;
                                if (_refreshRequestVersion == processedVersion)
                                    _refreshRequestVersion++;
                            }
                            continue;
                        }

                        VlReadinessLog.MarkWorkflowDiscovery(
                            result.Workflows.Count,
                            result.DiscoveryTransport);
                        VlLog.Debug(
                            $"WorkflowNodeFactory: {result.StatusMessage} via {result.DiscoveryTransport} "
                            + $"({result.Workflows.Count} workflows)");
                        // If GetFactory published the loading/status snapshot,
                        // ask VL to rebuild it with the completed discovery data.
                        // If discovery won the race, GetFactory reads the new
                        // snapshot directly and no invalidation is needed.
                        if (hadPublishedFactory)
                            SignalFactoryInvalidated();
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        bool retry;
                        lock (_lock)
                        {
                            if (generation != _resetGeneration)
                                return;
                            consecutiveEmptySnapshots = 0;
                            HandleWorkflowApiError(ex);
                            retry = !_hasSuccessfulSnapshot;
                        }

                        if (retry)
                        {
                            await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
                            lock (_lock)
                            {
                                if (generation != _resetGeneration)
                                    return;
                                if (_refreshRequestVersion == processedVersion)
                                    _refreshRequestVersion++;
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Reset/configuration changes cancel the old refresh generation.
            }
            finally
            {
                lock (_lock)
                {
                    if (generation == _resetGeneration)
                    {
                        _refreshTask = null;
                        if (!cancellationToken.IsCancellationRequested &&
                            _refreshRequestVersion != processedVersion)
                        {
                            StartRefreshLoopLocked();
                        }
                    }
                }
            }
        }

        internal static bool ShouldRetainSnapshotForConfirmation(
            int fetchedWorkflowCount,
            int consecutiveEmptySnapshots)
            => fetchedWorkflowCount == 0 && consecutiveEmptySnapshots == 0;

        private static void SignalFactoryInvalidated()
        {
            void Publish()
            {
                try
                {
                    if (DynamicFactory.IsValueCreated)
                        DynamicFactory.Value.Refresh();
                    FactoryInvalidated.OnNext(new object());
                }
                catch (Exception ex)
                {
                    VlLog.Error($"WorkflowNodeFactory: invalidation failed: {VlLog.SafeError(ex)}");
                }
            }

            SynchronizationContext? synchronizationContext;
            lock (_lock)
                synchronizationContext = _synchronizationContext;

            if (synchronizationContext != null)
            {
                try
                {
                    synchronizationContext.Post(_ => Publish(), null);
                    return;
                }
                catch (Exception ex)
                {
                    VlLog.Error($"WorkflowNodeFactory: failed to post invalidation: {VlLog.SafeError(ex)}");
                }
            }

            ThreadPool.QueueUserWorkItem(_ => Publish());
        }

        /// <summary>
        /// Fetches workflow metadata without blocking the VL factory thread.
        /// </summary>
        private static async Task<WorkflowFetchResult> FetchWorkflowMetadataAsync(
            bool forceRefresh,
            CancellationToken cancellationToken)
        {
            var apiBase = NodeToolClientProvider.DiscoveryApiBaseUrl
                .ToString()
                .TrimEnd('/');
            VlLog.Debug($"WorkflowNodeFactory: Target URL: {apiBase}{NodetoolConstants.Endpoints.Workflows}");

            var (metadataService, ownsMetadataService) =
                ResolveMetadataService();

            try
            {
                using var timeout =
                    CancellationTokenSource.CreateLinkedTokenSource(
                        cancellationToken);
                timeout.CancelAfter(DiscoveryTimeout);
                var apiClient = await NodeToolClientProvider
                    .GetDiscoveryApiClientAsync(timeout.Token)
                    .ConfigureAwait(false);
                VlModelCatalogService.RefreshInBackground(
                    forceRefresh,
                    cancellationToken);
                try
                {
                    metadataService.Configure(
                        apiClient,
                        new Uri(apiBase),
                        NodeToolClientProvider.DiscoveryAuthToken);
                }
                catch (ObjectDisposedException)
                    when (!ownsMetadataService)
                {
                    metadataService =
                        new WorkflowMetadataService();
                    ownsMetadataService = true;
                    metadataService.Configure(
                        apiClient,
                        new Uri(apiBase),
                        NodeToolClientProvider.DiscoveryAuthToken);
                }

                List<WorkflowDetail> workflows;
                try
                {
                    workflows = await metadataService
                        .FetchWorkflowMetadataAsync(
                            timeout.Token,
                            forceRefresh)
                        .ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                    when (!ownsMetadataService)
                {
                    metadataService =
                        new WorkflowMetadataService();
                    ownsMetadataService = true;
                    metadataService.Configure(
                        apiClient,
                        new Uri(apiBase),
                        NodeToolClientProvider.DiscoveryAuthToken);
                    workflows = await metadataService
                        .FetchWorkflowMetadataAsync(
                            timeout.Token,
                            forceRefresh)
                        .ConfigureAwait(false);
                }
                return new WorkflowFetchResult(
                    workflows?.ToImmutableList() ??
                    ImmutableList<WorkflowDetail>.Empty,
                    metadataService.StatusMessage,
                    metadataService.LastSuccessfulRefreshUtc,
                    metadataService.ServerVersion,
                    metadataService.InterfaceSource,
                    metadataService.LastError ?? "",
                    metadataService.DiscoveryTransport);
            }
            finally
            {
                if (ownsMetadataService)
                    metadataService.Dispose();
            }
        }

        private static (
            WorkflowMetadataService Service,
            bool OwnsService) ResolveMetadataService()
        {
            try
            {
                var service =
                    AppHost.CurrentOrGlobal.Services.GetService(
                        typeof(WorkflowMetadataService))
                    as WorkflowMetadataService;
                if (service is { IsDisposed: false })
                    return (service, false);
            }
            catch
            {
                // A design-time factory refresh can run without an AppHost.
            }

            return (new WorkflowMetadataService(), true);
        }

        /// <summary>
        /// Handle workflow API errors with detailed logging and user guidance
        /// </summary>
        private static void HandleWorkflowApiError(Exception ex)
        {
            var hasStaleWorkflows = _fetchedWorkflows.Count > 0;
            string errorCategory = "Unknown";
            string userGuidance = "";
            _lastError = VlLog.SafeError(ex);

            // Categorize the error and provide specific guidance
            switch (ex)
            {
                case HttpRequestException httpEx:
                    errorCategory = "HTTP Request Failed";
                    _apiStatusMessage = $"🔌 Workflow API Connection Error: Cannot reach Nodetool API";
                    userGuidance = GetWorkflowNetworkErrorGuidance();
                    break;

                case OperationCanceledException:
                    errorCategory = "Request Timeout";
                    _apiStatusMessage = $"⏱️ Workflow API Timeout: Nodetool API did not respond in time";
                    userGuidance = GetWorkflowTimeoutErrorGuidance();
                    break;

                case System.Net.Sockets.SocketException:
                    errorCategory = "Network Connection Failed";
                    _apiStatusMessage = $"🔌 Workflow Network Error: Cannot establish connection to Nodetool API";
                    userGuidance = GetWorkflowNetworkErrorGuidance();
                    break;

                case System.Net.WebException webEx:
                    errorCategory = "Web Request Failed";
                    _apiStatusMessage = $"🌐 Workflow Web Error: {VlLog.SafeError(webEx)}";
                    userGuidance = GetWorkflowNetworkErrorGuidance();
                    break;

                default:
                    errorCategory = "Workflow API Error";
                    _apiStatusMessage = $"❌ Workflow Fetch Error: {VlLog.SafeError(ex)}";
                    userGuidance = "Check the console output for detailed error information.";
                    break;
            }

            if (hasStaleWorkflows)
                _apiStatusMessage = $"Stale workflow nodes retained. {_apiStatusMessage}";

            // Log comprehensive error information
            // Keep default startup logs concise; show full troubleshooting only in verbose mode.
            VlReadinessLog.ReportError(
                "workflow discovery",
                $"{errorCategory}: {_apiStatusMessage}");

            if (VlLog.Verbose)
            {
                VlLog.Debug("");
                VlLog.Debug("================= NODETOOL WORKFLOW API ERROR =================");
                VlLog.Debug("🚨 WORKFLOW NODES CANNOT BE CREATED - API UNREACHABLE");
                VlLog.Debug("");
                VlLog.Debug($"Error Category: {errorCategory}");
                VlLog.Debug($"Status: {_apiStatusMessage}");
                VlLog.Debug("");
                VlLog.Debug("📋 USER ACTION REQUIRED:");
                VlLog.Debug(userGuidance);
                VlLog.Debug("");
                VlLog.Debug("🔧 Technical Details:");
                VlLog.Debug($"   Error Type: {ex.GetType().Name}");
                VlLog.Debug($"   Message: {VlLog.SafeError(ex)}");
                if (ex.InnerException != null)
                {
                    VlLog.Debug($"   Inner Error: {ex.InnerException.GetType().Name}: {VlLog.SafeError(ex.InnerException)}");
                }
                VlLog.Debug("");
                VlLog.Debug("🔍 Troubleshooting Steps:");
                VlLog.Debug("   1. Verify Nodetool server is running");
                VlLog.Debug("   2. Check workflow API endpoint accessibility");
                VlLog.Debug("   3. Verify workflow metadata service configuration");
                VlLog.Debug("   4. Check firewall/network settings");
                VlLog.Debug("   5. Verify Nodetool server health");
                VlLog.Debug("=================================================================");
                VlLog.Debug("");
            }
        }

        /// <summary>
        /// Get user guidance for workflow network-related errors
        /// </summary>
        private static string GetWorkflowNetworkErrorGuidance()
        {
            return @"1. Ensure Nodetool server is running and accessible
   2. Verify the workflow API endpoints are working
   3. Check your network connection and firewall settings
   4. Try accessing workflow API endpoints directly
   5. Confirm Nodetool server workflow service is healthy";
        }

        /// <summary>
        /// Get user guidance for workflow timeout errors
        /// </summary>
        private static string GetWorkflowTimeoutErrorGuidance()
        {
            return @"1. Check if Nodetool server workflow service is responding slowly
   2. Verify server resources (CPU, memory) are sufficient
   3. Check network latency to the server
   4. Verify workflow database/storage is accessible
   5. Restart Nodetool server if workflow service appears hung";
        }

        /// <summary>
        /// Generates a unique VL-compatible workflow name
        /// </summary>
        private static IReadOnlyDictionary<WorkflowDetail, string> BuildStableNodeNames(
            IEnumerable<WorkflowDetail> workflows)
        {
            var result = new Dictionary<WorkflowDetail, string>();
            var groups = workflows
                .Where(workflow => workflow != null)
                .GroupBy(GetBaseNodeName, StringComparer.Ordinal);

            foreach (var group in groups)
            {
                var items = group.ToArray();
                if (items.Length == 1)
                {
                    result[items[0]] = group.Key;
                    continue;
                }

                var idTokens = items.ToDictionary(
                    workflow => workflow,
                    workflow => GetStableIdToken(workflow.Id));
                if (idTokens.Values.Distinct(StringComparer.Ordinal).Count() != items.Length)
                {
                    throw new InvalidOperationException(
                        $"Duplicate workflow IDs found for node name '{group.Key}'.");
                }

                foreach (var workflow in items)
                {
                    var token = idTokens[workflow];
                    var prefixLength = Math.Min(8, token.Length);
                    while (prefixLength < token.Length && items.Any(other =>
                        !ReferenceEquals(other, workflow) &&
                        idTokens[other].StartsWith(token[..prefixLength], StringComparison.Ordinal)))
                    {
                        prefixLength++;
                    }

                    result[workflow] = $"{group.Key}_{token[..prefixLength]}";
                }
            }

            // Also handle the rare case where a generated duplicate name collides with
            // another workflow's literal display name. Full ID tokens keep this pass
            // deterministic and independent of discovery order.
            foreach (var collision in result
                .GroupBy(entry => entry.Value, StringComparer.Ordinal)
                .Where(group => group.Count() > 1))
            {
                foreach (var entry in collision)
                    result[entry.Key] = $"{GetBaseNodeName(entry.Key)}_{GetStableIdToken(entry.Key.Id)}";
            }

            if (result.Values.Distinct(StringComparer.Ordinal).Count() != result.Count)
                throw new InvalidOperationException("Workflow IDs and names do not produce unique VL node identities.");

            return result;
        }

        internal static string CreateInterfaceIdentityToken(
            WorkflowDetail workflow)
        {
            ArgumentNullException.ThrowIfNull(workflow);
            var descriptor = workflow.Descriptor;
            var identity = descriptor.InterfaceEtag;
            if (string.IsNullOrWhiteSpace(identity))
            {
                identity = string.Join("|",
                    descriptor.InterfaceVersion,
                    string.Join(";", descriptor.Inputs.Select(pin =>
                        $"in:{pin.Name}:{DescribeType(pin.Type)}:{pin.Required}")),
                    string.Join(";", descriptor.Outputs.Select(pin =>
                        $"out:{pin.Name}:{DescribeType(pin.Type)}:{pin.Stream}:{pin.StreamKind}")));
            }

            // The adapter ABI participates in the identity. Bump it whenever
            // an existing NodeTool type maps to a different VL pin type.
            var bytes = SHA256.HashData(
                Encoding.UTF8.GetBytes($"vl-media-path-v2|{identity}"));
            return Convert.ToHexString(bytes).ToLowerInvariant()[..8];
        }

        private static string DescribeType(
            Nodetool.SDK.Workflows.WorkflowTypeDescriptor type)
            => $"{type.Type}:{type.TypeName}:{type.Optional}:" +
               $"[{string.Join(",", type.TypeArguments.Select(DescribeType))}]";

        private static string CreateDescriptionRevisionKey(WorkflowDetail workflow)
            => string.Join("|",
                workflow.WorkflowRevision,
                workflow.RegistryRevision?.ToString() ?? "unknown",
                workflow.Descriptor.InterfaceEtag ?? "no-etag");

        private static string GetBaseNodeName(WorkflowDetail workflow)
        {
            var baseName = SanitizeNodeName(
                !string.IsNullOrWhiteSpace(workflow.Name)
                    ? workflow.Name
                    : "UnknownWorkflow");
            return string.IsNullOrWhiteSpace(baseName) ? "UnknownWorkflow" : baseName;
        }

        private static string GetStableIdToken(string workflowId)
        {
            var token = new string((workflowId ?? string.Empty)
                .Where(char.IsLetterOrDigit)
                .Select(char.ToLowerInvariant)
                .ToArray());
            if (token.Length == 0)
                throw new InvalidOperationException("A workflow ID is required to disambiguate duplicate node names.");
            return token;
        }

        /// <summary>
        /// Sanitizes a node name to be VL-compatible
        /// </summary>
        private static string SanitizeNodeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return string.Empty;

            var chars = name.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '_')
                {
                    chars[i] = '_';
                }
            }

            var result = new string(chars);

            // Remove multiple consecutive underscores
            while (result.Contains("__"))
            {
                result = result.Replace("__", "_");
            }

            return result.Trim('_');
        }

        private static string BuildWorkflowOutputRemarks(dynamic property)
        {
            var parts = new List<string>();

            if (property.Type != null)
                parts.Add($"Type: {property.Type}");

            parts.Add("Workflow output");

            return string.Join(" | ", parts);
        }

        private static object GetDefaultValueForType(string? type)
        {
            return type?.ToLowerInvariant() switch
            {
                "string" or "str" => "",
                "int" or "integer" => 0,
                "float" or "number" => 0.0f,
                "bool" or "boolean" => false,
                _ => ""
            };
        }
    }
}
