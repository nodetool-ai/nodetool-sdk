using Nodetool.SDK.Api;
using Nodetool.SDK.Api.Models;
using Nodetool.SDK.Assets;
using Nodetool.SDK.Diagnostics;
using Nodetool.SDK.Models;
using Nodetool.SDK.Workflows;

namespace Nodetool.SDK.Connection;

/// <summary>
/// Connection-scoped discovery, model, and asset services created by a
/// <see cref="NodeToolConnectionSession"/>. The low-level API remains
/// available for advanced operations.
/// </summary>
public sealed class NodeToolSessionServices : IDisposable
{
    private readonly WorkflowCatalog _workflowCatalog;
    private readonly ModelCatalog _modelCatalog;
    private readonly Uri _apiBaseUrl;
    private readonly string? _authToken;
    private readonly HttpClient? _httpClient;
    private readonly INodetoolClient _api;
    private bool _disposed;

    internal NodeToolSessionServices(
        INodetoolClient api,
        WorkflowCatalog workflowCatalog,
        ModelCatalog modelCatalog,
        ModelDownloadService modelDownloads,
        Uri apiBaseUrl,
        string? authToken,
        HttpClient? httpClient)
    {
        _api = api;
        _workflowCatalog = workflowCatalog;
        _modelCatalog = modelCatalog;
        ModelDownloads = modelDownloads;
        _apiBaseUrl = apiBaseUrl;
        _authToken = authToken;
        _httpClient = httpClient;
        PersistentAssets = new AssetUploader(api);
        TemporaryAssets = new AssetUploader(api, useTemporaryUploads: true);
    }

    public IWorkflowCatalog Workflows => _workflowCatalog;

    public IModelCatalog Models => _modelCatalog;

    public IModelDownloadService ModelDownloads { get; }

    public IAssetUploader PersistentAssets { get; }

    public IAssetUploader TemporaryAssets { get; }

    public Task<SdkPreflightResponse> PreflightWorkflowAsync(
        SdkPreflightRequest request,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _api.PreflightWorkflowAsync(request, cancellationToken);
    }

    public Task<HealthResponse> GetHealthAsync(
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _api.GetHealthAsync(cancellationToken);
    }

    public Task<List<NodeMetadataResponse>> GetNodeTypesAsync(
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _api.GetNodeTypesAsync(cancellationToken);
    }

    public Task<NodeTypeInventoryResponse> GetNodeTypeInventoryAsync(
        int cursor = 0,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _api.GetNodeTypeInventoryAsync(cursor, limit, cancellationToken);
    }

    public Task<NodeToolTypeCoverageReport> GetNodeTypeCoverageAsync(
        Func<string, Type?>? structuredTypeResolver = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return NodeToolTypeCoverage.FetchAsync(
            _api,
            structuredTypeResolver,
            cancellationToken);
    }

    public Task<WorkflowResponse> GetWorkflowAsync(
        string workflowId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _api.GetWorkflowAsync(workflowId, cancellationToken);
    }

    public Task<AssetResponse> GetAssetAsync(
        string assetId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _api.GetAssetAsync(assetId, cancellationToken);
    }

    public Task<Stream> DownloadAssetAsync(
        string assetId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _api.DownloadAssetAsync(assetId, cancellationToken);
    }

    public Task<JobResponse> GetJobAsync(
        string jobId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _api.GetJobAsync(jobId, cancellationToken);
    }

    public Task CancelJobAsync(
        string jobId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _api.CancelJobAsync(jobId, cancellationToken);
    }

    public IAssetMaterializer CreateAssetMaterializer(
        string? cacheDirectory = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new AssetMaterializer(
            async (assetId, cancellationToken) =>
                await _api.GetAssetAsync(assetId, cancellationToken)
                    .ConfigureAwait(false),
            _apiBaseUrl,
            _authToken,
            _httpClient,
            cacheDirectory);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _workflowCatalog.Dispose();
        _modelCatalog.Dispose();
    }
}
