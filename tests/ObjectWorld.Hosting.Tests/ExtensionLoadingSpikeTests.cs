using System.Runtime.Loader;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Persistence;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting.Tests;

/// <summary>
/// E0 spike (extensibility spec §7.2, §10): an extension loaded in its own context shares SDK types
/// with the host, resolves its private dependencies, and is usable from Roslyn scripts.
/// </summary>
public class ExtensionLoadingSpikeTests
{
    private static ExtensionCatalog Catalog() =>
        ExtensionCatalog.Build([BuiltInTypesExtension.Source, TestExtensionFixture.Source]);

    [Fact]
    public void ExtensionLoadsInItsOwnContext_SharingSdkAssemblies()
    {
        var assembly = TestExtensionFixture.Assembly;

        Assert.IsType<ExtensionLoadContext>(AssemblyLoadContext.GetLoadContext(assembly));
        Assert.Equal(TestExtensionFixture.Folder, Path.GetDirectoryName(assembly.Location));
        Assert.Single(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "ObjectWorld.Core");
        Assert.Single(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "ObjectWorld.Extensibility");

        // The extension's ObjectHandle base type is the host's ObjectHandle.
        var greeter = assembly.GetType("ObjectWorld.TestExtension.GreeterObject", throwOnError: true)!;
        Assert.True(typeof(ObjectHandle).IsAssignableFrom(greeter));
    }

    [Fact]
    public void PrivateDependency_LoadsFromExtensionFolder_InExtensionContext()
    {
        var catalog = Catalog();
        var world = WorldRuntime.CreateNew(new ManualDispatcher(), catalog.CreateTypeRegistry(), catalog.Handles);
        var greeter = world.Create("test.greeter", "G");

        var shout = greeter.GetType().GetMethod("Shout")!;
        Assert.Equal("HELLO!", shout.Invoke(greeter, null));

        // Other tests load the same extension from other folders, so look only in this fixture's context.
        var context = AssemblyLoadContext.GetLoadContext(TestExtensionFixture.Assembly)!;
        var dependency = context.Assemblies.Single(a => a.GetName().Name == "ObjectWorld.TestExtension.Dependency");
        Assert.Equal(TestExtensionFixture.Folder, Path.GetDirectoryName(dependency.Location));
        Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, a => a.GetName().Name == "ObjectWorld.TestExtension.Dependency");
    }

    [Fact]
    public async Task Script_UsesExtensionTypes_AsTheSameLoadedTypes()
    {
        var catalog = Catalog();
        var world = WorldRuntime.CreateNew(new ManualDispatcher(), catalog.CreateTypeRegistry(), catalog.Handles);
        var compiler = new ScriptCompiler(catalog.ScriptAssemblies, catalog.ScriptImports);

        var compiled = compiler.Compile<WorkspaceGlobals>("""
            var g = World.Create<GreeterObject>("Scripted");
            g.Greeting = "it works";
            g.Shout()
            """);
        Assert.True(compiled.Succeeded, compiled.FormatErrors());

        // Synchronous script: runs to completion on this (owner) thread, so writes apply directly.
        var result = await compiled.Runner!(new WorkspaceGlobals(world, null, _ => { }, CancellationToken.None));

        Assert.Equal("IT WORKS!", result);
        var created = world.Find("Scripted");
        Assert.Same(TestExtensionFixture.Assembly, created.GetType().Assembly);
        Assert.Equal("it works", created.GetProperty("greeting").AsString());
    }

    [Fact]
    public void ExtensionObjects_RoundTrip_AndBecomePlaceholdersWithoutTheExtension()
    {
        var catalog = Catalog();
        var world = WorldRuntime.CreateNew(new ManualDispatcher(), catalog.CreateTypeRegistry(), catalog.Handles);
        world.Create("test.greeter", "G").SetProperty("greeting", "saved");
        var bytes = WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch);

        var withExtension = WorldDocumentSerializer.Deserialize(bytes, catalog.CreateTypeRegistry);
        Assert.Empty(withExtension.Warnings);
        Assert.False(withExtension.Registry.Get("test.greeter").IsPlaceholder);

        var withoutExtension = WorldDocumentSerializer.Deserialize(bytes, ExtensionCatalog.Build([BuiltInTypesExtension.Source]).CreateTypeRegistry);
        Assert.True(withoutExtension.Registry.Get("test.greeter").IsPlaceholder);
        Assert.Contains(withoutExtension.Warnings, w => w.Contains("test.greeter"));
    }
}
