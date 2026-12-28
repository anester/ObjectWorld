using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Mounts a world or app declares, and where this computer keeps their folders (Spec 42 §4).</summary>
public sealed class MountChoicesTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "mount-choices", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string At(string name) => Path.Combine(_root, name);

    [Fact]
    public void A_declaration_is_a_checked_and_undoable_property()
    {
        var shell = TestApp.CreateShell();
        CommandResult Set(string json) => shell.Run(new SetPropertyCommand(shell.World.RootId, PropertyKeys.Mounts, WorldValue.Of(json)));
        string Now() => shell.World.TryGetSnapshot(shell.World.RootId)!.GetProperty(PropertyKeys.Mounts).AsString();

        MountDeclaration music = new() { Name = "Music", Purpose = "Songs to play", FileTypes = "mp3; ogg", Required = true };
        var json = MountDeclarations.Write([music]);
        Assert.True(Set(json).Succeeded);
        Assert.Equal(music, Assert.Single(MountDeclarations.Parse(Now(), out _)));
        foreach (var wrong in new[] { "{", "[{\"name\":\"\"}]", "[{\"name\":\"1a\"}]", "[{\"name\":\"a b\"}]", "[{\"name\":\"a\"},{\"name\":\"A\"}]", "[{\"name\":\"a\",\"fileTypes\":\"m/p\"}]", "[{\"name\":\"a\",\"purpose\":\"x\\ny\"}]" })
            Assert.False(Set(wrong).Succeeded, wrong);
        Assert.Equal(json, Now());
        Assert.True(shell.History.Undo());
        Assert.Equal("", Now());
        Assert.Equal("", MountDeclarations.Write([]));
    }

    [Fact]
    public void Choices_are_kept_by_world_app_and_name()
    {
        var (world, other, app) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var choices = new MountChoices(At("data"), [new("Extra", At("once"))]);
        choices.Set(world, null, "Music", At("songs"));
        Assert.Null(choices.Find(world, app, "Music")); // an app isn't given the world's
        choices.Set(world, app, "Music", At("app songs"));
        Assert.Null(choices.Find(other, null, "Music"));
        Assert.Equal(At("once"), choices.Find(world, null, "Extra"));
        Assert.Null(choices.Find(world, app, "Extra"));

        var again = new MountChoices(At("data"));
        Assert.Equal((At("songs"), At("app songs")), (again.Find(world, null, "music"), again.Find(world, app, "Music")));
        Assert.Null(again.Find(world, null, "Extra")); // --mount isn't saved
        again.Set(world, null, "Music", null);
        Assert.Null(new MountChoices(At("data")).Find(world, null, "Music"));

        File.WriteAllText(Path.Combine(At("data"), "mounts.json"), "{ not json");
        Assert.Null(new MountChoices(At("data")).Find(world, app, "Music"));
    }

    [Fact]
    public void Choices_follow_a_duplicate_and_go_with_the_world_and_are_in_no_file_of_the_library()
    {
        var shell = TestApp.CreateShell();
        shell.Run(new SetPropertyCommand(shell.World.RootId, PropertyKeys.Mounts, WorldValue.Of(MountDeclarations.Write([new() { Name = "Music" }]))));
        var library = new WorldLibrary(At("library"));
        var choices = new MountChoices(At("data"));
        library.Duplicated += choices.CopyWorld;
        library.DeletedForGood += choices.RemoveWorld;
        var entry = library.Add(shell.World.CaptureSnapshot(), new WorldMetadata(), "created", trusted: true);
        choices.Set(entry.Id, null, "Music", At("Telltale-4711"));

        var copy = library.Duplicate(entry.Id);
        Assert.Equal(At("Telltale-4711"), choices.Find(copy.Id, null, "Music"));
        Assert.All(Directory.GetFiles(At("library"), "*", SearchOption.AllDirectories), f => Assert.DoesNotContain("Telltale", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(f))));
        library.MoveToTrash(entry.Id);
        Assert.NotNull(choices.Find(entry.Id, null, "Music"));
        library.DeletePermanently(entry.Id);
        Assert.Null(choices.Find(entry.Id, null, "Music"));
        Assert.NotNull(choices.Find(copy.Id, null, "Music"));
    }

    [Fact]
    public void Mount_option_takes_a_name_and_a_full_path()
    {
        var folder = At("a=b");
        var options = StartupOptions.Parse(["--mount", $"Music={folder}", "--mount", $"Pictures={_root}"]);
        Assert.Equal((folder, _root), (options.Mounts!["music"], options.Mounts["Pictures"]));
        foreach (var wrong in new[] { "Music", "=x", "Music=songs", "my music=" + _root })
            Assert.Throws<ArgumentException>(() => StartupOptions.Parse(["--mount", wrong]));
        Assert.Throws<ArgumentException>(() => StartupOptions.Parse(["--mount"]));
    }
}
