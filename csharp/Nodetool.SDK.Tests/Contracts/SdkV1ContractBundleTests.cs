using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Nodetool.SDK.Tests.Contracts;

public sealed class SdkV1ContractBundleTests
{
    [Fact]
    public void PinnedBundle_HasVerifiedFilesAndAggregateDigest()
    {
        var contractLock = SdkV1ContractFixture.Read<ContractLock>(
            "contract.lock.json");
        var index = SdkV1ContractFixture.Read<BundleIndex>(
            "bundle",
            "sdk-v1.bundle.json");

        Assert.Equal(1, contractLock.BundleFormat);
        Assert.Equal(contractLock.BundleFormat, index.BundleFormat);
        Assert.Equal(contractLock.BundleDigest, index.BundleDigest);
        Assert.Equal(contractLock.ProtocolVersion, index.ProtocolVersion);
        Assert.Equal(contractLock.NodetoolCommit, index.Commit);
        Assert.Equal(contractLock.NodetoolRelease, index.Release);
        Assert.False(string.IsNullOrWhiteSpace(contractLock.MinimumServerVersion));
        Assert.Equal(30, index.Files.Count);

        foreach (var entry in index.Files)
        {
            var path = Path.Combine(
                SdkV1ContractFixture.BundleRoot,
                entry.Path.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), $"Missing pinned contract file: {entry.Path}");

            var bytes = File.ReadAllBytes(path);
            Assert.Equal(entry.Size, bytes.LongLength);
            Assert.Equal(
                entry.Sha256,
                Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
        }

        var digestInput = string.Concat(index.Files
            .Select(file => $"{file.Sha256}  {file.Path}\n")
            .Order(StringComparer.Ordinal));
        var digest = Convert
            .ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(digestInput)))
            .ToLowerInvariant();

        Assert.Equal(index.BundleDigest, digest);
    }

    [Fact]
    public void PinnedBundle_ContainsOnlyIndexedContractFiles()
    {
        var index = SdkV1ContractFixture.Read<BundleIndex>(
            "bundle",
            "sdk-v1.bundle.json");
        var indexed = index.Files
            .Select(file => file.Path)
            .Append("sdk-v1.bundle.json")
            .Order(StringComparer.Ordinal)
            .ToArray();
        var actual = Directory
            .EnumerateFiles(SdkV1ContractFixture.BundleRoot, "*", SearchOption.AllDirectories)
            .Select(path => Path
                .GetRelativePath(SdkV1ContractFixture.BundleRoot, path)
                .Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(indexed, actual);
    }

    private sealed record ContractLock(
        [property: JsonPropertyName("bundle_digest")] string BundleDigest,
        [property: JsonPropertyName("bundle_format")] int BundleFormat,
        [property: JsonPropertyName("minimum_server_version")] string MinimumServerVersion,
        [property: JsonPropertyName("nodetool_commit")] string NodetoolCommit,
        [property: JsonPropertyName("nodetool_release")] string? NodetoolRelease,
        [property: JsonPropertyName("protocol_version")] string ProtocolVersion);

    private sealed record BundleIndex(
        [property: JsonPropertyName("bundle_digest")] string BundleDigest,
        [property: JsonPropertyName("bundle_format")] int BundleFormat,
        [property: JsonPropertyName("commit")] string Commit,
        [property: JsonPropertyName("files")] IReadOnlyList<BundleFile> Files,
        [property: JsonPropertyName("protocol_version")] string ProtocolVersion,
        [property: JsonPropertyName("release")] string? Release);

    private sealed record BundleFile(
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("sha256")] string Sha256,
        [property: JsonPropertyName("size")] long Size);
}
