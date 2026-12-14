using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;

namespace ObjectWorld.Hosting.Tests;

/// <summary>E1: discovery, manifests, SDK checks, approval, isolation of failures (extensibility spec §6).</summary>
public sealed class ExtensionHostTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "host", Guid.NewGuid().ToString("N"));
    private readonly ExtensionApprovalStore _approvals;

    public ExtensionHostTests()
    {
        Directory.CreateDirectory(_root);
        _approvals = new ExtensionApprovalStore(Path.Combine(_root, "approved.json"), new FakeTimeProvider());
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { } // loaded extension DLLs stay locked
    }

    private string Root(string name = "extensions") => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    /// <summary>Drops a copy of the built test extension into <paramref name="root"/>, optionally editing its manifest.</summary>
    private string Install(string root, string folderName = "test.extension", Action<JsonObject>? editManifest = null)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, folderName)).FullName;
        foreach (var file in Directory.EnumerateFiles(TestExtensionFixture.BuildOutput()))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), overwrite: true);
        if (editManifest is not null)
        {
            var path = Path.Combine(folder, ExtensionManifest.FileName);
            var manifest = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            editManifest(manifest);
            File.WriteAllText(path, manifest.ToJsonString());
        }
        return folder;
    }

    private ExtensionHostOptions Options(params string[] roots) => new() { Roots = roots };

    private ExtensionStartupResult Load(ExtensionHostOptions options) =>
        ExtensionHost.Load([BuiltInTypesExtension.Source], ExtensionHost.Discover(options), _approvals, options);

    private static ExtensionInfo Only(ExtensionStartupResult result) => Assert.Single(result.Extensions);

    [Fact]
    public void NewExtension_AwaitsApproval_AndLoadsNoCode()
    {
        var options = Options(Root());
        Install(options.Roots[0]);

        var discovered = ExtensionHost.Discover(options);
        var result = ExtensionHost.Load([BuiltInTypesExtension.Source], discovered, _approvals, options);

        Assert.Equal(ExtensionState.AwaitingApproval, Only(result).State);
        Assert.Single(ExtensionHost.PendingApproval(discovered, _approvals, options));
        Assert.False(result.Catalog.CreateTypeRegistry().TryGet("test.greeter", out _));
    }

    [Fact]
    public void ApprovedExtension_Loads_AndRegistersItsTypes()
    {
        var options = Options(Root());
        Install(options.Roots[0]);
        var discovered = ExtensionHost.Discover(options).Single();
        _approvals.Approve(discovered.Id, discovered.Manifest!.Version, discovered.Hash!);

        var result = Load(options);

        var info = Only(result);
        Assert.Equal(ExtensionState.Loaded, info.State);
        Assert.Equal(["test.filereader", "test.greeter"], info.RegisteredTypes!.Order());
        Assert.True(result.Catalog.CreateTypeRegistry().TryGet("test.greeter", out _));
        Assert.Contains("ObjectWorld.TestExtension", result.Catalog.ScriptImports);
        Assert.Empty(ExtensionHost.PendingApproval(ExtensionHost.Discover(options), _approvals, options));
    }

    [Fact]
    public void ChangedFiles_RequireApprovalAgain()
    {
        var options = Options(Root());
        var folder = Install(options.Roots[0]);
        var discovered = ExtensionHost.Discover(options).Single();
        _approvals.Approve(discovered.Id, discovered.Manifest!.Version, discovered.Hash!);

        // Any file counts, including dependencies; here a new file is dropped next to the extension.
        File.WriteAllText(Path.Combine(folder, "extra.txt"), "tampered");

        var info = Only(Load(options));
        Assert.Equal(ExtensionState.AwaitingApproval, info.State);
        Assert.Contains("changed", info.Error);
    }

    [Fact]
    public void FolderHash_IsStable_AndCoversEveryFile()
    {
        var folder = Install(Root());
        var first = ExtensionHost.HashFolder(folder);
        Assert.Equal(first, ExtensionHost.HashFolder(folder));
        Assert.StartsWith("sha256:", first);

        var dependency = Path.Combine(folder, "ObjectWorld.TestExtension.Dependency.dll");
        File.AppendAllText(dependency, " ");
        Assert.NotEqual(first, ExtensionHost.HashFolder(folder));
    }

    [Fact]
    public void DisabledExtension_IsSkipped()
    {
        var options = Options(Root());
        Install(options.Roots[0]);
        _approvals.SetDisabled("test.extension", true);

        Assert.Equal(ExtensionState.Disabled, Only(Load(options)).State);
        Assert.Empty(ExtensionHost.PendingApproval(ExtensionHost.Discover(options), _approvals, options));
    }

    [Theory]
    [InlineData("2.0", ExtensionState.IncompatibleSdk)]
    [InlineData("1.10", ExtensionState.IncompatibleSdk)]
    [InlineData("1.0", ExtensionState.AwaitingApproval)]
    [InlineData("1", ExtensionState.AwaitingApproval)]
    public void SdkVersion_IsChecked(string sdk, ExtensionState expected)
    {
        var options = Options(Root());
        Install(options.Roots[0], editManifest: m => m["sdk"] = sdk);

        Assert.Equal(expected, Only(Load(options)).State);
    }

    [Theory]
    [InlineData("id", "NotLowerCase")]
    [InlineData("id", "nodot")]
    [InlineData("assembly", "..\\evil.dll")]
    [InlineData("assembly", "readme.txt")]
    [InlineData("assembly", "Missing.dll")]
    [InlineData("version", null)]
    public void InvalidManifests_AreReported_NotLoaded(string field, string? value)
    {
        var options = Options(Root());
        Install(options.Roots[0], editManifest: m =>
        {
            if (value is null)
                m.Remove(field);
            else
                m[field] = value;
        });

        var info = Only(Load(options));
        Assert.Equal(ExtensionState.InvalidManifest, info.State);
        Assert.NotNull(info.Error);
    }

    [Fact]
    public void FolderWithoutManifest_IsReported()
    {
        var options = Options(Root());
        Directory.CreateDirectory(Path.Combine(options.Roots[0], "random-folder"));

        var info = Only(Load(options));
        Assert.Equal(ExtensionState.InvalidManifest, info.State);
        Assert.Contains("No objectworld-extension.json", info.Error);
    }

    [Fact]
    public void DuplicateIds_FirstRootWins()
    {
        var options = Options(Root("app"), Root("user"));
        Install(options.Roots[0]);
        Install(options.Roots[1]);
        foreach (var d in ExtensionHost.Discover(options))
            _approvals.Approve(d.Id, d.Manifest!.Version, d.Hash!);

        var result = Load(options);

        Assert.Equal(ExtensionState.Loaded, result.Extensions.Single(e => e.Folder.Contains("app")).State);
        Assert.Equal(ExtensionState.Duplicate, result.Extensions.Single(e => e.Folder.Contains("user")).State);
    }

    [Fact]
    public void ManifestTypeMismatch_FailsRegistration()
    {
        var options = Options(Root());
        Install(options.Roots[0], editManifest: m => m["types"] = new JsonArray("test.greeter", "test.filereader", "test.undeclared"));
        var discovered = ExtensionHost.Discover(options).Single();
        _approvals.Approve(discovered.Id, discovered.Manifest!.Version, discovered.Hash!);

        var info = Only(Load(options));
        Assert.Equal(ExtensionState.RegistrationFailed, info.State);
        Assert.Contains("differ from the manifest", info.Error);
    }

    [Fact]
    public void NoExtensions_DiscoversNothing()
    {
        var root = Root();
        Install(root);
        Assert.Empty(ExtensionHost.Discover(new ExtensionHostOptions { Roots = [root], NoExtensions = true }));
    }

    [Fact]
    public void TrustedFolder_LoadsWithoutApproval()
    {
        var root = Root();
        Install(root);
        var options = new ExtensionHostOptions { Roots = [root], TrustedFolders = [root] };

        Assert.Equal(ExtensionState.Loaded, Only(Load(options)).State);
        Assert.Empty(_approvals.Approvals);
    }

    [Fact]
    public void MissingRoots_AreIgnored() =>
        Assert.Empty(Load(Options(Path.Combine(_root, "does-not-exist"))).Extensions);

    [Fact]
    public void ApprovalStore_RoundTrips()
    {
        var path = Path.Combine(_root, "store.json");
        var store = new ExtensionApprovalStore(path);
        store.Approve("a.b", "1.0.0", "sha256:abc");
        store.SetDisabled("c.d", true);

        var reloaded = new ExtensionApprovalStore(path);
        Assert.True(reloaded.IsApproved("a.b", "sha256:abc"));
        Assert.False(reloaded.IsApproved("a.b", "sha256:other"));
        Assert.True(reloaded.IsDisabled("c.d"));
        Assert.Null(reloaded.LoadError);
    }

    [Fact]
    public void CorruptApprovalStore_FailsSafe()
    {
        var path = Path.Combine(_root, "corrupt.json");
        File.WriteAllText(path, "{ not json");

        var store = new ExtensionApprovalStore(path);

        Assert.NotNull(store.LoadError);
        Assert.Empty(store.Approvals);
        store.Approve("a.b", "1.0.0", "sha256:abc"); // recovers by rewriting
        Assert.True(new ExtensionApprovalStore(path).IsApproved("a.b", "sha256:abc"));
    }
}
