using System.Text.Json;
using ObjectWorld.Core;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>
/// Real worlds from before Spec 41, opened by this version (Spec 41 §10): the samples as they were then, in the OldWorlds folder.
/// Never regenerate those files: they stand for what users have.
/// </summary>
public sealed class OldWorldTests : IDisposable
{
    private static readonly Lazy<ExtensionCatalog> Catalog = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "old-worlds-extensions", Guid.NewGuid().ToString("N"));
        ExtensionSource Load(string project, string id)
        {
            var folder = TestApp.InstallExtension(Path.Combine("extensions", project), root, id);
            var manifest = ExtensionManifest.Load(folder);
            var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
            return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
        }
        return ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source,
            Load("ObjectWorld.Extensions.Spreadsheet", "objectworld.spreadsheet"),
            Load("ObjectWorld.Extensions.Charts", "objectworld.charts"),
        ]);
    });

    private readonly string _root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "old-worlds", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static byte[] Old(string name) => File.ReadAllBytes(Path.Combine(
        new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.FullName, "OldWorlds", name + WorldFormat.FileExtension));

    private WorldLibrary Library() => new(Path.Combine(_root, "library"), registryFactory: Catalog.Value.CreateTypeRegistry);

    private static WorldRuntime Run(WorldLibrary library, LoadedWorld loaded)
    {
        var world = new WorldEnvironment(new ManualDispatcher(), Catalog.Value).Restore(loaded);
        world.Contents = library.Contents(world.WorldId);
        return world;
    }

    /// <summary>Everything the old document says about its objects, compared with the running world, straight from the JSON.</summary>
    private static void SameObjects(byte[] old, WorldRuntime world)
    {
        using var json = JsonDocument.Parse(old);
        var objects = json.RootElement.GetProperty("objects").EnumerateArray().ToList();
        Assert.Equal(objects.Count, world.CaptureSnapshot().Objects.Count);
        foreach (var was in objects)
        {
            var now = world.GetSnapshot(new ObjectId(was.GetProperty("id").GetGuid()));
            Assert.Equal(was.GetProperty("name").GetString(), now.Name);
            foreach (var property in was.GetProperty("properties").EnumerateObject())
            {
                if (!property.Value.TryGetProperty("value", out var expected))
                    continue; // a list; none of the linked properties is one
                var actual = now.GetProperty(property.Name);
                var same = expected.ValueKind switch
                {
                    JsonValueKind.String => ValueText.Format(actual) == expected.GetString(),
                    JsonValueKind.True or JsonValueKind.False => actual.AsBool() == expected.GetBoolean(),
                    JsonValueKind.Number => Convert.ToDouble(ValueText.Format(actual), System.Globalization.CultureInfo.InvariantCulture) == expected.GetDouble(),
                    _ => true, // null
                };
                Assert.True(same, $"{now.Name}.{property.Name}: '{ValueText.Format(actual)}' instead of '{expected}'");
            }
            foreach (var reference in was.GetProperty("references").EnumerateObject())
                Assert.Equal(reference.Value.GetGuid(), now.References[reference.Name].Value);
            Assert.Equal(was.GetProperty("behaviors").EnumerateObject().Count(), now.Behaviors.Count);
            if (was.TryGetProperty("bindings", out var bindings))
                Assert.Equal(bindings.EnumerateObject().Count(), now.Bindings.Count);
        }
    }

    [Theory]
    [InlineData("documents", 2)]
    [InlineData("document-workspace", 2)]
    [InlineData("forms", 1)]
    [InlineData("spreadsheet", 1)]
    [InlineData("charts", 1)]
    public void Every_old_world_opens_with_all_it_had_now_in_files_and_its_original_kept(string name, int files)
    {
        var old = Old(name);
        var id = JsonDocument.Parse(old).RootElement.GetProperty("worldId").GetGuid();
        var library = Library();
        Directory.CreateDirectory(Path.GetDirectoryName(library.PathOf(id))!);
        File.WriteAllBytes(library.PathOf(id), old);
        library = Library(); // finds it in the folder, as after an update of the program

        var loaded = library.Open(id);
        Assert.Empty(loaded.Warnings);
        var world = Run(library, loaded);
        SameObjects(old, world);
        Assert.Equal(files, world.Files.Entries.Values.Count(e => !e.IsFolder));
        Assert.Equal(old, File.ReadAllBytes(Assert.Single(library.Originals(id)).Path));

        // Saved, opened again, and once more from the kept original: the same each time, and converted only once.
        library.Save(world.CaptureSnapshot(), loaded.Metadata, world.Types);
        SameObjects(old, Run(library, library.Open(id)));
        SameObjects(old, Run(library, library.RestoreVersion(id, library.Originals(id).Single())));
        Assert.Equal(old, File.ReadAllBytes(Assert.Single(library.Originals(id)).Path));
    }

    [Theory]
    [InlineData("documents")]
    [InlineData("document-workspace")]
    [InlineData("forms")]
    [InlineData("spreadsheet")]
    [InlineData("charts")]
    public void An_old_world_file_can_be_imported(string name)
    {
        var old = Old(name);
        Directory.CreateDirectory(_root);
        var file = Path.Combine(_root, name + WorldFormat.FileExtension);
        File.WriteAllBytes(file, old);
        var library = Library();
        var entry = library.Import(file);
        SameObjects(old, Run(library, library.Open(entry.Id)));
        Assert.Equal(old, File.ReadAllBytes(file));
    }

    /// <summary>A world whose extension is missing keeps its workbook as it is, through saving, and converts once the extension is back.</summary>
    [Fact]
    public void An_old_spreadsheet_waits_for_its_extension()
    {
        var old = Old("spreadsheet");
        var id = JsonDocument.Parse(old).RootElement.GetProperty("worldId").GetGuid();
        var builtIn = ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]);
        var without = new WorldLibrary(Path.Combine(_root, "library"), registryFactory: builtIn.CreateTypeRegistry);
        Directory.CreateDirectory(Path.GetDirectoryName(without.PathOf(id))!);
        File.WriteAllBytes(without.PathOf(id), old);
        without = new WorldLibrary(Path.Combine(_root, "library"), registryFactory: builtIn.CreateTypeRegistry);
        var loaded = without.Open(id);
        Assert.Empty(without.Originals(id));
        var world = new WorldEnvironment(new ManualDispatcher(), builtIn).Restore(loaded);
        world.Contents = without.Contents(id);
        world.ExecuteOrThrow(new Core.Commands.SetPropertyCommand(world.RootId, PropertyKeys.Title, world.GetSnapshot(world.RootId).GetProperty(PropertyKeys.Title)));
        without.Save(world.CaptureSnapshot(), loaded.Metadata, world.Types);

        var library = Library();
        var back = Run(library, library.Open(id));
        SameObjects(old, back);
        Assert.Single(back.Files.Entries.Values, e => !e.IsFolder);
        Assert.Single(library.Originals(id));
    }

    public static TheoryData<string> Samples => [.. Directory.GetFiles(SamplesFolder, "*" + WorldFormat.FileExtension).Select(f => Path.GetFileName(f)!)];

    private static string SamplesFolder => Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples");

    [Theory]
    [MemberData(nameof(Samples))]
    public void Every_sample_can_be_imported_with_its_files(string name)
    {
        var library = Library();
        var entry = library.Import(Path.Combine(SamplesFolder, name));
        var loaded = library.Open(entry.Id);
        var world = Run(library, loaded);
        Assert.Empty(library.Originals(entry.Id)); // a sample is never an old world
        Assert.All(world.CaptureSnapshot().Objects.Values.Where(o => o.Properties.ContainsKey(LinkedFileDefinition.StatusProperty)),
            o => Assert.Equal("", o.GetProperty(LinkedFileDefinition.StatusProperty).AsString()));
        Assert.All(world.Files.Contents, c => Assert.True(world.Contents.Exists(c.Hash)));
    }
}
