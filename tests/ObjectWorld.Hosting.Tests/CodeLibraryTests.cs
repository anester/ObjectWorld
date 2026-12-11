using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Time.Testing;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 13.7: a class library installed like an extension, with no entry class.</summary>
public sealed class CodeLibraryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "library", Guid.NewGuid().ToString("N"));
    private readonly ExtensionApprovalStore _approvals;

    public CodeLibraryTests()
    {
        Directory.CreateDirectory(_root);
        _approvals = new ExtensionApprovalStore(Path.Combine(_root, "approved.json"), new FakeTimeProvider());
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { } // loaded DLLs stay locked
    }

    /// <summary>Builds a small library with Roslyn and installs it under the extensions root.</summary>
    private string Install(Action<JsonObject>? editManifest = null)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "extensions", "me.textutils")).FullName;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Runtime.dll" or "System.Private.CoreLib.dll" or "System.Linq.dll" or "System.Collections.dll")
            .Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("TextUtils",
            [CSharpSyntaxTree.ParseText("namespace Me.TextUtils { public static class Text { public static string Shout(string s) => s.ToUpperInvariant() + \"!\"; public const int Version = 3; } }")],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.True(compilation.Emit(Path.Combine(folder, "TextUtils.dll")).Success);
        var manifest = new JsonObject
        {
            ["id"] = "me.textutils", ["name"] = "Text utilities", ["version"] = "1.0.0", ["kind"] = "library",
            ["sdk"] = "1.7", ["assembly"] = "TextUtils.dll", ["imports"] = new JsonArray("Me.TextUtils"),
        };
        editManifest?.Invoke(manifest);
        File.WriteAllText(Path.Combine(folder, ExtensionManifest.FileName), manifest.ToJsonString());
        return folder;
    }

    private ExtensionHostOptions Options => new() { Roots = [Path.Combine(_root, "extensions")] };

    private ExtensionStartupResult Load()
    {
        var discovered = ExtensionHost.Discover(Options);
        return ExtensionHost.Load([BuiltInTypesExtension.Source], discovered, _approvals, Options);
    }

    private void Approve()
    {
        var discovered = ExtensionHost.Discover(Options).Single();
        _approvals.Approve(discovered.Manifest!.Id, discovered.Manifest.Version, discovered.Hash!);
    }

    [Fact]
    public async Task AnApprovedLibraryIsUsableFromScriptsAndSharedCode()
    {
        Install();
        Approve();
        var result = Load();
        var info = Assert.Single(result.Extensions);
        Assert.Equal((ExtensionState.Loaded, ExtensionKind.Library), (info.State, info.Manifest!.Kind));
        Assert.Empty(info.RegisteredTypes!);
        Assert.Contains("Me.TextUtils", result.Catalog.ScriptImports);

        var compiler = new ScriptCompiler(result.Catalog.ScriptAssemblies, result.Catalog.ScriptImports);
        var printed = new List<object?>();
        async Task Run(string source, SharedLibrary? library = null)
        {
            var compiled = compiler.Compile<WorkspaceGlobals>(source, library: library);
            Assert.True(compiled.Succeeded, compiled.FormatErrors());
            await compiled.Runner!(new WorkspaceGlobals(null!, null, printed.Add, default), default);
        }

        await Run("Print(Text.Shout(\"hi\"));");

        var shared = compiler.CompileLibrary([new CodeFile("Greeter", "public static class Greeter { public static string Hello() => Me.TextUtils.Text.Shout(\"hello\"); }")]);
        Assert.True(shared.Succeeded, shared.FormatErrors());
        await Run("Print(Greeter.Hello());", shared.Library);
        Assert.Equal(["HI!", "HELLO!"], printed);
    }

    [Fact]
    public void ALibraryAwaitsApprovalLikeAnyExtension_AndCanBeDisabled()
    {
        Install();
        Assert.Equal(ExtensionState.AwaitingApproval, Assert.Single(Load().Extensions).State);

        Approve();
        _approvals.SetDisabled("me.textutils", true);
        Assert.Equal(ExtensionState.Disabled, Assert.Single(Load().Extensions).State);
    }

    [Theory]
    [InlineData("sdk", "1.5", "needs \"sdk\": \"1.7\"")]
    [InlineData("kind", "plugin", "'kind' must be")]
    public void BadLibraryManifestsAreReported(string key, string value, string message)
    {
        Install(m => m[key] = value);

        var info = Assert.Single(Load().Extensions);

        Assert.Equal(ExtensionState.InvalidManifest, info.State);
        Assert.Contains(message, info.Error);
    }

    [Fact]
    public void ALibraryHasNoTypes_AndImportsAreOnlyForLibraries()
    {
        Install(m => m["types"] = new JsonArray("me.thing"));
        Assert.Contains("no object types", Assert.Single(Load().Extensions).Error);

        Install(m => { m["kind"] = "extension"; m["sdk"] = "1.7"; });
        Assert.Contains("'imports' is only for code libraries", Assert.Single(Load().Extensions).Error);
    }
}
