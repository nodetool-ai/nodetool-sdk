using Nodetool.SDK.Assets;
using Nodetool.SDK.Values;
using Nodetool.SDK.VL.Utilities;
using VlPath = VL.Lib.IO.Path;

namespace Nodetool.SDK.VL.Services;

internal static class NativeMediaOutputMaterializer
{
    public static async Task<object> MaterializeAsync(
        NodeToolValue value,
        Type expectedType,
        string mediaKind,
        CancellationToken cancellationToken,
        string? cacheDirectory = null)
    {
        if (VlValueConversion.TryGetCollectionElementType(
                expectedType,
                out var elementType))
        {
            var values = value.Kind == NodeToolValueKind.List
                ? value.AsListOrEmpty()
                : [value];
            var tasks = values.Select(item => MaterializeSingleAsync(
                item,
                mediaKind,
                cancellationToken,
                cacheDirectory));
            var paths = await Task.WhenAll(tasks).ConfigureAwait(false);
            return VlValueConversion.CreateCollection(
                expectedType,
                elementType,
                paths.Cast<object?>().ToArray());
        }

        if (value.Kind == NodeToolValueKind.List &&
            value.AsListOrEmpty() is { Count: 1 } singleton)
        {
            value = singleton[0];
        }

        return await MaterializeSingleAsync(
                value,
                mediaKind,
                cancellationToken,
                cacheDirectory)
            .ConfigureAwait(false);
    }

    private static async Task<VlPath> MaterializeSingleAsync(
        NodeToolValue value,
        string mediaKind,
        CancellationToken cancellationToken,
        string? cacheDirectory)
    {
        if (!NodeToolAssetValueParser.TryParse(value, mediaKind, out var asset))
        {
            throw new InvalidOperationException(
                $"The {mediaKind} output is not a valid NodeTool asset value.");
        }

        var result = await AssetFileMaterializer.MaterializeAsync(
                asset,
                forceRefresh: false,
                cancellationToken,
                cacheDirectory)
            .ConfigureAwait(false);
        return new VlPath(result.Path);
    }
}
