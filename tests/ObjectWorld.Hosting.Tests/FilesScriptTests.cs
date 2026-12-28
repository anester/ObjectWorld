using System.Text;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 41 §9: the Files global, FilesChanged, {file:…} bindings, and what an app may do with them.</summary>
public sealed class FilesScriptTests : IDisposable
{
    private static readonly ScriptCompiler Compiler = new();
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(Environment.GetEnvironmentVariable("CI") is { Length: > 0 } ? 90 : 30);
    private readonly ManualDispatcher _dispatcher = new();
    private readonly WorldRuntime _world;
    private readonly ScriptingSession _session;
    private readonly AppHost _apps;
    private readonly ObjectId _app;
    private bool _trusted = true;

    public FilesScriptTests()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source]);
        _world = WorldRuntime.CreateNew(_dispatcher, catalog.CreateTypeRegistry(), catalog.Handles);
        _session = new ScriptingSession(_world, Compiler, trusted: true);
        _session.Start();
        _apps = new AppHost(_world, new AppHostServices(Compiler) { Trusted = () => _trusted }, _session.Behaviors.Events);
        _app = _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "App")).ObjectId!.Value;
    }

    public void Dispose()
    {
        _apps.Dispose();
        _world.Close();
        _session.Dispose();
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

    private string Failure(string code, ScriptingSession? session = null)
    {
        var result = Run(code, session);
        Assert.Equal(WorkspaceOutcome.Threw, result.Outcome);
        return result.Exception!.Message;
    }

    private void Access(string level) => _world.ExecuteOrThrow(new SetPropertyCommand(_app, PropertyKeys.FilesAccess, WorldValue.Of(level)));

    private ObjectId Label(WorldRuntime world, string binding)
    {
        var id = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label)).ObjectId!.Value;
        world.ExecuteOrThrow(new SetBindingCommand(id, PropertyKeys.Text, binding));
        return id;
    }

    private static string TextOf(WorldRuntime world, ObjectId id) => world.GetSnapshot(id).GetProperty(PropertyKeys.Text).AsString();

    [Fact]
    public void Scripts_write_read_list_move_copy_and_delete()
    {
        Eval("""
            Files.CreateFolder("/Notes/Old");
            Files.WriteText("/Notes/todo.md", "one");
            Files.AppendText("/Notes/todo.md", " two");
            Files.Copy("/Notes/todo.md", "/Notes/Old/done.md");
            Files.WriteBytes("/a.bin", new byte[] { 1, 2 });
            Files.Move("/a.bin", "/Notes/a.txt");
            Files.Rename("/Notes/a.txt", "b.json");
            """);
        Assert.Equal("one two", Eval("Files.ReadText(\"/notes/TODO.md\")"));
        Assert.Equal("/Notes/Old/done.md /Notes/todo.md", Eval("string.Join(\" \", Files.List(\"/Notes\", \"*.md\", recursive: true))"));
        Assert.Equal("/Notes/b.json json 2", Eval("var f = Files.Get(\"/Notes/b.json\"); $\"{f.Path} {f.Type} {f.Size}\""));
        Assert.Equal(3, Eval("Files.Find(\"*\").Count"));
        Assert.Equal("one two", Eval("await Files.ReadTextAsync(\"/Notes/Old/done.md\", CancellationToken)"));
        Eval("Files.Delete(\"/Notes\")");
        Assert.Equal(false, Eval("Files.Exists(\"/Notes/todo.md\")"));
        Assert.Single(_world.Files.RecycleBin);
    }

    [Fact]
    public void Errors_say_the_path_and_the_reason_and_nothing_changes()
    {
        Eval("Files.WriteText(\"/a.txt\", \"x\")");
        Assert.Contains("'/none.txt'", Failure("Files.ReadText(\"/none.txt\")"));
        Assert.Contains("/No", Failure("Files.WriteText(\"/No/a.txt\", \"x\")"));
        Assert.Contains("isn't text", Failure("Files.WriteBytes(\"/b.txt\", new byte[] { 255, 0 }); Files.ReadText(\"/b.txt\")"));
        Assert.Contains("/a.txt", Failure("Files.Copy(\"/b.txt\", \"/a.txt\")"));
        _world.FileLimits = _world.FileLimits with { MaxFileBytes = 5 };
        Assert.Contains("'/a.txt'", Failure("Files.WriteText(\"/a.txt\", \"much too long\")"));
        Assert.Equal("x", Eval("Files.ReadText(\"/a.txt\")"));
        _session.Trusted = false;
        Assert.Contains("trusted", Failure("Files.WriteText(\"/a.txt\", \"y\")"));
        Assert.Contains("trusted", Failure("Files.Delete(\"/a.txt\")"));
    }

    [Fact]
    public void Text_keeps_its_encoding_tables_their_types_and_read_only_stops_people_not_scripts()
    {
        var bytes = TextFormat.Utf16.GetBytes("é");
        var id = _world.ExecuteOrThrow(new CreateFileCommand(null, "u.txt", _world.Contents.Add(bytes), "text", DateTimeOffset.UtcNow)).FileId!.Value;
        _world.ExecuteOrThrow(new SetFileReadOnlyCommand(id, true, DateTimeOffset.UtcNow));
        Eval("Files.WriteText(\"/u.txt\", \"ö\")");
        Assert.Equal(TextFormat.Utf16.GetBytes("ö"), _world.Contents.ReadAll(_world.Files.Find(id)!.Content!.Value));

        Eval("Files.WriteTable(\"/o.owtable\", new object[] { new { name = \"x\", qty = 2, open = true }, new { name = \"y\", qty = 3, open = false } })");
        Assert.Equal("y 3 False", Eval("var r = Files.ReadTable(\"/o.owtable\")[1]; $\"{r[\"name\"]} {r[\"qty\"]} {r[\"open\"]}\""));
        Assert.Contains("qty", Failure("Files.WriteTable(\"/o.owtable\", new object[] { new { name = \"x\", qty = \"many\" } })"));
        Assert.Equal(2, Eval("Files.ReadTable(\"/o.owtable\").Count"));
    }

    [Fact]
    public void A_binding_shows_a_file_by_path_and_says_when_it_is_gone()
    {
        Eval("Files.CreateFolder(\"/It's\"); Files.WriteText(\"/It's/todo.md\", \"one\")");
        var label = Label(_world, "Todo: {file:/It's/todo.md}");
        Pump(() => TextOf(_world, label) == "Todo: one");
        Eval("Files.WriteText(\"/It's/todo.md\", \"two\")");
        Pump(() => TextOf(_world, label) == "Todo: two");
        Eval("Files.Rename(\"/It's\", \"Other\")");
        Pump(() => _session.Bindings.ErrorFor(label, PropertyKeys.Text) is { } error && error.Contains("/It's/todo.md"));
        Eval("Files.Rename(\"/Other\", \"It's\")");
        Pump(() => _session.Bindings.ErrorFor(label, PropertyKeys.Text) is null);
    }

    [Fact]
    public void FilesChanged_is_one_event_for_many_changes_and_a_handlers_own_writes_end()
    {
        _world.ExecuteOrThrow(new BindBehaviorCommand(_world.RootId, SlotNames.FilesChanged, """
            var data = (MapValue)Event.Data!;
            if (data.Entries["path"].AsString() != "/log.txt")
                Files.AppendText("/log.txt", $"{data.Entries["count"]} {data.Entries["change"]} {data.Entries["path"]} {data.Entries["by"]};");
            else if (Files.Exists("/loop.txt"))
                Files.AppendText("/log.txt", "again;");
            """));
        _world.ExecuteOrThrow(new CreateFileCommand(null, "a.txt", _world.Contents.Add("x"u8.ToArray()), null, DateTimeOffset.UtcNow));
        _world.ExecuteOrThrow(new CreateFileCommand(null, "b.txt", _world.Contents.Add("x"u8.ToArray()), null, DateTimeOffset.UtcNow));
        string Log() => _world.Files.At("/log.txt") is { } log ? Encoding.UTF8.GetString(_world.Contents.ReadAll(log.Content!.Value)) : "";
        Pump(() => Log() == "2 created /a.txt user;");

        Eval("Files.WriteText(\"/loop.txt\", \"\")");
        Pump(() => _world.Diagnostics.Entries.Any(d => d.Message.Contains("Event chain exceeded")));
        Assert.Contains("again;", Log());
    }

    [Fact]
    public void An_app_has_the_worlds_files_as_far_as_filesAccess_says_at_every_moment()
    {
        Eval("Files.WriteText(\"/a.txt\", \"world\")");
        var instance = _apps.LaunchInstance(_app);
        var app = instance.Session;
        var label = Label(instance.World, "{file:/a.txt}");
        Pump(() => TextOf(instance.World, label) == "world");
        Eval("Files.WriteText(\"/a.txt\", \"by the app\")", app);
        Assert.Equal("by the app", Eval("Files.ReadText(\"/a.txt\")"));
        Assert.True(instance.World.Files.IsEmpty);

        Access(FileAccessLevels.Read);
        Assert.Equal("by the app", Eval("Files.ReadText(\"/a.txt\")", app));
        foreach (var write in new[] { "WriteText(\"/a.txt\", \"x\")", "Delete(\"/a.txt\")", "CreateFolder(\"/F\")", "Move(\"/a.txt\", \"/b.txt\")", "Rename(\"/a.txt\", \"b.txt\")", "Copy(\"/a.txt\", \"/b.txt\")" })
            Assert.Contains("filesAccess is read", Failure($"Files.{write}", app));

        Access(FileAccessLevels.None);
        foreach (var read in new[] { "ReadText(\"/a.txt\")", "Exists(\"/a.txt\")", "List()", "Get(\"/a.txt\")", "OpenRead(\"/a.txt\")", "WriteText(\"/a.txt\", \"x\")" })
            Assert.Contains("filesAccess is none", Failure($"Files.{read}", app));
        Pump(() => instance.Session.Bindings.ErrorFor(label, PropertyKeys.Text) is { } error && error.Contains("filesAccess is none"));

        Access(FileAccessLevels.Full);
        Pump(() => instance.Session.Bindings.ErrorFor(label, PropertyKeys.Text) is null);
        Assert.Equal("by the app", Eval("Files.ReadText(\"/a.txt\")"));
    }

    [Theory]
    [InlineData(FileAccessLevels.Full, true)]
    [InlineData(FileAccessLevels.Read, true)]
    [InlineData(FileAccessLevels.None, false)]
    public void An_app_hears_of_the_worlds_changes_only_when_it_may_read(string level, bool hears)
    {
        Access(level);
        var instance = _apps.LaunchInstance(_app);
        instance.World.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label, "Heard"));
        instance.World.ExecuteOrThrow(new BindBehaviorCommand(instance.World.RootId, SlotNames.FilesChanged,
            "World.Find<LabelObject>(\"Heard\").Text = ((MapValue)Event.Data!).Entries[\"path\"].AsString();"));
        _world.ExecuteOrThrow(new BindBehaviorCommand(_world.RootId, SlotNames.FilesChanged, "World.Create<LabelObject>(\"HostHeard\");"));
        Eval("Files.WriteText(\"/a.txt\", \"x\")");
        // The host's own event comes at least as late, so by then the app has heard if it ever will.
        Pump(() => _world.FindAll("HostHeard").Count > 0);
        var heard = instance.World.Find<Core.Handles.LabelObject>("Heard");
        if (hears)
            Pump(() => heard.Text == "/a.txt");
        else
        {
            Eval("1", instance.Session);
            Assert.NotEqual("/a.txt", heard.Text);
        }
    }

    [Fact]
    public void An_apps_own_files_travel_with_it_and_last_until_it_closes()
    {
        var inner = WorldRuntime.Restore(_world.GetSnapshot(_app).App!.World, _dispatcher, _world.Types);
        inner.Contents = _world.Contents;
        inner.ExecuteOrThrow(new CreateFileCommand(null, "template.txt", _world.Contents.Add("own"u8.ToArray()), "text", DateTimeOffset.UtcNow));
        _world.ExecuteOrThrow(new SetAppDocumentCommand(_app, new AppDocument(inner.CaptureSnapshot())));
        Access(FileAccessLevels.None);

        var first = _apps.LaunchInstance(_app);
        Assert.Equal("own", Eval("App.Files.ReadText(\"/template.txt\")", first.Session));
        Eval("App.Files.WriteText(\"/template.txt\", \"changed\")", first.Session);
        Assert.Equal("changed", Eval("App.Files.ReadText(\"/template.txt\")", first.Session));
        Assert.True(_world.Files.IsEmpty);
        Assert.Equal("own", Eval("App.Files.ReadText(\"/template.txt\")", _apps.LaunchInstance(_app).Session));
        Assert.Contains("aren't available", Failure("App.Files.List()"));
    }

    [Fact]
    public void Nothing_but_files_crosses_and_a_deleted_or_untrusted_app_gets_nothing()
    {
        // The access object offers no way to the world behind it.
        var members = typeof(WorldFileAccess).GetProperties().Select(p => p.PropertyType).Concat(typeof(WorldFileAccess).GetMethods().Select(m => m.ReturnType));
        Assert.DoesNotContain(members, t => t == typeof(WorldRuntime) || t == typeof(WorldSnapshot) || t == typeof(IContentStore));
        _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label, "HostOnly"));
        var instance = _apps.LaunchInstance(_app);
        Assert.Equal(0, Eval("World.FindAll(\"HostOnly\").Count", instance.Session));
        var access = instance.World.WorldFiles;

        _trusted = false;
        var untrusted = _apps.LaunchInstance(_app);
        Assert.Contains("trusted", Failure("Files.WriteText(\"/a.txt\", \"x\")", untrusted.Session));
        _world.ExecuteOrThrow(new DeleteCommand(_app));
        Assert.Equal(FileAccessLevel.None, access.Level);
        Assert.Throws<WorldFileException>(() => { _ = access.Files; });
    }
}
