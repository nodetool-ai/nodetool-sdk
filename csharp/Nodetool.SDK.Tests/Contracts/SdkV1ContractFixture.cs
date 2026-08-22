using System.Text.Json;

namespace Nodetool.SDK.Tests.Contracts;

internal static class SdkV1ContractFixture
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static string Root { get; } = FindContractRoot();

    public static string BundleRoot => Path.Combine(Root, "bundle");

    public static T Read<T>(params string[] relativePath)
    {
        var path = relativePath.Aggregate(Root, Path.Combine);
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"Contract JSON is empty: {path}");
    }

    public static JsonDocument ReadDocument(params string[] relativePath)
    {
        var path = relativePath.Aggregate(Root, Path.Combine);
        return JsonDocument.Parse(File.ReadAllText(path));
    }

    private static string FindContractRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            var candidate = Path.Combine(
                directory.FullName,
                "contracts",
                "sdk-v1");
            if (File.Exists(Path.Combine(candidate, "contract.lock.json")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException(
            "Could not find contracts/sdk-v1/contract.lock.json from the test output directory.");
    }
}
