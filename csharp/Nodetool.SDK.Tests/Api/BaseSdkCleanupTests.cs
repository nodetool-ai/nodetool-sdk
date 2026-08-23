using System.Net;
using System.Text;
using Nodetool.SDK.Api;
using Nodetool.SDK.Assets;
using Nodetool.SDK.Connection;
using Nodetool.SDK.Configuration;
using Nodetool.SDK.Execution;
using Nodetool.SDK.Types;
using Nodetool.SDK.Types.Assets;
using Nodetool.SDK.WebSocket;

namespace Nodetool.SDK.Tests.Api;

public class BaseSdkCleanupTests
{
    [Fact]
    public void BaseSdk_DoesNotReferenceGeneratedNodeCatalog()
    {
        var references = typeof(NodeToolTypeRegistry).Assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name);

        Assert.DoesNotContain("Nodetool.Types", references);
    }

    [Fact]
    public void HttpApiSurface_DoesNotAdvertiseNonexistentExecutionRoutes()
    {
        var interfaceMethods = typeof(INodetoolClient)
            .GetMethods()
            .Select(method => method.Name);
        var clientMethods = typeof(NodetoolClient)
            .GetMethods()
            .Where(method => method.DeclaringType == typeof(NodetoolClient))
            .Select(method => method.Name);

        Assert.DoesNotContain("ExecuteNodeAsync", interfaceMethods);
        Assert.DoesNotContain("ExecuteWorkflowAsync", interfaceMethods);
        Assert.DoesNotContain("ExecuteNodeAsync", clientMethods);
        Assert.DoesNotContain("ExecuteWorkflowAsync", clientMethods);
    }

    [Fact]
    public void PublicSurface_ExposesSessionInsteadOfRawTransportClients()
    {
        Assert.False(typeof(NodetoolClient).IsVisible);
        Assert.False(typeof(NodeToolConnectionManager).IsVisible);
        Assert.False(typeof(NodeToolClientOptions).IsVisible);
        Assert.False(typeof(NodeToolExecutionClient).IsVisible);
        Assert.False(typeof(MessagePackWebSocketClient).IsVisible);
        Assert.False(typeof(INodeToolWebSocketTransport).IsVisible);

        var publicSessionMembers = typeof(NodeToolConnectionSession)
            .GetMembers()
            .Select(member => member.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain("CurrentClient", publicSessionMembers);
        Assert.DoesNotContain("GetApiClientAsync", publicSessionMembers);
        Assert.DoesNotContain("GetConnectedClientAsync", publicSessionMembers);
        Assert.Null(typeof(NodeToolSessionServices).GetProperty("Api"));

        Assert.Contains("ExecuteWorkflowAsync", publicSessionMembers);
        Assert.Contains("ExecuteGraphAsync", publicSessionMembers);
        Assert.Contains("ExecuteNodeAsync", publicSessionMembers);
        Assert.Contains("CancelJobAsync", publicSessionMembers);
    }

    [Fact]
    public void ExecutionPresets_AreIndependentImmutableValues()
    {
        Assert.Equal(
            new WorkflowExecutionOptions(
                WorkflowPersistence.Job,
                WorkflowEventDetail.Full,
                WorkflowAssetPersistence.Auto),
            WorkflowExecutionOptions.Durable);
        Assert.Equal(
            new WorkflowExecutionOptions(
                WorkflowPersistence.Session,
                WorkflowEventDetail.Outputs,
                WorkflowAssetPersistence.Temporary),
            WorkflowExecutionOptions.Interactive);
        Assert.Equal(
            new WorkflowExecutionOptions(
                WorkflowPersistence.Session,
                WorkflowEventDetail.Terminal,
                WorkflowAssetPersistence.Temporary),
            WorkflowExecutionOptions.Ephemeral);
        Assert.NotSame(
            WorkflowExecutionOptions.Durable,
            WorkflowExecutionOptions.Interactive);
        Assert.NotSame(
            WorkflowExecutionOptions.Interactive,
            WorkflowExecutionOptions.Ephemeral);
    }

    [Fact]
    public void DisposingHttpApiClient_DoesNotDisposeInjectedHttpClient()
    {
        var handler = new TrackingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        var client = new NodetoolClient(
            new Uri("http://localhost:7777"),
            httpClient: httpClient);

        client.Dispose();

        Assert.False(handler.IsDisposed);
    }

    [Fact]
    public async System.Threading.Tasks.Task AssetUploader_UsesCanonicalTypedAssetAndPreservesMimeType()
    {
        var handler = new TrackingHandler(request =>
        {
            var multipart = Assert.IsType<MultipartFormDataContent>(request.Content);
            var file = Assert.Single(multipart);
            Assert.Equal("audio/wav", file.Headers.ContentType?.MediaType);

            const string json = """
                {
                  "id": "audio-1",
                  "name": "sample.wav",
                  "content_type": "audio/wav",
                  "size": 4,
                  "get_url": "http://localhost/assets/audio-1.wav",
                  "created_at": "2026-07-24T00:00:00Z"
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });
        using var httpClient = new HttpClient(handler);
        using var apiClient = new NodetoolClient(
            new Uri("http://localhost:7777"),
            httpClient: httpClient);
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"nodetool-sdk-assets-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var filePath = Path.Combine(directory, "sample.wav");
        await File.WriteAllBytesAsync(filePath, new byte[] { 1, 2, 3, 4 });

        try
        {
            var uploader = new AssetUploader(apiClient);

            var result = await uploader.UploadAssetAsync(filePath, "audio/wav");

            var audio = Assert.IsType<AudioRef>(result);
            Assert.Equal("audio-1", audio.AssetId);
            Assert.Equal("http://localhost/assets/audio-1.wav", audio.Uri);
            Assert.Equal("audio/wav", audio.Metadata?["content_type"]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task AssetUploader_StreamIsReusableAndBytesUseSameTypedContract()
    {
        var uploads = 0;
        var handler = new TrackingHandler(request =>
        {
            uploads++;
            var multipart = Assert.IsType<MultipartFormDataContent>(request.Content);
            var file = Assert.Single(multipart);
            Assert.Equal("image/png", file.Headers.ContentType?.MediaType);
            var json = $$"""
                {
                  "id": "image-{{uploads}}",
                  "name": "sample.png",
                  "content_type": "image/png",
                  "size": 4,
                  "get_url": "http://localhost/assets/image-{{uploads}}.png",
                  "created_at": "2026-07-24T00:00:00Z"
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });
        using var httpClient = new HttpClient(handler);
        using var apiClient = new NodetoolClient(
            new Uri("http://localhost:7777"),
            httpClient: httpClient);
        using var stream = new MemoryStream(new byte[] { 1, 2, 3, 4 });
        var uploader = new AssetUploader(apiClient);

        var streamed = await uploader.UploadAssetAsync(
            "sample.png",
            stream,
            "image/png");
        var buffered = await uploader.UploadAssetAsync(
            "sample.png",
            new byte[] { 5, 6, 7, 8 },
            "image/png");

        Assert.True(stream.CanRead);
        Assert.IsType<ImageRef>(streamed);
        Assert.IsType<ImageRef>(buffered);
        Assert.Equal("image-1", streamed.AssetId);
        Assert.Equal("image-2", buffered.AssetId);
    }

    [Fact]
    public async Task AssetUploaderTemporaryUpload_ReturnsUriWithoutAssetId()
    {
        var handler = new TrackingHandler(request =>
        {
            Assert.Equal(
                "/api/sdk/v1/assets/temporary",
                request.RequestUri?.AbsolutePath);
            const string json = """
                {
                  "version": 1,
                  "uri": "memory://temp/sdk-inputs/image.png",
                  "name": "image.png",
                  "content_type": "image/png",
                  "size": 4,
                  "expires_at": null
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    json,
                    Encoding.UTF8,
                    "application/json")
            };
        });
        using var httpClient = new HttpClient(handler);
        using var apiClient = new NodetoolClient(
            new Uri("http://localhost:7777"),
            httpClient: httpClient);
        var uploader = new AssetUploader(
            apiClient,
            useTemporaryUploads: true);

        var result = await uploader.UploadAssetAsync(
            "image.png",
            new byte[] { 1, 2, 3, 4 },
            "image/png");

        var image = Assert.IsType<ImageRef>(result);
        Assert.Null(image.AssetId);
        Assert.Equal(
            "memory://temp/sdk-inputs/image.png",
            image.Uri);
        Assert.Equal(true, image.Metadata?["temporary"]);
    }

    private sealed class TrackingHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory)
        : HttpMessageHandler
    {
        public bool IsDisposed { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(responseFactory(request));

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
