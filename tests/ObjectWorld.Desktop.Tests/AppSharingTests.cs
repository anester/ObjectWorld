using Avalonia.Controls;
using Avalonia.LogicalTree;
using System.Text;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 16: saving apps to the library, inserting, importing, exporting and updating.</summary>
public class AppSharingTests : IDisposable
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly Views.MainWindow _window;
    private readonly FakeDialogs _dialogs = new();
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "ow-appshare-" + Guid.NewGuid().ToString("N"));

    public AppSharingTests()
    {
        Directory.CreateDirectory(_temp);
        var scripting = new ScriptingViewModel(_shell, TestApp.Compiler);
        _window = new Views.MainWindow(_shell, scripting, Rendering.RendererRegistry.CreateBuiltIn(),
            TestApp.CreateDocument(_shell, scripting, dialogs: _dialogs));
        _window.Show();
        Assert.True(_window.Document.New());
        Pump();
    }

    public void Dispose()
    {
        _window.CloseAndFlush();
        Directory.Delete(_temp, recursive: true);
    }

    private AppSharingViewModel Apps => _window.Apps;

    private static void Pump() => Dispatcher.UIThread.RunJobs();

    /// <summary>An app with a button whose behavior is <paramref name="behavior"/>, in the open world.</summary>
    private ObjectId NewApp(string title, string behavior)
    {
        var app = _shell.CreateFromPalette(TypeKeys.App).ObjectId!.Value;
        Assert.True(_shell.Run(new SetPropertyCommand(app, PropertyKeys.Title, WorldValue.Of(title))).Succeeded);
        SetBehavior(app, behavior);
        return app;
    }

    private void SetBehavior(ObjectId app, string behavior)
    {
        var document = _shell.World.GetSnapshot(app).App!;
        var inner = WorldRuntime.Restore(document.World, _shell.World.Dispatcher, _shell.World.Types);
        var button = inner.CaptureSnapshot().Objects.Values.FirstOrDefault(o => o.TypeKey == TypeKeys.Button)?.Id
            ?? inner.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Button, "Go")).ObjectId!.Value;
        inner.ExecuteOrThrow(new BindBehaviorCommand(button, SlotNames.Click, behavior));
        Assert.True(_shell.Run(new SetAppDocumentCommand(app, document with { World = inner.CaptureSnapshot() })).Succeeded);
    }

    private ObjectSnapshot Snap(ObjectId id) => _shell.World.GetSnapshot(id);

    private static bool AnyBehavior(ObjectSnapshot app, Func<BehaviorRecord, bool> test) =>
        app.App!.World.Objects.Values.Any(o => o.Behaviors.Values.Any(test));

    [AvaloniaFact]
    public void SaveToLibrary_RaisesTheVersion_AndMarksTheWorldsCopy()
    {
        var app = NewApp("Notes", "Print(1);");
        var first = Apps.SaveToLibrary(app)!;
        Assert.Equal(1, first.Version);
        Assert.Equal(first.AppId.ToString(), Snap(app).GetProperty(PropertyKeys.LibraryId).AsString());
        Assert.Equal(1, Snap(app).GetProperty(PropertyKeys.LibraryVersion).AsInt());

        SetBehavior(app, "Print(2);");
        var second = Apps.SaveToLibrary(app)!;
        Assert.Equal((first.AppId, 2), (second.AppId, second.Version));
        Assert.Single(Apps.Library.List());
        Assert.StartsWith(Path.Combine(_window.Document.Library.Root, "Apps"), second.Path);
    }

    [AvaloniaFact]
    public void Insert_AddsACopyWithALauncher_OneUndoStep_BehaviorsOnForTheOwnLibrary()
    {
        var app = NewApp("Notes", "Print(1);");
        var entry = Apps.SaveToLibrary(app)!;

        var result = Apps.Insert(entry)!;
        var added = Snap(result.App);
        Assert.NotEqual(app, result.App);
        Assert.Equal("Notes", added.GetProperty(PropertyKeys.Title).AsString());
        Assert.True(AnyBehavior(added, b => b.Enabled && b.Source == "Print(1);"));
        Assert.False(result.BehaviorsDisabled);
        var launcher = _shell.World.CaptureSnapshot().Objects.Values.Single(o => o.TypeKey == TypeKeys.AppLauncher && o.References.Values.Contains(result.App));
        Assert.NotNull(launcher);

        Assert.True(_shell.History.Undo());
        Assert.False(_shell.World.Contains(result.App));
        Assert.DoesNotContain(_shell.World.CaptureSnapshot().Objects.Values, o => o.TypeKey == TypeKeys.AppLauncher && o.References.Values.Contains(result.App));
    }

    [AvaloniaFact]
    public async Task ImportedApps_ArriveWithBehaviorsDisabled_AndExportRoundTrips()
    {
        var app = NewApp("Notes", "Print(1);");
        var entry = Apps.SaveToLibrary(app)!;
        var file = Path.Combine(_temp, "Notes.oapp.json");
        _dialogs.SavePaths.Enqueue(file);
        Assert.True(await Apps.ExportAsync(entry));
        Assert.True(File.Exists(file));

        Apps.Library.Delete(entry.AppId);
        _dialogs.OpenPaths.Enqueue(file);
        var imported = (await Apps.ImportAsync())!;
        Assert.False(imported.IsOwn);

        var result = Apps.Insert(imported)!;
        Assert.True(result.BehaviorsDisabled);
        Assert.False(AnyBehavior(Snap(result.App), b => b.Enabled));
    }

    [AvaloniaFact]
    public async Task ABadImport_ShowsAnError_AndAddsNothing()
    {
        var junk = Path.Combine(_temp, "junk.oapp.json");
        File.WriteAllText(junk, "{}");
        _dialogs.OpenPaths.Enqueue(junk);
        Assert.Null(await Apps.ImportAsync());
        Assert.Single(_dialogs.Errors);
        Assert.Empty(Apps.Library.List());
    }

    [AvaloniaFact]
    public void TheWorldsSharedCode_TravelsInsideTheApp_AndNothingElseOfTheWorldDoes()
    {
        _shell.World.Create<Core.Handles.LabelObject>("HostOnlyLabel");
        var variable = _shell.World.Create<Core.Handles.VariableObject>("HostOnlyVariable");
        Assert.NotNull(variable);
        Assert.True(_shell.Run(new SetCodeFilesCommand([new CodeFile("Util", "public static class Util { public static int One() => 1; }")])).Succeeded);
        var app = NewApp("Notes", "Print(Util.One());");
        var entry = Apps.SaveToLibrary(app)!;

        var text = Encoding.UTF8.GetString(File.ReadAllBytes(entry.Path));
        Assert.Contains("public static class Util", text);
        Assert.DoesNotContain("HostOnlyLabel", text);
        Assert.DoesNotContain("HostOnlyVariable", text);

        // In another world the app works on its own copy of the code and the world's code stays empty.
        Assert.True(_window.Document.New());
        Pump();
        var result = Apps.Insert(entry)!;
        Assert.Equal(["Util"], Snap(result.App).App!.World.Root.Code.Select(c => c.Name));
        Assert.True(_shell.World.GetSnapshot(_shell.World.RootId).Code.IsEmpty);
        Assert.DoesNotContain(Snap(result.App).App!.World.Objects.Values, o => o.References.Values.Any(r => _shell.World.Contains(r) && !Snap(result.App).App!.World.Objects.ContainsKey(r)));
    }

    [AvaloniaFact]
    public void Insert_CreatesMissingQueues_AndSaysWhichSecretsAreMissing()
    {
        _shell.Run(new CreateObjectCommand(TypeKeys.Queue, "events", InitialProperties: new Dictionary<string, WorldValue>
        {
            [PropertyKeys.QueueType] = WorldValue.Of(QueueTypes.Stream),
        }));
        var app = NewApp("Notes", "var k = Secrets.Get(\"api-key\"); Bus.Publish(\"events\", 1); Bus.Publish(\"orders\", 2);");
        var entry = Apps.SaveToLibrary(app)!;

        Assert.True(_window.Document.New());
        Pump();
        var result = Apps.Insert(entry)!;
        Assert.Equal(["api-key"], result.MissingSecrets);
        Assert.Equal(["events", "orders"], result.CreatedQueues.Order());
        var queues = _shell.World.CaptureSnapshot().Objects.Values.Where(o => o.TypeKey == TypeKeys.Queue).ToDictionary(o => o.Name!, o => o.GetProperty(PropertyKeys.QueueType).AsString());
        Assert.Equal(QueueTypes.Stream, queues["events"]);
        Assert.Equal(QueueTypes.Standard, queues["orders"]);
        Assert.Contains("api-key", _shell.StatusMessage);
    }

    [AvaloniaFact]
    public async Task Update_ReplacesTheContents_KeepsLauncherAndWindowSettings_AndUndoes()
    {
        var app = NewApp("Notes", "Print(1);");
        var v1 = Apps.SaveToLibrary(app)!;
        var copy = Apps.Insert(v1)!.App;
        Assert.True(_shell.Run(new SetPropertyCommand(copy, PropertyKeys.WindowWidth, WorldValue.Of(777.0))).Succeeded);
        Assert.False(Apps.UpdateInfo(copy)!.Newer);

        SetBehavior(app, "Print(2);");
        Apps.SaveToLibrary(app);
        var info = Apps.UpdateInfo(copy)!;
        Assert.True(info.Newer);
        Assert.False(info.Edited);

        Assert.True(await Apps.UpdateAsync(copy));
        Assert.True(AnyBehavior(Snap(copy), b => b.Source == "Print(2);"));
        Assert.Equal(2, Snap(copy).GetProperty(PropertyKeys.LibraryVersion).AsInt());
        Assert.Equal(777.0, Snap(copy).GetProperty(PropertyKeys.WindowWidth).AsDouble());
        Assert.Contains(_shell.World.CaptureSnapshot().Objects.Values, o => o.TypeKey == TypeKeys.AppLauncher && o.References.Values.Contains(copy));
        Assert.False(Apps.UpdateInfo(copy)!.Newer);

        Assert.True(_shell.History.Undo());
        Assert.True(AnyBehavior(Snap(copy), b => b.Source == "Print(1);"));
        Assert.Equal(1, Snap(copy).GetProperty(PropertyKeys.LibraryVersion).AsInt());
    }

    [AvaloniaFact]
    public async Task Update_OfAnEditedCopy_AsksFirst_AndDecliningChangesNothing()
    {
        var app = NewApp("Notes", "Print(1);");
        var v1 = Apps.SaveToLibrary(app)!;
        var copy = Apps.Insert(v1)!.App;
        SetBehavior(copy, "Print(\"my edit\");");
        SetBehavior(app, "Print(2);");
        Apps.SaveToLibrary(app);

        Assert.True(Apps.UpdateInfo(copy)!.Edited);
        _dialogs.Confirms.Enqueue(false);
        Assert.False(await Apps.UpdateAsync(copy));
        Assert.True(AnyBehavior(Snap(copy), b => b.Source == "Print(\"my edit\");"));

        _dialogs.Confirms.Enqueue(true);
        Assert.True(await Apps.UpdateAsync(copy));
        Assert.True(AnyBehavior(Snap(copy), b => b.Source == "Print(2);"));
    }

    [AvaloniaFact]
    public void TheInspector_OffersSaveToLibrary_AndUpdateWhenThereIsANewerVersion()
    {
        var app = NewApp("Notes", "Print(1);");
        var v1 = Apps.SaveToLibrary(app)!;
        var copy = Apps.Insert(v1)!.App;
        _shell.SelectedId = copy;
        Assert.Contains("Save to library", _shell.Inspector.Actions.Select(a => a.Label));
        Assert.DoesNotContain(_shell.Inspector.Actions, a => a.Label.StartsWith("Update"));

        SetBehavior(app, "Print(2);");
        Apps.SaveToLibrary(app);
        _shell.SelectedId = app;
        _shell.SelectedId = copy;
        Assert.Contains("Update to version 2", _shell.Inspector.Actions.Select(a => a.Label));
    }

    [AvaloniaFact]
    public void TheLibraryWindow_ListsSavedApps_AndInsertsTheSelectedOne()
    {
        var empty = new Views.AppLibraryWindow(Apps);
        empty.Show();
        Assert.Empty(empty.GetLogicalDescendants().OfType<ListBox>().Single().ItemsSource!.Cast<object>());
        empty.Close();

        var app = NewApp("Notes", "Print(1);");
        Apps.SaveToLibrary(app);
        var window = new Views.AppLibraryWindow(Apps);
        window.Show();
        var list = window.GetLogicalDescendants().OfType<ListBox>().Single();
        Assert.Single(list.ItemsSource!.Cast<object>());
        list.SelectedIndex = 0;
        var insert = window.GetLogicalDescendants().OfType<Button>().Single(b => (string?)b.Content == "Insert into this world");
        Assert.True(insert.IsEnabled);
        var before = _shell.World.CaptureSnapshot().Objects.Count;
        insert.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert.Equal(before + 2, _shell.World.CaptureSnapshot().Objects.Count); // the app and its launcher
        Assert.Equal("App library…", _window.Ribbon.Find("apps.library")?.Label);
    }
}
