using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Nodetool.SDK.Configuration;
using Nodetool.SDK.Connection;
using Nodetool.SDK.Diagnostics;
using Nodetool.SDK.Types;
using Nodetool.SDK.WebSocket;

namespace Nodetool.SDK.Execution;

/// <summary>
/// Implementation of the NodeTool execution client using WebSocket communication.
/// Manages connections, session tracking, and message routing.
/// </summary>
internal sealed class NodeToolExecutionClient : INodeToolExecutionClient
{
    private readonly INodeToolWebSocketTransport _webSocketClient;
    private readonly ILogger<NodeToolExecutionClient> _logger;
    private readonly NodeToolClientOptions _options;
    private readonly ConcurrentDictionary<string, ExecutionSession> _sessions;
    private readonly ConcurrentDictionary<string, byte> _recoveryMonitors = new();
    private readonly SemaphoreSlim _connectionSemaphore = new(1, 1);
    private readonly Uri _serverUri;
    private readonly string? _apiKey;
    private string? _resolvedAuthToken;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private int _reconnectLoopActive;
    private volatile bool _disconnectRequested;
    private volatile bool _hasConnectedBefore;
    private volatile bool _autoReconnectEnabled;
    private volatile bool _disposed;

    /// <inheritdoc/>
    public bool IsConnected => _webSocketClient.IsConnected;

    /// <inheritdoc/>
    public string ConnectionStatus { get; private set; } = "disconnected";

    /// <inheritdoc/>
    public string? LastError { get; private set; }

    /// <inheritdoc/>
    public string? ExecutionTargetId { get; private set; }

    internal string? ResolvedAuthToken => _resolvedAuthToken;

    public bool AutoReconnectEnabled
    {
        get => _autoReconnectEnabled;
        set => _autoReconnectEnabled = value;
    }

    /// <inheritdoc/>
    public event Action<string>? ConnectionStatusChanged;

    private static string? NormalizeToken(string? token)
        => string.IsNullOrWhiteSpace(token) ? null : token.Trim();

    /// <summary>
    /// Creates a new NodeTool execution client.
    /// </summary>
    /// <param name="options">Client options (endpoints + auth).</param>
    /// <param name="apiKey">Optional API key for authentication.</param>
    /// <param name="logger">Logger instance.</param>
    public NodeToolExecutionClient(
        NodeToolClientOptions options,
        string? apiKey = null,
        ILogger<NodeToolExecutionClient>? logger = null,
        INodeToolWebSocketTransport? webSocketTransport = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _options.ReadRetryPolicy.Validate();

        // We accept http/https schemes as a convenience (convert to ws/wss),
        // but callers must provide explicit host/port/path in options.
        var wsUri = _options.GetNormalizedWorkerWebSocketUrl();

        // If caller provided a host+port root, we still try the conventional /ws path.
        // (This mirrors current server defaults and keeps samples ergonomic.)
        if (!wsUri.AbsolutePath.EndsWith("/ws", StringComparison.OrdinalIgnoreCase))
        {
            var builder = new UriBuilder(wsUri);
            builder.Path = builder.Path.TrimEnd('/') + "/ws";
            wsUri = builder.Uri;
        }

        _serverUri = wsUri;
        _apiKey = apiKey;
        AutoReconnectEnabled = _options.AutoReconnect;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<NodeToolExecutionClient>.Instance;
        _sessions = new ConcurrentDictionary<string, ExecutionSession>();

        // Create WebSocket client
        _webSocketClient =
            webSocketTransport ??
            new MessagePackWebSocketClient(_logger);

        // Subscribe to WebSocket events
        _webSocketClient.MessageReceived += OnMessageReceived;
        _webSocketClient.ConnectionStatusChanged += OnConnectionStatusChanged;
    }

    /// <inheritdoc/>
    public async Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
    {
        ExecutionTargetId = null;
        await _connectionSemaphore.WaitAsync(cancellationToken);
        try
        {
            _disconnectRequested = false;
            ConnectionStatus = "connecting";
            ConnectionStatusChanged?.Invoke(ConnectionStatus);

            _resolvedAuthToken = NormalizeToken(
                _options.TokenProvider == null
                    ? _options.AuthToken ?? _apiKey
                    : await _options.TokenProvider
                        .GetTokenAsync(cancellationToken)
                        .ConfigureAwait(false));
            var result = await _webSocketClient.ConnectAsync(
                _serverUri,
                _resolvedAuthToken,
                cancellationToken);

            if (result)
            {
                ConnectionStatus = "connected";
                LastError = null;
                var shouldReconnectJobs = _hasConnectedBefore;
                _hasConnectedBefore = true;
                if (shouldReconnectJobs)
                    await ReconnectActiveJobsAsync(cancellationToken);
            }
            else
            {
                ConnectionStatus = "error";
                LastError = "Connection failed";
            }

            ConnectionStatusChanged?.Invoke(ConnectionStatus);
            return result;
        }
        catch (Exception ex)
        {
            var safeError = NodeToolDiagnosticRedactor.RedactText(
                ex.Message,
                _resolvedAuthToken);
            _logger.LogError(
                "Failed to connect to NodeTool server at {Uri}: {Error}",
                NodeToolDiagnosticRedactor.RedactUri(_serverUri),
                safeError);
            ConnectionStatus = "error";
            LastError = safeError;
            ConnectionStatusChanged?.Invoke(ConnectionStatus);
            return false;
        }
        finally
        {
            _connectionSemaphore.Release();
        }
    }

    /// <inheritdoc/>
    public async Task DisconnectAsync()
    {
        _disconnectRequested = true;
        await _connectionSemaphore.WaitAsync();
        try
        {
            await _webSocketClient.DisconnectAsync();
            ConnectionStatus = "disconnected";
            ConnectionStatusChanged?.Invoke(ConnectionStatus);
        }
        finally
        {
            _connectionSemaphore.Release();
        }
    }

    /// <inheritdoc/>
    public Task<IExecutionSession> ExecuteWorkflowAsync(
        string workflowId,
        Dictionary<string, object>? inputs = null,
        CancellationToken cancellationToken = default)
        => ExecuteWorkflowAsync(
            workflowId,
            inputs,
            executionOptions: null,
            cancellationToken);

    /// <inheritdoc/>
    public async Task<IExecutionSession> ExecuteWorkflowAsync(
        string workflowId,
        Dictionary<string, object>? inputs,
        WorkflowExecutionOptions? executionOptions,
        CancellationToken cancellationToken = default)
    {
        // Pre-bind the client-generated job ID before sending. The current worker protocol
        // preserves this ID, so even very fast updates can be routed without a pending-session race.
        var jobId = Guid.NewGuid().ToString();
        var session = CreateSession(jobId, workflowId);

        var command = new WebSocketCommand
        {
            command = "run_job",
            type = "run_job",
            data = new RunJobRequest
            {
                JobId = jobId,
                WorkflowId = workflowId,
                Params = inputs,
                JobType = "workflow",
                ExecutionStrategy = _options.ExecutionStrategy,
                ApiUrl = _options.ApiUrl,
                UserId = _options.UserId ?? "",
                AuthToken = _resolvedAuthToken ?? "",
                ExplicitTypes = _options.ExplicitTypes,
                ExecutionOptions = CreateRunJobExecutionOptions(executionOptions),
            }
        };

        await SendExecutionRequestAsync(command, jobId, session, cancellationToken);

        return session;
    }

    /// <inheritdoc/>
    public async Task<IExecutionSession> ExecuteGraphAsync(
        Graph graph,
        Dictionary<string, object>? inputs = null,
        CancellationToken cancellationToken = default)
    {
        var jobId = Guid.NewGuid().ToString();
        var session = CreateSession(jobId, jobId);

        var command = new WebSocketCommand
        {
            command = "run_job",
            type = "run_job",
            data = new RunJobRequest
            {
                JobId = jobId,
                WorkflowId = jobId,
                Graph = graph,
                Params = inputs,
                JobType = "workflow",
                ExecutionStrategy = _options.ExecutionStrategy,
                ApiUrl = _options.ApiUrl,
                UserId = _options.UserId ?? "",
                AuthToken = _resolvedAuthToken ?? "",
                ExplicitTypes = _options.ExplicitTypes,
            }
        };

        await SendExecutionRequestAsync(command, jobId, session, cancellationToken);

        return session;
    }

    /// <inheritdoc/>
    public async Task<IExecutionSession> ExecuteNodeAsync(
        string nodeType,
        Dictionary<string, object>? inputs = null,
        CancellationToken cancellationToken = default)
        => await ExecuteNodeAsync(
            nodeType,
            inputs,
            executionOptions: null,
            cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public async Task<IExecutionSession> ExecuteNodeAsync(
        string nodeType,
        Dictionary<string, object>? inputs,
        WorkflowExecutionOptions? executionOptions,
        CancellationToken cancellationToken = default)
    {
        // Create a simple graph with just this node
        var nodeId = Guid.NewGuid().ToString();
        var jobId = Guid.NewGuid().ToString();
        var session = CreateSession(jobId, nodeId);
        var graph = new Graph
        {
            nodes = new List<GraphNode>
            {
                new GraphNode
                {
                    id = nodeId,
                    type = nodeType,
                    data = inputs ?? new Dictionary<string, object>()
                }
            },
            edges = new List<GraphEdge>()
        };

        var command = new WebSocketCommand
        {
            command = "run_job",
            type = "run_job",
            data = new RunJobRequest
            {
                JobId = jobId,
                WorkflowId = nodeId,
                Graph = graph,
                JobType = "workflow",
                ExecutionStrategy = _options.ExecutionStrategy,
                ApiUrl = _options.ApiUrl,
                UserId = _options.UserId ?? "",
                AuthToken = _resolvedAuthToken ?? "",
                ExplicitTypes = _options.ExplicitTypes,
                ExecutionOptions =
                    CreateRunJobExecutionOptions(executionOptions),
            }
        };

        await SendExecutionRequestAsync(command, jobId, session, cancellationToken);

        return session;
    }

    /// <summary>
    /// Cancel a running job.
    /// </summary>
    public async Task CancelJobAsync(string jobId, string? workflowId = null, CancellationToken cancellationToken = default)
    {
        var command = new WebSocketCommand
        {
            command = "cancel_job",
            type = "cancel_job",
            data = new CancelJobData { job_id = jobId, workflow_id = workflowId }
        };

        await _webSocketClient.SendMessageAsync(command, cancellationToken);
    }

    private Task StreamInputAsync(
        StreamInputData data,
        CancellationToken cancellationToken)
        => SendLiveExecutionCommandAsync(
            "stream_input",
            data,
            cancellationToken);

    private Task EndInputStreamAsync(
        EndInputStreamData data,
        CancellationToken cancellationToken)
        => SendLiveExecutionCommandAsync(
            "end_input_stream",
            data,
            cancellationToken);

    private Task UpdateNodePropertiesAsync(
        UpdateNodePropertiesData data,
        CancellationToken cancellationToken)
        => SendLiveExecutionCommandAsync(
            "update_node_properties",
            data,
            cancellationToken);

    private async Task SendLiveExecutionCommandAsync(
        string commandName,
        object data,
        CancellationToken cancellationToken)
    {
        var command = new WebSocketCommand
        {
            command = commandName,
            type = commandName,
            data = data
        };
        if (!await _webSocketClient
                .SendMessageAsync(command, cancellationToken)
                .ConfigureAwait(false))
        {
            throw new InvalidOperationException(
                $"Failed to send '{commandName}' for the active execution.");
        }
    }

    internal static WebSocketCommand CreateReconnectCommand(string jobId, string? workflowId)
        => new()
        {
            command = "reconnect_job",
            type = "reconnect_job",
            data = new ReconnectJobData { job_id = jobId, workflow_id = workflowId }
        };

    private async Task ReconnectActiveJobsAsync(CancellationToken cancellationToken)
    {
        foreach (var session in _sessions.Values.Where(session => !session.IsCompleted))
        {
            if (!await _webSocketClient.SendMessageAsync(
                    CreateReconnectCommand(session.JobId, session.WorkflowId),
                    cancellationToken))
            {
                _logger.LogWarning("Failed to reconnect active job {JobId}", session.JobId);
                continue;
            }
            if (_recoveryMonitors.TryAdd(session.JobId, 0))
                _ = MonitorReconnectedJobAsync(session, _lifetimeCts.Token);
        }
    }

    private async Task MonitorReconnectedJobAsync(
        ExecutionSession session,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!session.IsCompleted && IsConnected && !cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
                if (session.IsCompleted || !IsConnected)
                    return;
                await _webSocketClient.SendMessageAsync(
                    CreateReconnectCommand(session.JobId, session.WorkflowId),
                    cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Client disposal or another disconnect ends recovery polling.
        }
        finally
        {
            _recoveryMonitors.TryRemove(session.JobId, out _);
        }
    }

    internal ExecutionSession CreateSession(string jobId, string? workflowId = null)
    {
        var session = new ExecutionSession(jobId, workflowId)
        {
            CancelAction = CancelJobAsync,
            StreamInputAction = StreamInputAsync,
            EndInputStreamAction = EndInputStreamAsync,
            UpdateNodePropertiesAction = UpdateNodePropertiesAsync
        };
        _sessions[jobId] = session;
        return session;
    }

    internal static RunJobExecutionOptions? CreateRunJobExecutionOptions(
        WorkflowExecutionOptions? options)
    {
        if (options is null)
            return null;

        return new RunJobExecutionOptions
        {
            Persistence = options.Persistence switch
            {
                WorkflowPersistence.Session => "session",
                _ => "job"
            },
            EventDetail = options.EventDetail switch
            {
                WorkflowEventDetail.Outputs => "outputs",
                WorkflowEventDetail.Terminal => "terminal",
                _ => "full"
            },
            AssetPersistence = options.AssetPersistence switch
            {
                WorkflowAssetPersistence.Temporary => "temporary",
                _ => "auto"
            }
        };
    }

    private async Task SendExecutionRequestAsync(
        WebSocketCommand command,
        string jobId,
        ExecutionSession session,
        CancellationToken cancellationToken)
    {
        try
        {
            if (await _webSocketClient.SendMessageAsync(command, cancellationToken))
                return;

            _sessions.TryRemove(jobId, out _);
            session.ProcessJobUpdate(new JobUpdate
            {
                job_id = jobId,
                status = "failed",
                error = "Failed to send execution request"
            });
        }
        catch
        {
            _sessions.TryRemove(jobId, out _);
            session.Dispose();
            throw;
        }
    }

    private void OnMessageReceived(object? sender, MessageReceivedEventArgs args)
    {
        try
        {
            RouteExecutionMessage(args.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "Error processing WebSocket message: {Error}",
                NodeToolDiagnosticRedactor.RedactText(
                    ex.Message,
                    _resolvedAuthToken));
        }
    }

    internal void RouteExecutionMessage(object message)
    {
        if (message is Dictionary<string, object?> envelope &&
            envelope.TryGetValue("type", out var type) &&
            string.Equals(
                type as string,
                "sdk_execution_target",
                StringComparison.Ordinal) &&
            envelope.TryGetValue("runner_id", out var runnerId) &&
            runnerId is string id &&
            !string.IsNullOrWhiteSpace(id))
        {
            ExecutionTargetId = id;
            return;
        }

        if (TryHandleProtocolRejection(message))
            return;

        switch (message)
        {
            case JobUpdate jobUpdate:
                if (jobUpdate.job_id != null && _sessions.TryGetValue(jobUpdate.job_id, out var session1))
                {
                    session1.ProcessJobUpdate(jobUpdate);

                    // Clean up completed sessions after a delay
                    if (session1.IsCompleted)
                    {
                        var jobIdToRemove = jobUpdate.job_id;
                        _ = Task.Delay(TimeSpan.FromMinutes(5)).ContinueWith(t =>
                        {
                            _sessions.TryRemove(jobIdToRemove, out var removed);
                        });
                    }
                }
                break;

            case NodeUpdate nodeUpdate:
                // Prefer routing by job_id when available to avoid cross-talk between sessions.
                if (nodeUpdate.job_id != null && _sessions.TryGetValue(nodeUpdate.job_id, out var sessionNode))
                {
                    sessionNode.ProcessNodeUpdate(nodeUpdate);
                }
                else
                {
                    GetOnlyBoundSession()?.ProcessNodeUpdate(nodeUpdate);
                }
                break;

            case NodeProgress nodeProgress:
                if (nodeProgress.job_id != null &&
                    _sessions.TryGetValue(nodeProgress.job_id, out var progressSession))
                {
                    progressSession.ProcessNodeProgress(nodeProgress);
                }
                else
                    GetOnlyBoundSession()?.ProcessNodeProgress(nodeProgress);
                break;

            case ProgressUpdate progressUpdate:
                if (progressUpdate.job_id != null && _sessions.TryGetValue(progressUpdate.job_id, out var session2))
                {
                    session2.ProcessProgressUpdate(progressUpdate);
                }
                break;

            case OutputUpdate outputUpdate:
                if (outputUpdate.job_id != null && _sessions.TryGetValue(outputUpdate.job_id, out var sessionOut))
                {
                    sessionOut.ProcessOutputUpdate(outputUpdate);
                }
                else
                {
                    GetOnlyBoundSession()?.ProcessOutputUpdate(outputUpdate);
                }
                break;

            case ChunkMessage chunk:
                if (chunk.job_id != null &&
                    _sessions.TryGetValue(chunk.job_id, out var streamSession))
                {
                    streamSession.ProcessStreamChunk(chunk);
                }
                break;

            case PreviewUpdate previewUpdate:
                if (previewUpdate.job_id != null && _sessions.TryGetValue(previewUpdate.job_id, out var sessionPreview))
                {
                    sessionPreview.ProcessPreviewUpdate(previewUpdate);
                }
                else
                {
                    GetOnlyBoundSession()?.ProcessPreviewUpdate(previewUpdate);
                }
                break;
        }
    }

    private bool TryHandleProtocolRejection(object message)
    {
        if (message is not Dictionary<string, object?> envelope ||
            !envelope.TryGetValue("error", out var errorValue) ||
            errorValue is not string errorCode ||
            errorCode is not ("invalid_command" or "invalid_frame" or "invalid_message"))
        {
            return false;
        }

        if (envelope.TryGetValue("request_id", out var requestId) &&
            requestId is string { Length: > 0 })
        {
            return false;
        }

        var details = envelope.TryGetValue("details", out var detailsValue)
            ? detailsValue?.ToString()
            : envelope.TryGetValue("message", out var messageValue)
                ? messageValue?.ToString()
                : null;
        var error = string.IsNullOrWhiteSpace(details)
            ? errorCode
            : $"{errorCode}: {details}";
        error = NodeToolDiagnosticRedactor.RedactText(
            error,
            _resolvedAuthToken);
        LastError = error;
        _logger.LogError("NodeTool WebSocket protocol rejection: {Error}", error);

        ExecutionSession? session = null;
        if (envelope.TryGetValue("job_id", out var jobIdValue) &&
            jobIdValue is string jobId)
        {
            _sessions.TryGetValue(jobId, out session);
        }
        session ??= GetOnlyBoundSession();
        session?.ProcessJobUpdate(new JobUpdate
        {
            job_id = session.JobId,
            status = "failed",
            error = error
        });
        return true;
    }

    private ExecutionSession? GetOnlyBoundSession()
    {
        var sessions = _sessions.Values
            .Where(session => !session.IsCompleted)
            .Take(2)
            .ToArray();
        if (sessions.Length == 1)
            return sessions[0];
        if (sessions.Length > 1)
            _logger.LogWarning("Dropped an unscoped execution update while multiple jobs were active");
        return null;
    }

    private void OnConnectionStatusChanged(object? sender, ConnectionStatusEventArgs args)
    {
        ConnectionStatus = args.Status;
        if (args.Status == "error")
        {
            LastError = args.Message;
        }
        ConnectionStatusChanged?.Invoke(args.Status);
        if (args.Status == "disconnected" &&
            AutoReconnectEnabled &&
            !_disconnectRequested &&
            !_disposed &&
            Interlocked.CompareExchange(ref _reconnectLoopActive, 1, 0) == 0)
        {
            _ = RunReconnectLoopAsync();
        }
    }

    private async Task RunReconnectLoopAsync()
    {
        try
        {
            var delay = TimeSpan.FromMilliseconds(500);
            for (var attempt = 1; attempt <= 5 && !_disposed && !_disconnectRequested; attempt++)
            {
                try
                {
                    await Task.Delay(delay, _lifetimeCts.Token);
                    if (_disposed || _disconnectRequested || !AutoReconnectEnabled)
                        return;
                    if (await ConnectAsync(_lifetimeCts.Token))
                        return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        "Reconnect attempt {Attempt} failed: {Error}",
                        attempt,
                        NodeToolDiagnosticRedactor.RedactText(
                            ex.Message,
                            _resolvedAuthToken));
                }
                delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 8000));
            }
        }
        finally
        {
            Interlocked.Exchange(ref _reconnectLoopActive, 0);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;
        _disconnectRequested = true;
        _lifetimeCts.Cancel();
        _webSocketClient.MessageReceived -= OnMessageReceived;
        _webSocketClient.ConnectionStatusChanged -= OnConnectionStatusChanged;
        await _webSocketClient.DisposeAsync().ConfigureAwait(false);

        foreach (var session in _sessions.Values)
            session.Dispose();
        _sessions.Clear();
        _recoveryMonitors.Clear();
        _lifetimeCts.Dispose();
        GC.SuppressFinalize(this);
    }
}
