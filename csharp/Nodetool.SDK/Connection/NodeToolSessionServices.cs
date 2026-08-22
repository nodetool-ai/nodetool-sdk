using Nodetool.SDK.Api;
using Nodetool.SDK.Api.Models;
using Nodetool.SDK.Assets;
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
        Api = api;
        _workflowCatalog = workflowCatalog;
        _modelCatalog = modelCatalog;
        ModelDownloads = modelDownloads;
        _apiBaseUrl = apiBaseUrl;
        _authToken = authToken;
        _httpClient = httpClient;
        PersistentAssets = new AssetUploader(api);
        TemporaryAssets = new AssetUploader(api, useTemporaryUploads: true);
    }

    public INodetoolClient Api { get; }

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
        return Api.PreflightWorkflowAsync(request, cancellationToken);
    }

    public IAssetMaterializer CreateAssetMaterializer(
        string? cacheDirectory = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new AssetMaterializer(
            async (assetId, cancellationToken) =>
                await Api.GetAssetAsync(assetId, cancellationToken)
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
