using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>
/// The document workspace sample (samples/document-workspace.oworld.json): a launcher to create, open and delete
/// documents, each shown in a window of its own, from a pool of eight. Made-up content only.
/// Regenerate with OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class DocumentWorkspaceSampleTests
{
    private const int Pool = 8;

    private static readonly Lazy<WorldEnvironment> Environment = new(() => new WorldEnvironment(new ManualDispatcher(),
        ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source])));

    private static ObjectId Id(int n) => new(Guid.Parse($"d0c5a000-0000-4000-8000-{n:D12}"));

    // The part of each script that finds a window for a document, shown once and used by New and Open.
    private const string OpenDocument = """
        void OpenDocument(DocumentObject doc)
        {
            var status = World.Find<LabelObject>("Status");
            DocumentEditorObject? slot = null;
            for (var i = 1; i <= 8; i++)
            {
                var editor = World.Find<DocumentEditorObject>($"Doc{i}Editor");
                if (editor.Document == doc.Id) { slot = editor; break; }
            }
            for (var i = 1; slot is null && i <= 8; i++)
            {
                var editor = World.Find<DocumentEditorObject>($"Doc{i}Editor");
                if (editor.Document is null) slot = editor;
            }
            for (var i = 1; slot is null && i <= 8; i++)
            {
                var editor = World.Find<DocumentEditorObject>($"Doc{i}Editor");
                if (!World.Find<WindowObject>($"Doc{i}").Visible) slot = editor;
            }
            if (slot is null)
            {
                status.Text = "Eight documents are open. Close one of the windows first.";
                return;
            }
            var window = World.Get<WindowObject>(slot.ParentId!.Value);
            slot.SetReference("document", doc);
            window.Title = $"{doc.Name} ({doc.Kind})";
            window.WindowState = "normal";
            window.Show();
            status.Text = $"Opened {doc.Name}.";
        }

        void ListDocuments()
        {
            var rows = World.ListObjects().OfType<DocumentObject>().OrderBy(d => d.Name).Select(d => $"{d.Name},{d.Kind}");
            World.Find<TextTableObject>("Index").Csv = "name,kind\n" + string.Join("\n", rows);
        }
        """;

    private static string Script(string body) => (OpenDocument + "\n\n" + body).ReplaceLineEndings("\n");

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("d0c5a000-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Add(int id, string type, string name, int? parent, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, ParentId: parent is { } p ? Id(p) : null, Id: Id(id),
                InitialProperties: props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));
        void Place(int id, string type, string name, int? parent, double x, double y, double width, double height, params (string Key, object Value)[] props) =>
            Add(id, type, name, parent, [(PropertyKeys.X, x), (PropertyKeys.Y, y), (PropertyKeys.Width, width), (PropertyKeys.Height, height), .. props]);
        void Behave(int on, string slot, string source) => world.ExecuteOrThrow(new BindBehaviorCommand(Id(on), slot, source));

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("Document workspace")));

        // What the launcher lists: rebuilt by its buttons whenever a document is made or removed.
        Add(10, TypeKeys.TextTable, "Index", null, ("csv", "name,kind\nShopping,table\nWelcome,markdown"));
        Add(11, TypeKeys.Document, "Welcome", null, ("kind", "markdown"),
            ("content", "# Welcome\n\nEach document opens in a window of its own.\n\n- Make one with **New document**\n- Close its window to put it away\n- **Open** brings it back, exactly as you left it\n\nEverything is saved with the world a few seconds after you stop typing.\n"));
        Add(12, TypeKeys.Document, "Shopping", null, ("kind", "table"),
            ("columns", "item:text\nqty:number\nbought:bool"),
            ("content", "Tea,2,false\nBiscuits,1,true\nMilk,3,false\n"));

        // The launcher.
        Place(20, TypeKeys.Window, "Documents", null, 20, 20, 340, 440, (PropertyKeys.Title, "Documents"), ("canClose", false));
        Place(21, TypeKeys.Label, "NewHeading", 20, 16, 12, 300, 22, (PropertyKeys.Text, "New document"));
        Place(22, TypeKeys.TextBox, "NewName", 20, 16, 38, 308, 30, (PropertyKeys.Placeholder, "Name"));
        Place(23, TypeKeys.Dropdown, "NewKind", 20, 16, 74, 190, 30, (PropertyKeys.Selected, "markdown"));
        world.ExecuteOrThrow(new SetPropertyCommand(Id(23), PropertyKeys.Items, WorldValue.List(
            new[] { "text", "markdown", "html", "xml", "table" }.Select(WorldValue.Of))));
        Place(24, TypeKeys.Button, "New", 20, 218, 74, 106, 30, (PropertyKeys.Text, "Create"));
        Place(25, TypeKeys.Label, "ListHeading", 20, 16, 120, 300, 22, (PropertyKeys.Text, "Your documents"));
        Place(26, TypeKeys.List, "DocList", 20, 16, 146, 308, 190, (PropertyKeys.Column, "name"));
        world.ExecuteOrThrow(new SetReferenceCommand(Id(26), "source", Id(10)));
        Place(27, TypeKeys.Button, "Open", 20, 16, 346, 100, 30, (PropertyKeys.Text, "Open"));
        Place(28, TypeKeys.Button, "Delete", 20, 124, 346, 100, 30, (PropertyKeys.Text, "Delete"));
        Place(29, TypeKeys.Label, "Status", 20, 16, 384, 308, 22, (PropertyKeys.Text, "Pick a document, or make a new one."));

        Behave(24, SlotNames.Click, Script("""
            var status = World.Find<LabelObject>("Status");
            var name = World.Find<TextBoxObject>("NewName").Text.Trim();
            var kind = World.Find<DropdownObject>("NewKind").Selected;
            if (name.Length == 0) { status.Text = "Give the document a name."; return; }
            if (name.IndexOfAny([',', '"', '\n', '\r']) >= 0) { status.Text = "A name can't hold commas, quotes or line breaks."; return; }
            if (World.FindAll(name).Count > 0) { status.Text = $"The name '{name}' is already used."; return; }
            var doc = World.Create<DocumentObject>(name);
            doc.Kind = kind == "" ? "markdown" : kind;
            if (doc.Kind == "table") doc.Columns = "item:text\nnote:text";
            ListDocuments();
            World.Find<ListObject>("DocList").Selected = name;
            World.Find<TextBoxObject>("NewName").Text = "";
            OpenDocument(doc);
            """));
        Behave(27, SlotNames.Click, Script("""
            var status = World.Find<LabelObject>("Status");
            var name = World.Find<ListObject>("DocList").Selected;
            if (name == "") { status.Text = "Pick a document in the list first."; return; }
            OpenDocument(World.Find<DocumentObject>(name));
            """));
        Behave(28, SlotNames.Click, Script("""
            var status = World.Find<LabelObject>("Status");
            var list = World.Find<ListObject>("DocList");
            if (list.Selected == "") { status.Text = "Pick a document in the list first."; return; }
            var doc = World.Find<DocumentObject>(list.Selected);
            for (var i = 1; i <= 8; i++)
            {
                var editor = World.Find<DocumentEditorObject>($"Doc{i}Editor");
                if (editor.Document != doc.Id) continue;
                editor.ClearReference("document");
                var window = World.Find<WindowObject>($"Doc{i}");
                window.Visible = false;
                window.Title = "Free";
            }
            var name = doc.Name;
            World.Delete(doc.Id);
            list.Selected = "";
            ListDocuments();
            status.Text = $"Deleted {name}. An earlier version of the world brings it back.";
            """));

        // The pool: one window with one editor each, closed until a document takes it.
        for (var i = 1; i <= Pool; i++)
        {
            Place(40 + i * 2, TypeKeys.Window, $"Doc{i}", null, 380 + 28 * (i - 1), 20 + 28 * (i - 1), 520, 400,
                (PropertyKeys.Title, "Free"), (PropertyKeys.Visible, false));
            Add(41 + i * 2, TypeKeys.DocumentEditor, $"Doc{i}Editor", 40 + i * 2, (PropertyKeys.Dock, DockModes.Fill));
        }
        // Welcome starts open, so the sample shows what a document window looks like.
        world.ExecuteOrThrow(new SetReferenceCommand(Id(43), "document", Id(11)));
        world.ExecuteOrThrow(new SetPropertiesCommand(Id(42), new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Title] = WorldValue.Of("Welcome (markdown)"),
            [PropertyKeys.Visible] = WorldValue.Of(true),
        }));
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types);
    }

    private static string SamplePath() => Path.Combine(SampleWorldTests.RepoRoot(), "samples", "document-workspace.oworld.json");

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/document-workspace.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(SamplePath()));
    }

    private static (ViewModels.ShellViewModel Shell, ViewModels.ScriptingViewModel Scripting) Open()
    {
        var loaded = WorldDocumentSerializer.Deserialize(File.ReadAllBytes(SamplePath()), Environment.Value.Catalog.CreateTypeRegistry);
        Assert.Empty(loaded.Warnings);
        var shell = TestApp.CreateShell();
        var scripting = new ViewModels.ScriptingViewModel(shell, TestApp.Compiler);
        shell.ReplaceWorld(WorldRuntime.Restore(loaded.Snapshot, shell.Dispatcher(), loaded.Registry), trusted: false);
        scripting.TrustWorld();
        return (shell, scripting);
    }

    private static void Click(ViewModels.ShellViewModel shell, string button) =>
        shell.RaiseObjectEvent(shell.World.Find(button).Id, SlotNames.Click);

    [Fact]
    public void Sample_MakesOpensAndDeletesDocuments_EachInItsOwnWindow()
    {
        var (shell, scripting) = Open();
        using var _ = scripting;
        var world = shell.World;
        string[] Shown() => [.. Enumerable.Range(1, Pool).Select(i => world.Find<WindowObject>($"Doc{i}")).Where(w => w.Visible).Select(w => w.Title)];

        Assert.Equal(["Welcome (markdown)"], Shown());

        // New: a document of the chosen kind, in a window.
        world.Find<TextBoxObject>("NewName").Text = "Plan";
        world.Find<DropdownObject>("NewKind").Selected = "table";
        Click(shell, "New");
        shell.PumpUntil(() => Shown().Contains("Plan (table)"));
        var plan = world.Find<DocumentObject>("Plan");
        Assert.Equal("table", plan.Kind);
        Assert.Contains("Plan,table", world.Find<TextTableObject>("Index").Csv);
        Assert.Equal("", world.Find<TextBoxObject>("NewName").Text);

        // A name already used is refused, and nothing is made.
        world.Find<TextBoxObject>("NewName").Text = "Plan";
        Click(shell, "New");
        shell.PumpUntil(() => world.Find<LabelObject>("Status").Text.Contains("already used"));
        Assert.Single(world.ListObjects().OfType<DocumentObject>(), d => d.Name == "Plan");

        // Close its window (hide), then Open brings the same document back.
        var planWindow = Enumerable.Range(1, Pool).Select(i => world.Find<WindowObject>($"Doc{i}")).Single(w => w.Title == "Plan (table)");
        planWindow.Visible = false;
        world.Find<ListObject>("DocList").Selected = "Plan";
        Click(shell, "Open");
        shell.PumpUntil(() => Shown().Contains("Plan (table)"));
        Assert.Equal(2, Shown().Length);

        // Another document opens in a different window.
        world.Find<ListObject>("DocList").Selected = "Shopping";
        Click(shell, "Open");
        shell.PumpUntil(() => Shown().Contains("Shopping (table)"));
        Assert.Equal(3, Shown().Length);

        // Delete removes the document and frees its window.
        world.Find<ListObject>("DocList").Selected = "Plan";
        Click(shell, "Delete");
        // The script deletes, then rebuilds the index and sets the status: wait for the whole of it.
        shell.PumpUntil(() => world.Find<LabelObject>("Status").Text.StartsWith("Deleted Plan"));
        Assert.DoesNotContain("Plan (table)", Shown());
        Assert.DoesNotContain("Plan,table", world.Find<TextTableObject>("Index").Csv);
    }

    [Fact]
    public void Sample_SaysSo_WhenEveryWindowIsInUse()
    {
        var (shell, scripting) = Open();
        using var _ = scripting;
        var world = shell.World;
        for (var i = 1; i <= Pool; i++)
        {
            world.Find<LabelObject>("Status").Text = "";
            world.Find<TextBoxObject>("NewName").Text = $"Note{i}";
            Click(shell, "New");
            shell.PumpUntil(() => world.Find<LabelObject>("Status").Text != "");
        }
        // Welcome held one window, so the eighth new document found none free.
        Assert.StartsWith("Eight documents are open", world.Find<LabelObject>("Status").Text);
        Assert.Equal(Pool, Enumerable.Range(1, Pool).Count(i => world.Find<WindowObject>($"Doc{i}").Visible));
    }

    [Fact]
    public void Sample_BadNames_AreRefused()
    {
        var (shell, scripting) = Open();
        using var _ = scripting;
        var world = shell.World;
        world.Find<TextBoxObject>("NewName").Text = "   ";
        Click(shell, "New");
        shell.PumpUntil(() => world.Find<LabelObject>("Status").Text == "Give the document a name.");
        world.Find<TextBoxObject>("NewName").Text = "a,b";
        Click(shell, "New");
        shell.PumpUntil(() => world.Find<LabelObject>("Status").Text.StartsWith("A name can't"));
        Assert.Equal(2, world.ListObjects().OfType<DocumentObject>().Count());
    }
}
