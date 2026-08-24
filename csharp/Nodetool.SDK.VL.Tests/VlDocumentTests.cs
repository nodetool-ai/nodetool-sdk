using NUnit.Framework;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Xml.Linq;
using Nodetool.SDK.VL.Factories;
using VL.TestFramework;

namespace Nodetool.SDK.VL.Tests;

[TestFixture]
[NonParallelizable]
public sealed class VlDocumentTests
{
    private const string SupportedVvvvVersionPrefix = "vvvv_gamma_7.1-";
    private TestEnvironment? _environment;
    private string _repoRoot = null!;
    private string _vvvvDirectory = null!;

    [OneTimeSetUp]
    public void SetUp()
    {
        _repoRoot = FindRepoRoot(TestContext.CurrentContext.TestDirectory);
        var vvvvExe = FindVvvvExecutable();
        _vvvvDirectory = Path.GetDirectoryName(vvvvExe)!;
        var packageDirectory = Path.Combine(_repoRoot, "vvvv");

        AssemblyLoadContext.Default.Resolving += ResolveFromVvvv;
        _environment = TestEnvironmentLoader.Load(
            vvvvExe,
            new[] { packageDirectory },
            preCompilePackages: false);
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        _environment?.Dispose();
        _environment = null;
        AssemblyLoadContext.Default.Resolving -= ResolveFromVvvv;
    }

    [Test]
    public Task PrimaryDocumentCompilesWithoutErrors()
        => CompileDocumentAsync("vvvv/VL.Nodetool.vl");

    [Test]
    public Task HdeDocumentCompilesWithoutErrors()
        => CompileDocumentAsync("vvvv/VL.Nodetool.HDE.vl");

    [Test]
    public void HdeModelManagerUsesTriggeredContextOperation()
    {
        var document = XDocument.Load(Path.Combine(_repoRoot, "vvvv", "VL.Nodetool.HDE.vl"));
        var modelManagerNode = document
            .Descendants()
            .Single(element =>
                element.Name.LocalName == "Node" &&
                element.Elements().Any(reference =>
                    reference.Name.LocalName == "NodeReference" &&
                    reference.Descendants().Any(child =>
                        child.Name.LocalName == "Choice" &&
                        (string?)child.Attribute("Kind") == "ProcessAppFlag" &&
                        (string?)child.Attribute("Name") == "ModelManagerView")));
        var pins = modelManagerNode
            .Elements()
            .Where(element => element.Name.LocalName == "Pin")
            .Select(element => (
                Name: (string?)element.Attribute("Name"),
                Kind: (string?)element.Attribute("Kind")))
            .ToArray();

        Assert.That(pins, Does.Contain(("Context", "InputPin")));
        Assert.That(pins, Does.Contain(("Update", "ApplyPin")));
        Assert.That(pins.Any(pin => pin.Kind == "OutputPin"), Is.False);
        Assert.That(
            modelManagerNode
                .Elements()
                .Single(element =>
                    element.Name.LocalName == "Pin" &&
                    (string?)element.Attribute("Name") == "Update")
                .Attribute("DefaultValue")?.Value,
            Is.EqualTo("True"));
    }

    [Test]
    public Task HelpDocumentCompilesWithoutErrors()
        => CompileDocumentAsync("vvvv/help/Nodetool_Help.vl");

    [Test]
    [Explicit("Requires the local NodeTool server and Test.vl workflow fixtures.")]
    public Task LocalTestDocumentCompilesWithoutErrors()
        => CompileDocumentAsync("Test.vl");

    [Test]
    public async Task LiveDiscoveryReferencesCompileWhenServerIsAvailable()
    {
        using var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        try
        {
            using var response = await client.GetAsync(
                "http://127.0.0.1:7777/api/nodes/metadata?fields=summary");
            if (!response.IsSuccessStatusCode)
                Assert.Ignore("The local NodeTool server is not available.");
            using var workflowsResponse = await client.GetAsync(
                "http://127.0.0.1:7777/api/sdk/v1/workflows?limit=100");
            if (!workflowsResponse.IsSuccessStatusCode)
                Assert.Ignore("The local NodeTool workflow API is not available.");
        }
        catch (HttpRequestException)
        {
            Assert.Ignore("The local NodeTool server is not available.");
        }
        catch (TaskCanceledException)
        {
            Assert.Ignore("The local NodeTool server is not available.");
        }

        var nodeDescription = NodesFactory
            .GetDynamicFactory()
            .NodeDescriptions
            .FirstOrDefault(description => description.Category.StartsWith(
                "Nodetool Nodes.",
                StringComparison.Ordinal));
        Assert.That(
            nodeDescription,
            Is.Not.Null,
            "Live node discovery returned no publishable descriptions.");
        var workflowDescription = WorkflowNodeFactory
            .GetDynamicFactory()
            .NodeDescriptions
            .FirstOrDefault(description => !string.Equals(
                description.Name,
                "WorkflowAPIStatus",
                StringComparison.Ordinal));
        Assert.That(
            workflowDescription,
            Is.Not.Null,
            "Live workflow discovery returned no publishable descriptions.");

        var templatePath = Path.Combine(
            _repoRoot,
            "vvvv-tests",
            "CapitalizeText_Regression.vl");
        var document = XDocument.Load(templatePath);
        var dynamicNode = document.Descendants().Single(element =>
            element.Name.LocalName == "Node" &&
            element.Elements().Any(child =>
                child.Name.LocalName == "NodeReference" &&
                child.Descendants().Any(reference =>
                    reference.Name.LocalName == "Choice" &&
                    (string?)reference.Attribute("Kind") == "ProcessNode")));
        var nodeReference = dynamicNode.Elements().Single(element =>
            element.Name.LocalName == "NodeReference");
        nodeReference.SetAttributeValue(
            "LastCategoryFullName",
            nodeDescription!.Category);
        var categoryReferences = nodeReference.Descendants()
            .Where(element => element.Name.LocalName == "CategoryReference")
            .ToArray();
        var nodeCategoryParts = nodeDescription.Category.Split('.');
        Assert.That(
            categoryReferences.Length,
            Is.EqualTo(nodeCategoryParts.Length));
        for (var index = 0; index < nodeCategoryParts.Length; index++)
            categoryReferences[index].SetAttributeValue(
                "Name",
                nodeCategoryParts[index]);
        nodeReference.Descendants().Single(element =>
                element.Name.LocalName == "Choice" &&
                (string?)element.Attribute("Kind") == "ProcessNode")
            .SetAttributeValue("Name", nodeDescription.Name);
        dynamicNode.Elements()
            .Where(element => element.Name.LocalName == "Pin")
            .Remove();
        var workflowNode = new XElement(dynamicNode);
        workflowNode.SetAttributeValue("Id", "LiveWorkflowDiscoveryNode");
        var workflowReference = workflowNode.Elements().Single(element =>
            element.Name.LocalName == "NodeReference");
        workflowReference.SetAttributeValue(
            "LastCategoryFullName",
            "Nodetool Workflows");
        var workflowCategories = workflowReference.Descendants()
            .Where(element => element.Name.LocalName == "CategoryReference")
            .ToArray();
        workflowCategories[0].SetAttributeValue("Name", "Nodetool Workflows");
        workflowCategories.Skip(1).Remove();
        workflowReference.Descendants().Single(element =>
                element.Name.LocalName == "Choice" &&
                (string?)element.Attribute("Kind") == "ProcessNode")
            .SetAttributeValue("Name", workflowDescription!.Name);
        dynamicNode.AddAfterSelf(workflowNode);

        var generatedPath = Path.Combine(
            _repoRoot,
            "vvvv-tests",
            ".LiveDiscovery_Regression.vl");
        try
        {
            document.Save(generatedPath);
            await _environment!.LoadAndTestAsync(
                generatedPath,
                runEntryPoint: false);
        }
        finally
        {
            File.Delete(generatedPath);
        }

    }

    [Test]
    public async Task PackagedDocumentCompilesFromIsolatedRepository()
    {
        var package = Directory
            .EnumerateFiles(
                Path.Combine(_repoRoot, "vvvv", "deployment", "out"),
                "VL.Nodetool.*.nupkg")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        if (package is null)
        {
            Assert.Ignore(
                "No packed VL.Nodetool package is available. Run " +
                "vvvv/deployment/pack-and-verify.ps1 first.");
            return;
        }

        var isolatedRoot = Path.Combine(
            TestContext.CurrentContext.WorkDirectory,
            ".vl-nodetool-package");
        if (Directory.Exists(isolatedRoot))
            Directory.Delete(isolatedRoot, recursive: true);
        Directory.CreateDirectory(isolatedRoot);
        ZipFile.ExtractToDirectory(package, isolatedRoot);
        var documentPath = Path.Combine(
            isolatedRoot,
            "VL.Nodetool.vl");
        Assert.That(
            File.Exists(documentPath),
            Is.True,
            $"Package document is missing: {documentPath}");
        var hdeDocumentPath = Path.Combine(
            isolatedRoot,
            "VL.Nodetool.HDE.vl");
        Assert.That(
            File.Exists(hdeDocumentPath),
            Is.True,
            "Package HDE document is missing.");
        var document = XDocument.Load(documentPath);
        var factoryLocations = document
            .Descendants()
            .Where(element =>
                element.Name.LocalName == "NodeFactoryDependency")
            .Select(element => (string?)element.Attribute("Location"))
            .Where(location => !string.IsNullOrWhiteSpace(location))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.That(
            factoryLocations,
            Is.EqualTo(new[]
            {
                "Nodetool",
                "Nodetool.Nodes",
                "Nodetool.Workflows"
            }));

        using var environment = TestEnvironmentLoader.Load(
            Path.Combine(_vvvvDirectory, "vvvv.exe"),
            new[] { isolatedRoot },
            preCompilePackages: false);
        await environment.LoadAndTestAsync(
            documentPath,
            runEntryPoint: false);
        await environment.LoadAndTestAsync(
            hdeDocumentPath,
            runEntryPoint: false);

        // Managed assemblies loaded by vvvv remain locked on Windows until
        // this test process exits. The next run removes this fixed directory
        // before extracting the new package, so artifacts do not accumulate.
    }

    private async Task CompileDocumentAsync(string relativePath)
    {
        var documentPath = Path.Combine(
            _repoRoot,
            relativePath.Replace('/', Path.DirectorySeparatorChar));

        Assert.That(File.Exists(documentPath), Is.True, $"Missing VL document: {documentPath}");
        await _environment!.LoadAndTestAsync(documentPath, runEntryPoint: false);
    }

    private static string FindVvvvExecutable()
    {
        var explicitExe = Environment.GetEnvironmentVariable("VVVV_EXE");
        if (IsVvvvExecutable(explicitExe))
            return Path.GetFullPath(explicitExe!);

        var explicitHome = Environment.GetEnvironmentVariable("VVVV_HOME");
        if (!string.IsNullOrWhiteSpace(explicitHome))
        {
            var candidate = Path.Combine(explicitHome, "vvvv.exe");
            if (IsVvvvExecutable(candidate))
                return Path.GetFullPath(candidate);
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var installRoot = Path.Combine(programFiles, "vvvv");
        if (Directory.Exists(installRoot))
        {
            var candidate = Directory
                .EnumerateDirectories(installRoot, $"{SupportedVvvvVersionPrefix}*")
                .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase)
                .Select(path => Path.Combine(path, "vvvv.exe"))
                .FirstOrDefault(IsVvvvExecutable);

            if (candidate is not null)
                return candidate;
        }

        throw new FileNotFoundException(
            "vvvv gamma 7.1 was not found. Set VVVV_EXE to the full vvvv.exe path " +
            "or VVVV_HOME to its installation directory.");
    }

    private static bool IsVvvvExecutable(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        File.Exists(path) &&
        string.Equals(Path.GetFileName(path), "vvvv.exe", StringComparison.OrdinalIgnoreCase);

    private Assembly? ResolveFromVvvv(AssemblyLoadContext context, AssemblyName assemblyName)
    {
        var candidate = Path.Combine(_vvvvDirectory, $"{assemblyName.Name}.dll");
        return File.Exists(candidate)
            ? context.LoadFromAssemblyPath(candidate)
            : null;
    }

    private static string FindRepoRoot(string startDirectory)
    {
        var directory = new DirectoryInfo(startDirectory);
        while (directory is not null)
        {
            var gitMarker = Path.Combine(directory.FullName, ".git");
            if ((Directory.Exists(gitMarker) || File.Exists(gitMarker)) &&
                Directory.Exists(Path.Combine(directory.FullName, "vvvv")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException(
            $"Could not find the nodetool-sdk repository above {startDirectory}.");
    }
}
