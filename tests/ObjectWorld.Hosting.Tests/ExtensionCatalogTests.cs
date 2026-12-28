using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting.Tests;

public class ExtensionCatalogTests
{
    private sealed class DelegateExtension(Action<IExtensionBuilder> register) : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) => register(builder);
    }

    private static ExtensionSource Extension(string id, Action<IExtensionBuilder> register) =>
        new(id, new DelegateExtension(register));

    private static ObjectTypeDefinition Type(string key) =>
        new(key, key, isVisual: false, isUserCreatable: true, ContainmentKind.None, [new PropertyDefinition("n", ValueKind.Int, WorldValue.Of(0L))]);

    [Fact]
    public void BuiltIns_RegisterThroughThePublicApi()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source]);
        var world = WorldRuntime.CreateNew(new ManualDispatcher(), catalog.CreateTypeRegistry(), catalog.Handles);

        Assert.Equal(BuiltInTypes.Definitions().Select(t => t.Key).Order(), catalog.CreateTypeRegistry().All.Select(t => t.Key).Order());
        Assert.IsType<CounterObject>(world.Create<CounterObject>());
        Assert.IsType<LabelObject>(world.Create<LabelObject>());
        Assert.Equal(ExtensionStatus.Registered, Assert.Single(catalog.Extensions).Status);
    }

    [Theory]
    [InlineData("widget")]
    [InlineData("Acme.Widget")]
    [InlineData("acme.")]
    [InlineData("acme widget.x")]
    public void ExtensionTypeKeys_MustBeNamespaced(string key)
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, Extension("acme", b => b.AddType(Type(key)))]);

        var record = catalog.Extensions.Single(e => e.Id == "acme");
        Assert.Equal(ExtensionStatus.Failed, record.Status);
        Assert.Contains("namespaced", record.Error);
    }

    [Fact]
    public void Collision_RejectsTheWholeExtension_AndKeepsTheFirst()
    {
        var catalog = ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source,
            Extension("first", b => b.AddType(Type("acme.widget"))),
            Extension("second", b =>
            {
                b.AddType(Type("acme.gadget")); // valid on its own, but must not apply
                b.AddType(Type("acme.widget"));
                b.AddScriptImport("Second.Namespace");
            }),
        ]);

        Assert.Equal(ExtensionStatus.Registered, catalog.Extensions.Single(e => e.Id == "first").Status);
        Assert.Equal(ExtensionStatus.Failed, catalog.Extensions.Single(e => e.Id == "second").Status);
        var registry = catalog.CreateTypeRegistry();
        Assert.True(registry.TryGet("acme.widget", out _));
        Assert.False(registry.TryGet("acme.gadget", out _));
        Assert.DoesNotContain("Second.Namespace", catalog.ScriptImports);
    }

    [Fact]
    public void ExtensionCannotReplaceBuiltInTypes()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, Extension("sneaky", b => b.AddType(Type("label")))]);
        Assert.Equal(ExtensionStatus.Failed, catalog.Extensions.Single(e => e.Id == "sneaky").Status);
    }

    [Fact]
    public void ThrowingRegister_IsIsolated()
    {
        var catalog = ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source,
            Extension("broken", _ => throw new InvalidOperationException("boom")),
            Extension("fine", b => b.AddType(Type("fine.thing"))),
        ]);

        var broken = catalog.Extensions.Single(e => e.Id == "broken");
        Assert.Equal(ExtensionStatus.Failed, broken.Status);
        Assert.Contains("boom", broken.Error);
        Assert.True(catalog.CreateTypeRegistry().TryGet("fine.thing", out _));
    }

    [Fact]
    public void VisualTypeWithoutGeometry_IsRejected()
    {
        var catalog = ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source,
            Extension("flat", b => b.AddType(new ObjectTypeDefinition("flat.view", "Flat", isVisual: true, isUserCreatable: true, ContainmentKind.None, []))),
        ]);
        Assert.Contains("x, y, width and height", catalog.Extensions.Single(e => e.Id == "flat").Error);
    }

    [Fact]
    public void DuplicateHandleType_IsRejected()
    {
        var catalog = ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source,
            Extension("dupe", b => b.AddType(Type("dupe.counter")).WithHandle((w, id) => new CounterObject(w, id))),
        ]);
        Assert.Equal(ExtensionStatus.Failed, catalog.Extensions.Single(e => e.Id == "dupe").Status);
    }

    [Fact]
    public void EachWorld_GetsAFreshTypeRegistry()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source]);
        var first = catalog.CreateTypeRegistry();
        first.Register(ObjectTypeDefinition.Placeholder("future.thing", isVisual: false));

        Assert.False(catalog.CreateTypeRegistry().TryGet("future.thing", out _));
    }

    [Fact]
    public void File_types_must_be_namespaced_unique_and_the_same_as_in_the_manifest()
    {
        static Action<IExtensionBuilder> Type(string id, string name = "List") => b => b.AddFileType(new FileTypeDefinition(id, name, ["lst"]));
        var listed = new ManifestFileType("acme.list", "List", ["lst"]);
        var catalog = ExtensionCatalog.Build(
        [
            Extension("plain", Type("list")),
            Extension("acme", Type("acme.list")) with { DeclaredFileTypes = [listed] },
            Extension("twice", Type("acme.list")),
            Extension("differs", Type("acme.other")) with { DeclaredFileTypes = [listed] },
            Extension("unlisted", b => { }) with { DeclaredFileTypes = [listed] },
            Extension("dotted", b => b.AddFileType(new FileTypeDefinition("acme.dot", "Dot", [".dot"]))),
        ]);

        string? Error(string id) => catalog.Extensions.Single(e => e.Id == id).Error;
        Assert.Contains("namespaced", Error("plain"));
        Assert.Null(Error("acme"));
        Assert.Contains("already registered", Error("twice"));
        Assert.Contains("differ from the manifest", Error("differs"));
        Assert.Contains("differ from the manifest", Error("unlisted"));
        Assert.Contains("without the dot", Error("dotted"));
        Assert.Equal("acme", catalog.CreateTypeRegistry().FileType("acme.list")!.Owner!.ExtensionId);
        Assert.Equal("acme.list", Assert.Single(catalog.FileTypes.All).Id);
    }

    [Fact]
    public void A_manifest_lists_file_types()
    {
        var folder = Path.Combine(Path.GetTempPath(), "objectworld-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            void Write(string fileTypes) => File.WriteAllText(Path.Combine(folder, ExtensionManifest.FileName),
                $$"""{"id":"acme.x","name":"X","version":"1.0.0","publisher":"p","sdk":"1.10","assembly":"x.dll","types":[],"fileTypes":{{fileTypes}}}""");
            Write("""[{"id":"acme.list","name":"List","extensions":["lst"]}]""");
            var type = Assert.Single(ExtensionManifest.Load(folder).FileTypes);
            Assert.Equal(("acme.list", "List", "lst"), (type.Id, type.Name, Assert.Single(type.Extensions)));
            Write("""["lst"]""");
            Assert.Throws<ExtensionManifestException>(() => ExtensionManifest.Load(folder));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
