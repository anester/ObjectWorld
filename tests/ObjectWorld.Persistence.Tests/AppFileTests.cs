using System.Collections.Immutable;
using System.Text;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using static ObjectWorld.Persistence.Tests.TestSupport;

namespace ObjectWorld.Persistence.Tests;

/// <summary>Spec 16.1: the app file.</summary>
public class AppFileTests
{
    private static (WorldRuntime World, ObjectSnapshot App) AppWithCode(string behavior)
    {
        var world = NewWorld();
        var app = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "Notes app", InitialProperties: new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Title] = WorldValue.Of("Notes"),
        })).ObjectId!.Value;
        var document = world.GetSnapshot(app).App!;
        var inner = WorldRuntime.Restore(document.World, new InlineDispatcher(), world.Types);
        var button = inner.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Button, "Go")).ObjectId!.Value;
        inner.ExecuteOrThrow(new BindBehaviorCommand(button, SlotNames.Click, behavior));
        world.ExecuteOrThrow(new SetAppDocumentCommand(app, document with { World = inner.CaptureSnapshot(), WorkspaceText = "Print(1);" }));
        return (world, world.GetSnapshot(app));
    }

    private static readonly IReadOnlyList<CodeFile> Code = [new CodeFile("Util", "public static class Util { public static int One() => 1; }")];

    [Fact]
    public void WriteAndRead_KeepIdentity_Behaviors_AndCopyTheWorldsSharedCode()
    {
        var (world, app) = AppWithCode("Print(Util.One());");
        var id = Guid.NewGuid();
        var bytes = AppFiles.Write(app, Code, world.Types, id, 3, DateTimeOffset.UnixEpoch);

        var file = AppFiles.Read(bytes);
        Assert.Equal(id, file.AppId);
        Assert.Equal(3, file.Version);
        Assert.Equal("Notes", file.Title);
        Assert.Equal(id.ToString(), file.App.GetProperty(PropertyKeys.LibraryId).AsString());
        Assert.Equal(3, file.App.GetProperty(PropertyKeys.LibraryVersion).AsInt());
        Assert.Equal(AppFiles.ContentHash(app, BuiltInTypes.CreateRegistry()), file.App.GetProperty(PropertyKeys.LibraryHash).AsString());
        Assert.Equal(["Util"], file.App.App!.World.Root.Code.Select(c => c.Name));
        Assert.Contains(file.App.App.World.Objects.Values, o => o.Behaviors.Values.Any(b => b.Source == "Print(Util.One());"));
        Assert.Equal("Print(1);", file.App.App.WorkspaceText);
        Assert.Empty(file.Warnings);
        // The source object in the world is untouched: the copy is made for the file only.
        Assert.True(app.App!.World.Root.Code.IsEmpty);
    }

    [Fact]
    public void AnAppWithItsOwnCode_KeepsIt_AndTheWorldsIsNotCopied()
    {
        var (world, app) = AppWithCode("Print(1);");
        var own = new CodeFile("Own", "public static class Own { }");
        var root = app.App!.World.Root with { Code = [own] };
        app = app with { App = app.App with { World = app.App.World with { Objects = app.App.World.Objects.SetItem(root.Id, root) } } };

        var file = AppFiles.Read(AppFiles.Write(app, Code, world.Types, Guid.NewGuid(), 1, DateTimeOffset.UnixEpoch));
        Assert.Equal(["Own"], file.App.App!.World.Root.Code.Select(c => c.Name));
    }

    [Fact]
    public void ContentHash_IgnoresRevisionsAndWhetherBehaviorsAreOn_ButNotTheirSource()
    {
        var (_, app) = AppWithCode("Print(1);");
        var hash = AppFiles.ContentHash(app, BuiltInTypes.CreateRegistry());

        var objects = app.App!.World.Objects.ToDictionary(o => o.Key, o => o.Value with
        {
            Revision = o.Value.Revision + 5,
            Behaviors = o.Value.Behaviors.ToImmutableSortedDictionary(b => b.Key, b => b.Value with { Enabled = false }, StringComparer.Ordinal),
        });
        var same = app with { App = app.App with { World = app.App.World with { Revision = 99, Objects = System.Collections.Immutable.ImmutableDictionary.CreateRange(objects) } } };
        Assert.Equal(hash, AppFiles.ContentHash(same, BuiltInTypes.CreateRegistry()));

        var (_, other) = AppWithCode("Print(2);");
        var changed = same with { App = same.App! with { World = other.App!.World with { WorldId = same.App.World.WorldId } } };
        Assert.NotEqual(hash, AppFiles.ContentHash(changed, BuiltInTypes.CreateRegistry()));
    }

    [Fact]
    public void TheFile_ListsSecretsAndQueuesTheCodeNames_NeverValues()
    {
        var (world, app) = AppWithCode("var k = Secrets.Get(\"api-key\"); Bus.Publish(\"orders\", 1); Bus.Subscribe(\"events\", m => { });");
        var file = AppFiles.Read(AppFiles.Write(app, [], world.Types, Guid.NewGuid(), 1, DateTimeOffset.UnixEpoch,
            name => name == "events" ? QueueTypes.Stream : null));
        Assert.Equal(["api-key"], file.Secrets);
        Assert.Equal([("events", QueueTypes.Stream), ("orders", QueueTypes.Standard)], file.Queues.Select(q => (q.Name, q.Type)));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"format\":\"other\"}")]
    [InlineData("{\"format\":\"objectworld-app\",\"formatVersion\":1,\"appId\":\"x\",\"version\":1,\"world\":{}}")]
    [InlineData("{\"format\":\"objectworld-app\",\"formatVersion\":9,\"appId\":\"00000000-0000-0000-0000-000000000001\",\"version\":1,\"world\":{}}")]
    public void ABadFile_IsRefusedWithAMessage(string text) =>
        Assert.Throws<WorldLoadException>(() => AppFiles.Read(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void AWorldFile_IsNotAnAppFile()
    {
        var bytes = WorldDocumentSerializer.Serialize(NewWorld().CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch);
        Assert.Throws<WorldLoadException>(() => AppFiles.Read(bytes));
    }
}

/// <summary>Spec 16.2: the app library folder.</summary>
public class AppLibraryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ow-applib-" + Guid.NewGuid().ToString("N"));

    public AppLibraryTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static (TypeRegistry Types, ObjectSnapshot App) NewApp(string title)
    {
        var world = NewWorld();
        var id = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, null, InitialProperties: new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Title] = WorldValue.Of(title),
        })).ObjectId!.Value;
        return (world.Types, world.GetSnapshot(id));
    }

    private static byte[] File1(string title, Guid id, int version)
    {
        var (types, app) = NewApp(title);
        return AppFiles.Write(app, [], types, id, version, DateTimeOffset.UnixEpoch);
    }

    [Fact]
    public void Saving_ListsTheApp_AsOwn_AndASecondSaveReplacesIt()
    {
        var library = new AppLibrary(_root);
        Assert.Empty(library.List());
        var id = Guid.NewGuid();
        library.Save(id, File1("Notes", id, 1));
        Assert.Equal(2, library.NextVersion(id));
        var entry = library.Save(id, File1("Notes v2", id, library.NextVersion(id)));

        var listed = Assert.Single(library.List());
        Assert.Equal(entry, listed);
        Assert.Equal((2, "Notes v2", true), (listed.Version, listed.Title, listed.IsOwn));
        Assert.StartsWith(Path.Combine(_root, "Apps"), listed.Path);
    }

    [Fact]
    public void Import_MarksTheAppImported_RefusesOlderVersions_AndExportRoundTrips()
    {
        var library = new AppLibrary(_root);
        var id = Guid.NewGuid();
        var source = Path.Combine(_root, "in.oapp.json");
        File.WriteAllBytes(source, File1("Shared", id, 2));
        var entry = library.Import(source);
        Assert.False(entry.IsOwn);
        Assert.Equal(2, entry.Version);

        Assert.Throws<WorldLoadException>(() => library.Import(source)); // same version
        File.WriteAllBytes(source, File1("Shared", id, 3));
        Assert.Equal(3, library.Import(source).Version);

        var output = Path.Combine(_root, "out.oapp.json");
        library.Export(id, output);
        Assert.Equal(id, AppFiles.Read(File.ReadAllBytes(output)).AppId);
    }

    [Fact]
    public void ImportingAWrongFile_ChangesNothing()
    {
        var library = new AppLibrary(_root);
        var junk = Path.Combine(_root, "junk.oapp.json");
        File.WriteAllText(junk, "{\"hello\":1}");
        Assert.Throws<WorldLoadException>(() => library.Import(junk));
        Assert.Empty(library.List());
    }

    [Fact]
    public void Delete_RemovesTheApp_AndAnUnrecordedFileCountsAsImported()
    {
        var library = new AppLibrary(_root);
        var id = Guid.NewGuid();
        library.Save(id, File1("Notes", id, 1));
        File.Delete(Path.Combine(_root, "Apps", "apps.json"));
        Assert.False(Assert.Single(library.List()).IsOwn);
        library.Delete(id);
        Assert.Empty(library.List());
        Assert.Null(library.Find(id));
    }
}
