using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 42 §6: the Mounts global. Files are found by looking or by asking, never by a typed path, and nothing says where they are.</summary>
public sealed class MountsScriptTests : IDisposable
{
    private const string Telltale = "Telltale-4713";
    private static readonly ScriptCompiler Compiler = new();
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(Environment.GetEnvironmentVariable("CI") is { Length: > 0 } ? 120 : 60);
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "mounts-script", Guid.NewGuid().ToString("N"))).FullName;
    private readonly string _songs;
    private readonly ManualDispatcher _dispatcher = new();
    private readonly MountChoices _choices = new(null);
    private readonly WorldRuntime _world;
    private readonly ScriptingSession _session;
    private readonly AppHost _apps;
    private readonly ObjectId _app;
    private string? _picks;

    public MountsScriptTests()
    {
        _songs = Path.Combine(_root, Telltale);
        Write("Queen - One.mp3", "one");
        Write("Albums/Queen - Two.mp3", "two");
        Write("Albums/cover.png", "png");
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source]);
        _world = WorldRuntime.CreateNew(_dispatcher, catalog.CreateTypeRegistry(), catalog.Handles);
        _app = _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "Player")).ObjectId!.Value;
        _session = new ScriptingSession(_world, Compiler, trusted: true) { Mounts = Mounts(null) };
        _session.Start();
        _apps = new AppHost(_world, new AppHostServices(Compiler) { Mounts = app => Mounts(app) }, _session.Behaviors.Events);
    }

    public void Dispose()
    {
        _apps.Dispose();
        _world.Close();
        _session.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private DeclaredMounts Mounts(ObjectId? app) => new(_world, app, _choices, () => [Path.Combine(_root, "Own")], (_, _, _) => Task.FromResult(_picks));

    private void Write(string path, string text)
    {
        var full = Path.Combine(_songs, path.Replace('/', '\\'));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private void Declare(ObjectId on, params MountDeclaration[] mounts) =>
        _world.ExecuteOrThrow(new SetPropertyCommand(on, PropertyKeys.Mounts, WorldValue.Of(MountDeclarations.Write(mounts))));

    private void WorldHasMusic(string types = "")
    {
        Declare(_world.RootId, new MountDeclaration { Name = "Music", FileTypes = types });
        _choices.Set(_world.WorldId, null, "Music", _songs);
    }

    private void Pump(Func<bool> until) => Assert.True(_dispatcher.RunUntil(until, Timeout), "Timed out.");

    private WorkspaceResult Run(string code, ScriptingSession? session = null)
    {
        var task = (session ?? _session).Workspace.RunAsync(code, null, _ => { }, default);
        Pump(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    private object? Eval(string code, ScriptingSession? session = null)
    {
        var result = Run(code, session);
        Assert.True(result.Outcome == WorkspaceOutcome.Completed, $"{result.Outcome}: {result.Exception?.Message} {string.Join("; ", result.Diagnostics)}");
        return result.ReturnValue;
    }

    private Exception Failure(string code, ScriptingSession? session = null)
    {
        var result = Run(code, session);
        Assert.Equal(WorkspaceOutcome.Threw, result.Outcome);
        Assert.DoesNotContain(Telltale, result.Exception!.ToString());
        return result.Exception!;
    }

    private const string Names = "var names = new List<string>(); await foreach (var item in {0}) names.Add(item.Name + (item.IsFolder ? \"/\" : \"\")); names.Sort(); return string.Join(\"|\", names);";

    [Fact]
    public void Files_are_listed_searched_and_read()
    {
        WorldHasMusic();
        Assert.Equal(true, Eval("Mounts[\"music\"].IsAvailable"));
        Assert.Equal("Music", Eval("string.Join(\",\", Mounts.Names)"));
        Assert.Equal("Albums/|Queen - One.mp3", Eval(string.Format(Names, "Mounts[\"Music\"].ListAsync()")));
        Assert.Equal("Queen - One.mp3|Queen - Two.mp3", Eval(string.Format(Names, "Mounts[\"Music\"].SearchAsync(\"queen\")")));
        Assert.Equal("two .mp3 3", Eval("""
            await foreach (var folder in Mounts["Music"].ListAsync())
                if (folder.IsFolder)
                    await foreach (var item in folder.ListAsync())
                        if (item.Extension == ".mp3" && item.TryReadText(out var text) && item.TryReadBytes(out var bytes) && !item.TryReadBytes(out _, 2))
                            return $"{text} {item.Extension} {bytes.Length}";
            return null;
            """));
        WorldHasMusic("png"); // only what the author asked for
        Assert.Equal("cover.png", Eval(string.Format(Names, "Mounts[\"Music\"].SearchAsync()")));
    }

    [Fact]
    public void Without_a_folder_there_is_nothing_and_a_wrong_name_says_so()
    {
        Declare(_world.RootId, new MountDeclaration { Name = "Music" });
        Assert.Equal(false, Eval("Mounts[\"Music\"].IsAvailable"));
        Assert.IsType<MountException>(Failure("await foreach (var item in Mounts[\"Music\"].ListAsync()) { }"));
        Assert.Contains("No mount named 'Musik'", Failure("Mounts[\"Musik\"]").Message);
        _choices.Set(_world.WorldId, null, "Music", Path.Combine(_root, "Own", Telltale)); // refused
        Directory.CreateDirectory(Path.Combine(_root, "Own", Telltale));
        Assert.Equal(false, Eval("Mounts[\"Music\"].IsAvailable"));
        Failure("await foreach (var item in Mounts[\"Music\"].ListAsync()) { }");
        _choices.Set(_world.WorldId, null, "Music", _songs);
        Assert.Equal(true, Eval("Mounts[\"Music\"].IsAvailable"));
        Declare(_world.RootId);
        Failure("Mounts[\"Music\"]");
    }

    [Fact]
    public void A_reference_is_kept_in_state_not_in_the_world_and_fails_quietly_once_the_file_is_gone()
    {
        WorldHasMusic();
        using var state = new SqliteWorldState(Path.Combine(_root, "state", "w.state"));
        _session.State = state;
        const string find = "await foreach (var found in Mounts[\"Music\"].SearchAsync(\"two\"))";
        Eval(find + " State.Set(\"song\", found.Reference); return 0;");
        const string open = "Mounts.TryResolve(State.Get(\"song\", \"\"), out var again) && again.TryReadText(out var text) ? again.Name + \"=\" + text : \"no\"";
        Assert.Equal("Queen - Two.mp3=two", Eval(open));

        _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label, "Now"));
        Assert.Contains("App.Store or State", Failure(find + " World.Find<LabelObject>(\"Now\").Text = found.Reference;").Message);

        File.Delete(Path.Combine(_songs, "Albums", "Queen - Two.mp3"));
        Assert.Equal("no", Eval(open));
        foreach (var wrong in new[] { "\"Music/Queen - One.mp3\"", "null", "\"owmount1:AAAAAAAAAAAAAAAAAAAAAAAAAAAA\"" })
            Assert.Equal(false, Eval($"Mounts.TryResolve({wrong}, out _)"));
    }

    [Fact]
    public void A_file_of_the_world_can_be_handed_to_a_control()
    {
        Eval("Files.CreateFolder(\"/Music/Sub\"); Files.WriteText(\"/Music/b.txt\", \"bee\"); Files.WriteText(\"/Music/a.txt\", \"ay\"); return 0;");
        Assert.Equal(true, Eval("Files.Get(\"/Music/a.txt\") == Files.Get(\"/Music/a.txt\")"));
        var folder = (Core.Files.IFileItem)Eval("Files.Get(\"/Music\")")!;
        Assert.Equal(["/Music/a.txt", "/Music/b.txt", "/Music/Sub"], folder.List().Select(f => f.Reference));
        foreach (var file in new[] { (Core.Files.IFileItem)Eval("Files.Get(\"/Music/b.txt\")")!, folder.List()[1], _world.FindFile("/Music/b.txt")! })
        {
            Assert.Equal(("b.txt", false, false, "/Music/b.txt"), (file.Name, file.IsFolder, file.IsMounted, file.Reference));
            Assert.True(file.TryOpenRead(out var stream));
            using (var reader = new StreamReader(stream))
                Assert.Equal("bee", reader.ReadToEnd());
        }
        Assert.False(folder.TryOpenRead(out _));
        var gone = _world.FindFile("/Music/b.txt")!;
        Eval("Files.Delete(\"/Music/b.txt\"); return 0;");
        Assert.False(gone.TryOpenRead(out _));
        foreach (var nothing in new[] { "/Music/b.txt", "/Music/../a.txt", "//Music", "", "C:\\Windows\\win.ini", "https://example.com/a", null })
            Assert.Null(_world.FindFile(nothing));
    }

    private static bool Closed(Stream stream)
    {
        stream.Dispose();
        return true;
    }

    [Fact]
    public void An_app_and_the_world_dont_have_each_others_mounts_or_references()
    {
        WorldHasMusic();
        var instance = _apps.LaunchInstance(_app);
        Assert.Equal(0, Eval("Mounts.Names.Count", instance.Session));
        Failure("Mounts[\"Music\"]", instance.Session);

        Declare(_app, new MountDeclaration { Name = "Music" }); // of the same name, and still another one
        Assert.Equal(false, Eval("Mounts[\"Music\"].IsAvailable", instance.Session));
        _choices.Set(_world.WorldId, _app.Value, "Music", _songs);
        Assert.Equal(true, Eval("Mounts[\"Music\"].IsAvailable", instance.Session));
        const string reference = "await foreach (var item in Mounts[\"Music\"].SearchAsync(\"one\")) return item.Reference; return null;";
        var (worlds, apps) = ((string)Eval(reference)!, (string)Eval(reference, instance.Session)!);
        Assert.Equal(true, Eval($"Mounts.TryResolve(\"{apps}\", out _)", instance.Session));
        Assert.Equal(false, Eval($"Mounts.TryResolve(\"{worlds}\", out _)", instance.Session));
        Assert.Equal(false, Eval($"Mounts.TryResolve(\"{apps}\", out _)"));

        // The same for what a control finds by reference (Spec 43).
        Assert.True(_world.FindFile(worlds) is { IsMounted: true, IsFolder: false, Name: "Queen - One.mp3" } item && item.Reference == worlds && item.TryOpenRead(out var stream) && Closed(stream));
        Assert.NotNull(instance.World.FindFile(apps));
        Assert.Null(_world.FindFile(apps));
        Assert.Null(instance.World.FindFile(worlds));
        Assert.Null(_world.FindFile(Path.Combine(_songs, "Queen - One.mp3")));
        _session.Trusted = false;
        Assert.Null(_world.FindFile(worlds));
    }

    [Fact]
    public void The_user_picks_and_an_untrusted_world_gets_nothing()
    {
        WorldHasMusic();
        const string pick = "(await Mounts[\"Music\"].PickAsync())?.Name";
        Assert.Null(Eval(pick)); // cancelled
        _picks = "Albums/cover.png";
        Assert.Equal("cover.png", Eval(pick));
        _picks = "../outside.txt";
        Assert.Null(Eval(pick));

        _session.Trusted = false;
        Assert.Contains("trusted", Failure("Mounts[\"Music\"]").Message);
        Assert.Contains("trusted", Failure("Mounts.TryResolve(\"x\", out _)").Message);
    }

    [Fact]
    public void Changed_tells_the_script_and_handlers_dont_pile_up()
    {
        WorldHasMusic();
        _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Counter, "Told"));
        for (var i = 0; i < 3; i++)
            Eval("Mounts[\"Music\"].Changed += () => World.Find<CounterObject>(\"Told\").Value++; return Mounts[\"Music\"].IsAvailable;");
        long Told() => _world.GetSnapshot(_world.CaptureSnapshot().Objects.Values.Single(o => o.Name == "Told").Id).GetProperty(PropertyKeys.Value).AsInt();
        _choices.Set(_world.WorldId, null, "Music", null);
        Pump(() => Told() >= 1);
        Eval("0"); // anything else that was told would have run by now
        Assert.Equal(1, Told());
    }
}
