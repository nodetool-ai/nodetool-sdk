using System.Security.Cryptography;
using System.Text;
using Nodetool.SDK.Api.Models;
using Nodetool.SDK.Models;
using Nodetool.SDK.VL.Utilities;

namespace Nodetool.SDK.VL.Services;

internal static class VlModelCatalogService
{
    private static readonly SemaphoreSlim RefreshLock = new(1, 1);
    private static ModelCatalog? _catalog;
    private static string? _cacheScope;
    private static long _generation;

    public static async Task<ModelCatalogSnapshot> RefreshAsync(
        bool force,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            await RefreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var generation = Volatile.Read(ref _generation);
                var client = await NodeToolClientProvider
                    .GetDiscoveryApiClientAsync(cancellationToken)
                    .ConfigureAwait(false);
                var scope = CreateCurrentCacheScope();
                if (_catalog == null ||
                    !string.Equals(_cacheScope, scope, StringComparison.Ordinal))
                {
                    _catalog?.Dispose();
                    _catalog = new ModelCatalog(client, scope);
                    _cacheScope = scope;
                    force = true;
                }
                var catalog = _catalog;

                ModelCatalogSnapshot snapshot;
                try
                {
                    snapshot = await catalog
                        .RefreshAsync(force, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                    when (!cancellationToken.IsCancellationRequested)
                {
                    VlLog.Debug("model catalog refresh timed out; retaining current pin mapping");
                    return catalog.Snapshot;
                }

                // Connection reset can replace the catalog while an old HTTP
                // request is in flight. Retry under the new scope instead of
                // publishing the old principal's models into dynamic enums.
                if (generation != Volatile.Read(ref _generation))
                    continue;

                if (snapshot.LastSuccessfulRefreshUtc.HasValue)
                    DynamicModelEnumFactory.UpdateCatalog(snapshot);
                else if (!string.IsNullOrWhiteSpace(snapshot.LastError))
                    VlLog.Debug($"model catalog unavailable: {snapshot.LastError}");
                return snapshot;
            }
            finally
            {
                RefreshLock.Release();
            }
        }
    }

    /// <summary>
    /// Refreshes model-backed dynamic enums without delaying node or workflow
    /// discovery. The model catalog is optional for publishing those factories.
    /// </summary>
    public static void RefreshInBackground(
        bool force,
        CancellationToken cancellationToken)
        => _ = RefreshInBackgroundAsync(force, cancellationToken);

    private static async Task RefreshInBackgroundAsync(
        bool force,
        CancellationToken cancellationToken)
    {
        try
        {
            // This is deliberately asynchronous relative to discovery. Large
            // installations can require many catalog pages, so an arbitrary
            // whole-refresh deadline would repeatedly discard valid progress.
            // Per-request HTTP timeouts and the AppHost cancellation token still
            // bound stalled or obsolete work.
            await RefreshAsync(force, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (!cancellationToken.IsCancellationRequested)
                VlLog.Debug("model catalog request timed out; retaining current pin mapping");
        }
        catch (Exception ex)
        {
            VlLog.Debug(
                $"model catalog refresh skipped: {VlLog.SafeError(ex)}");
        }
    }

    public static void Reset()
    {
        Interlocked.Increment(ref _generation);
        _catalog?.Dispose();
        _catalog = null;
        _cacheScope = null;
        DynamicModelEnumFactory.ResetCatalog();
    }

    internal static string CreateCurrentCacheScope()
        => CreateCacheScope(
            NodeToolClientProvider.DiscoveryApiBaseUrl,
            NodeToolClientProvider.DiscoveryAuthToken,
            SdkModelScopes.Local);

    internal static string CreateCacheScope(
        Uri? endpoint,
        string? authToken,
        string modelScope)
    {
        var principal = string.IsNullOrWhiteSpace(authToken)
            ? "anonymous"
            : Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(authToken)));
        return $"{endpoint?.AbsoluteUri ?? ""}|{principal}|{modelScope}";
    }
}
