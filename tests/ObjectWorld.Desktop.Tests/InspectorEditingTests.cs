using Avalonia.Input;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Editing references, lists, maps and long text from the inspector instead of scripts.</summary>
public sealed class InspectorEditingTests : IDisposable
{
    private sealed class TestTypes : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder)
        {
            builder.AddType(new ObjectTypeDefinition("t.conn", "Connection", isVisual: false, isUserCreatable: true, ContainmentKind.None, []));
            builder.AddType(new ObjectTypeDefinition("t.query", "Query", isVisual: false, isUserCreatable: true, ContainmentKind.None,
            [
                new PropertyDefinition("sql", ValueKind.String, WorldValue.Of("")) { Multiline = true },
                new PropertyDefinition("parameters", ValueKind.Map, WorldValue.Map([])),
                new PropertyDefinition("args", ValueKind.List, WorldValue.List()),
            ])
            {
                Capabilities = [DataSources.Capability],
                ReferenceSlots = [new("connection") { TargetTypes = ["t.conn"] }],
            });
            builder.AddType(new ObjectTypeDefinition("t.drop", "Drop", isVisual: false, isUserCreatable: true, ContainmentKind.None,
                [new PropertyDefinition("folder", ValueKind.String, WorldValue.Of("")) { PathHint = PathHint.Folder }]));
            builder.AddType(new ObjectTypeDefinition("t.viewer", "Viewer", isVisual: false, isUserCreatable: true, ContainmentKind.None, [])
            {
                ReferenceSlots = [DataSources.SourceSlot],
            });
        }
    }

    private readonly ShellViewModel _shell;

    public InspectorEditingTests()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("t", new TestTypes())]));
        _shell = new ShellViewModel(() => environment.CreateWorld());
    }

    public void Dispose() => _shell.World.Close();

    private InspectorViewModel Inspector => _shell.Inspector;
    private PropertyRow Row(string key) => Inspector.Properties.Single(r => r.Key == key);

    [Fact]
    public void ReferencePicker_OffersOnlySuitableTargets_AndSetsTheReference()
    {
        var conn = _shell.World.Create("t.conn", "Prod");
        _shell.World.Create("t.conn", "Staging");
        var query = _shell.World.Create("t.query", "Orders");
        _shell.World.Create("t.viewer", "Grid");
        _shell.SelectedId = query.Id;

        var slot = Assert.Single(Inspector.ReferenceSlots);
        Assert.Equal("connection", slot.Name);
        Assert.Null(slot.Target);
        Assert.Equal(["(none)", "Prod (t.conn)", "Staging (t.conn)"], slot.Candidates().Select(c => c.Display));

        Assert.True(slot.Set(conn.Id));
        Assert.Equal(conn.Id, query.GetReference("connection"));
        Assert.Equal(conn.Id, Inspector.ReferenceSlots[0].Target);
        Assert.Empty(Inspector.References); // declared slots aren't repeated as plain links

        Assert.True(slot.Set(null));
        Assert.Null(query.TryGetReference("connection"));
    }

    [Fact]
    public void SourceSlot_OffersDataSources_ByCapability()
    {
        var query = _shell.World.Create("t.query", "Orders");
        _shell.World.Create("t.conn", "Prod");
        var viewer = _shell.World.Create("t.viewer", "Grid");
        _shell.SelectedId = viewer.Id;

        var slot = Assert.Single(Inspector.ReferenceSlots);
        Assert.Equal(["(none)", "Orders (t.query)"], slot.Candidates().Select(c => c.Display));
        Assert.True(slot.Set(query.Id));
        Assert.Equal(query.Id, viewer.GetReference("source"));
    }

    [Fact]
    public void UndeclaredReferences_StillShowAsLinks()
    {
        var query = _shell.World.Create("t.query", "Orders");
        var other = _shell.World.Create("t.conn", "Other");
        query.SetReference("audit", other);
        _shell.SelectedId = query.Id;

        Assert.Equal("audit", Assert.Single(Inspector.References).Label);
    }

    [Fact]
    public void MapEditor_AddsTypedEntries_AndAppliesThemTogether()
    {
        var query = _shell.World.Create("t.query", "Orders");
        _shell.SelectedId = query.Id;
        var row = Row("parameters");
        var editor = row.Collection!;
        Assert.True(editor.IsMap);
        Assert.False(editor.IsDirty);

        var status = editor.Add();
        status.Key = "status";
        status.Text = "open";
        var limit = editor.Add();
        limit.Key = "limit";
        limit.Kind = CollectionEntryKind.Integer;
        limit.Text = "50";
        Assert.True(editor.IsDirty);
        Assert.Equal(WorldValue.Map([]), query.GetProperty("parameters")); // nothing applied yet

        Assert.Null(editor.TryBuild(out var value));
        Assert.True(row.CommitValue(value));
        var map = Assert.IsType<MapValue>(query.GetProperty("parameters"));
        Assert.Equal(WorldValue.Of("open"), map.Entries["status"]);
        Assert.Equal(WorldValue.Of(50L), map.Entries["limit"]);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void MapEditor_ReportsBadEntries_WithoutApplying()
    {
        var query = _shell.World.Create("t.query", "Orders");
        _shell.SelectedId = query.Id;
        var editor = Row("parameters").Collection!;

        var limit = editor.Add();
        limit.Key = "limit";
        limit.Kind = CollectionEntryKind.Integer;
        limit.Text = "lots";
        Assert.Contains("'limit'", editor.TryBuild(out _));
        Assert.Contains("whole number", editor.TryBuild(out _));

        limit.Text = "5";
        var dup = editor.Add();
        dup.Key = "limit";
        Assert.Contains("twice", editor.TryBuild(out _));

        dup.Key = " ";
        Assert.Contains("needs a name", editor.TryBuild(out _));
    }

    [Fact]
    public void MapEditor_FollowsScriptChanges_UnlessEditing()
    {
        var query = _shell.World.Create("t.query", "Orders");
        _shell.SelectedId = query.Id;
        var editor = Row("parameters").Collection!;

        query.SetProperty("parameters", WorldValue.Map([new("id", WorldValue.Of(7L)), new("when", WorldValue.Null)]));
        Assert.Equal(["id", "when"], editor.Entries.Select(e => e.Key));
        Assert.Equal([CollectionEntryKind.Integer, CollectionEntryKind.Null], editor.Entries.Select(e => e.Kind));

        editor.Entries[0].Text = "8"; // pending edit
        query.SetProperty("parameters", WorldValue.Map([new("other", WorldValue.Of("x"))]));
        Assert.Equal("8", editor.Entries[0].Text);

        editor.Revert();
        Assert.Equal(["other"], editor.Entries.Select(e => e.Key));
    }

    [Fact]
    public void ListEditor_KeepsNestedValues()
    {
        var query = _shell.World.Create("t.query", "Orders");
        var nested = WorldValue.List(WorldValue.Of(1L), WorldValue.Of(2L));
        query.SetProperty("args", WorldValue.List(WorldValue.Of("user:*"), nested));
        _shell.SelectedId = query.Id;
        var row = Row("args");
        var editor = row.Collection!;
        Assert.False(editor.IsMap);
        Assert.Equal([true, false], editor.Entries.Select(e => e.IsEditable));

        editor.Entries[0].Text = "order:*";
        editor.Add().Text = "COUNT";
        Assert.Null(editor.TryBuild(out var value));
        Assert.True(row.CommitValue(value));
        Assert.Equal(WorldValue.List(WorldValue.Of("order:*"), nested, WorldValue.Of("COUNT")), query.GetProperty("args"));

        editor.Remove(editor.Entries[1]);
        Assert.Null(editor.TryBuild(out value));
        Assert.True(row.CommitValue(value));
        Assert.Equal(WorldValue.List(WorldValue.Of("order:*"), WorldValue.Of("COUNT")), query.GetProperty("args"));
    }

    [Fact]
    public void MultilineProperty_IsFlagged_AndKeepsNewlines()
    {
        var query = _shell.World.Create("t.query", "Orders");
        _shell.SelectedId = query.Id;
        var sql = Row("sql");
        Assert.True(sql.IsMultiline);
        Assert.False(Row("parameters").IsMultiline);

        sql.Text = "select *\nfrom orders\nwhere status = @status";
        Assert.True(sql.Commit());
        Assert.Equal("select *\nfrom orders\nwhere status = @status", query.GetProperty("sql").AsString());
    }

    [Fact]
    public async Task PathProperties_BrowseForAFileOrFolder_AndCommitTheChoice()
    {
        var scratch = Path.Combine(Path.GetTempPath(), "objectworld-tests", "browse", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            var dialogs = new FakeDialogs();
            var image = _shell.World.Create(TypeKeys.Image, "Logo");
            _shell.SelectedId = image.Id;
            var path = Row(PropertyKeys.Path);
            Assert.Equal(PathHint.File, path.PathHint);
            Assert.Equal(BuiltInTypes.ImageFileFilter, path.FileFilter);

            path.Text = Path.Combine(scratch, "old.png"); // the file needn't exist; its folder does
            dialogs.OpenPaths.Enqueue(Path.Combine(scratch, "new.png"));
            Assert.True(await path.BrowseAsync(dialogs));
            Assert.Equal(Path.Combine(scratch, "new.png"), image.GetProperty(PropertyKeys.Path).AsString());
            Assert.Equal(("Choose a file for Path", BuiltInTypes.ImageFileFilter, scratch), dialogs.PathPicks[^1]);

            Assert.False(await path.BrowseAsync(dialogs)); // cancelled
            Assert.Equal(Path.Combine(scratch, "new.png"), image.GetProperty(PropertyKeys.Path).AsString());

            var drop = _shell.World.Create("t.drop", "Drop");
            _shell.SelectedId = drop.Id;
            Row("folder").Text = scratch;
            dialogs.OpenPaths.Enqueue(scratch);
            Assert.True(await Row("folder").BrowseAsync(dialogs));
            Assert.Equal(("Choose a folder for Folder", (string?)null, scratch), dialogs.PathPicks[^1]);
            Assert.Null(PropertyRow.StartDirectory(@"relative\x.png", PathHint.File));
            Assert.Null(PropertyRow.StartDirectory(Path.Combine(scratch, "missing", "x.png"), PathHint.File));
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    [AvaloniaFact]
    public void View_ShowsBrowse_OnPathProperties_WhenItHasDialogs()
    {
        var image = _shell.World.Create(TypeKeys.Image, "Logo");
        var dialogs = new FakeDialogs();
        dialogs.OpenPaths.Enqueue(@"C:\pictures\logo.png");
        var view = new InspectorView(_shell.Inspector, dialogs);
        _shell.SelectedId = image.Id;

        var browse = view.GetLogicalDescendants().OfType<Button>().Single(b => (string?)b.Content == "Browse…");
        browse.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(@"C:\pictures\logo.png", image.GetProperty(PropertyKeys.Path).AsString());

        var plain = new InspectorView(_shell.Inspector); // hosts without dialogs, as in tests
        Assert.DoesNotContain(plain.GetLogicalDescendants().OfType<Button>(), b => (string?)b.Content == "Browse…");
    }

    [AvaloniaFact]
    public void LongText_IsACodeEditor_CtrlEnterApplies_EscapeReverts()
    {
        var query = _shell.World.Create("t.query", "Orders");
        var view = new InspectorView(_shell.Inspector);
        var window = new Window { Content = view, Width = 500, Height = 800 };
        window.Show();
        _shell.SelectedId = query.Id;
        window.UpdateLayout(); // applies the editors' templates, so a key press routes through them
        var sql = view.GetLogicalDescendants().OfType<ObjectWorld.Desktop.Views.Code.CodeEditor>().Single(e => Avalonia.Automation.AutomationProperties.GetName(e) == "sql");

        static void Press(ObjectWorld.Desktop.Views.Code.CodeEditor editor, Key key, KeyModifiers modifiers) =>
            editor.TextArea.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });

        sql.Text = "select 1";
        Press(sql, Key.Enter, KeyModifiers.Control);
        Assert.Equal("select 1", query.GetProperty("sql").AsString());
        Assert.Equal("select 1", sql.Text); // no newline added

        sql.Text = "select 2";
        Press(sql, Key.Escape, KeyModifiers.None);
        Assert.Equal("select 1", sql.Text);
        Assert.Equal("select 1", query.GetProperty("sql").AsString());
        window.Close();
    }

    [AvaloniaFact]
    public void View_BuildsPickersAndEditors_AndPickingSetsTheReference()
    {
        var conn = _shell.World.Create("t.conn", "Prod");
        var query = _shell.World.Create("t.query", "Orders");
        query.SetProperty("parameters", WorldValue.Map([new("status", WorldValue.Of("open"))]));
        var view = new InspectorView(_shell.Inspector);
        _shell.SelectedId = query.Id;

        var controls = view.GetLogicalDescendants().ToList();
        Assert.Contains(controls.OfType<ObjectWorld.Desktop.Views.Code.CodeEditor>(), t => t.Text == ""); // sql, in a code editor
        Assert.Contains(controls.OfType<TextBox>(), t => t.Text == "status");
        Assert.Contains(controls.OfType<Button>(), b => (string?)b.Content == "Add entry");
        Assert.Contains(controls.OfType<Button>(), b => (string?)b.Content == "Add item");

        var picker = controls.OfType<ComboBox>().Single(c => c.SelectedItem is ReferenceCandidate);
        picker.SelectedItem = picker.Items.OfType<ReferenceCandidate>().Single(c => c.Id == conn.Id);
        Assert.Equal(conn.Id, query.GetReference("connection"));
    }

    [AvaloniaFact]
    public void View_GroupsRowsIntoSections_WithAHeaderAndHelpText()
    {
        var query = _shell.World.Create("t.query", "Orders");
        var view = new InspectorView(_shell.Inspector);
        var window = new Window { Content = view, Width = 400, Height = 600 };
        window.Show();
        _shell.SelectedId = query.Id;

        Assert.Contains(InspectorSections.Content, view.Sections.Keys);
        Assert.Contains(InspectorSections.Data, view.Sections.Keys); // the connection picker
        Assert.True(view.Sections[InspectorSections.Content].IsExpanded);
        Assert.False(view.Sections[InspectorSections.Advanced].IsExpanded); // ID and type key, out of the way
        Assert.DoesNotContain(InspectorSections.Layout, view.Sections.Keys); // nonvisual: no geometry

        var texts = view.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Parameters", texts); // readable label, not "parameters"
        Assert.Contains(texts, t => t?.StartsWith("ID: ") == true);

        // The name is edited in the header.
        var name = view.GetLogicalDescendants().OfType<TextBox>().First();
        Assert.Equal("Orders", name.Text);
        name.Text = "Open orders";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal("Open orders", _shell.Inspector.NameRow!.Text);
        _shell.Inspector.NameRow!.Commit();
        Assert.Equal("Open orders", _shell.World.GetSnapshot(query.Id).Name);

        // Collapsing a section is remembered for the next object.
        view.Sections[InspectorSections.Data].IsExpanded = false;
        var other = _shell.World.Create("t.query", "Other");
        _shell.SelectedId = other.Id;
        Assert.False(view.Sections[InspectorSections.Data].IsExpanded);
        view.Sections[InspectorSections.Data].IsExpanded = true;
        window.Close();
    }

    [Fact]
    public void SchemaRejects_DuplicateSlots_AndMultilineNonStrings()
    {
        Assert.Throws<ArgumentException>(() => new ObjectTypeDefinition("t.x", "X", false, true, ContainmentKind.None, [])
        {
            ReferenceSlots = [new("a"), new("a")],
        });
        Assert.Throws<ArgumentException>(() => new PropertyDefinition("n", ValueKind.Int, WorldValue.Of(0L)) { Multiline = true });
        Assert.Throws<ArgumentException>(() => new PropertyDefinition("n", ValueKind.Int, WorldValue.Of(0L)) { PathHint = PathHint.File });
    }
}
