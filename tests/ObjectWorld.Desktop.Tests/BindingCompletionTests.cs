using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Hosting;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 22 §1: what the Bind… prompt suggests, and how its list behaves.</summary>
public sealed class BindingCompletionTests : IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly ScriptingViewModel _scripting;

    public BindingCompletionTests()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]));
        _shell = new ShellViewModel(() => environment.CreateWorld());
        // Gives the data sources their runtimes.
        _scripting = new ScriptingViewModel(_shell, environment.CreateCompiler(), catalog: environment.Catalog);
    }

    public void Dispose()
    {
        _shell.World.Close();
        _scripting.Dispose();
    }

    private ObjectId Create(string type, string name)
    {
        var id = _shell.CreateFromPalette(type).ObjectId!.Value;
        _shell.Run(new RenameCommand(id, name));
        return id;
    }

    private ObjectId Table(string name, string csv)
    {
        var id = Create(TypeKeys.TextTable, name);
        _shell.Run(new SetPropertyCommand(id, "csv", WorldValue.Of(csv)));
        _shell.Dispatcher().RunPending();
        return id;
    }

    private static string[] Offered(WorldRuntime world, string typed) =>
        [.. BindingCompletion.At(world, typed, typed.Length)?.Items.Select(i => i.Text) ?? []];

    // The new world's own desktop is a named object too; leave it out of what is compared.
    private string[] Offered(string typed) => [.. Offered(_shell.World, typed).Except(["Desktop", "World"])];

    [AvaloniaFact]
    public void ExpressionStarts_OfferNamedObjects()
    {
        Create(TypeKeys.Label, "Orders");
        Create(TypeKeys.TextBox, "Other");
        Create(TypeKeys.Label, "Twice");
        Create(TypeKeys.Label, "Twice");
        Create(TypeKeys.Label, "Has space");

        Assert.Equal(["Orders", "Other"], Offered("{"));
        Assert.Equal(["Orders"], Offered("Count: {or"));
        Assert.Equal(["Orders", "Other"], Offered("{Other.text + "));
        Assert.Equal(["Other"], Offered("{Math.Max(1, ot"));
        Assert.Equal("Label", BindingCompletion.At(_shell.World, "{Ord", 4)!.Items.Single().Kind);
    }

    [AvaloniaFact]
    public void NothingIsOffered_OutsideAHole_OrInsideAString()
    {
        Create(TypeKeys.Label, "Orders");

        Assert.Empty(Offered("Or"));
        Assert.Empty(Offered("{{"));
        Assert.Empty(Offered("{Orders.text} Or"));
        Assert.Empty(Offered("{\"Or"));
        Assert.Empty(Offered("{Orders.text + \"."));
        Assert.Empty(Offered("{1."));
        Assert.Empty(Offered("{Nobody."));
        Assert.Empty(Offered("{Orders.text."));
        Assert.NotEmpty(Offered("{\"a\" + "));
    }

    [AvaloniaFact]
    public void AfterAnObject_ItsProperties()
    {
        Create(TypeKeys.Label, "Orders");

        var offered = Offered("{Orders.");
        Assert.Contains("text", offered);
        Assert.Contains("name", offered);
        Assert.DoesNotContain("rowCount", offered);
        Assert.Equal(["width"], Offered("{Orders?.wid"));
    }

    [AvaloniaFact]
    public void AfterADataSource_ColumnsAndFunctions_AndAfterRow_TheGridsColumns()
    {
        var table = Table("Pods", "pod,restarts,last seen\nweb-1,2,today");

        var offered = BindingCompletion.At(_shell.World, "{Pods.", 6)!.Items;
        Assert.Equal(["pod", "restarts"], offered.Where(i => i.Kind == "column").Select(i => i.Text));
        Assert.Equal(["rowCount", "count()", "sum", "average", "min", "max", "first"], offered.Where(i => i.Kind == "function").Select(i => i.Text));
        var sum = offered.Single(i => i.Text == "sum");
        Assert.Equal(("sum(\"\")", 2), (sum.Insert, sum.CaretBack));

        // A grid is anything with a row and a source; a list has no row.
        var list = Create(TypeKeys.List, "Picker");
        _shell.Run(new SetReferenceCommand(list, "source", table));
        Assert.Empty(Offered("{Picker.row."));
    }

    [AvaloniaFact]
    public void ASourceWithoutAResult_HasNoColumns()
    {
        Table("Empty", "");

        Assert.DoesNotContain(BindingCompletion.At(_shell.World, "{Empty.", 7)!.Items, i => i.Kind == "column");
    }

    [AvaloniaFact]
    public void OnlyWhatTheWorldSeesIsOffered_NeverAnAppsObjects()
    {
        Create(TypeKeys.Label, "Outside");
        var app = Create(TypeKeys.App, "Shop");
        var document = _shell.World.GetSnapshot(app).App!;
        var inner = WorldRuntime.Restore(document.World, _shell.World.Dispatcher, _shell.World.Types);
        inner.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label, "Inside"));
        _shell.Run(new SetAppDocumentCommand(app, document with { World = inner.CaptureSnapshot() }));

        Assert.DoesNotContain("Inside", Offered("{"));
        Assert.Empty(Offered("{Inside."));
        Assert.Contains("Inside", Offered(inner, "{"));
        Assert.DoesNotContain("Outside", Offered(inner, "{"));
        inner.Close();
    }

    // ---- The list under the text box ----

    private BindingPromptView Show(out Window window)
    {
        var view = new BindingPromptView("", (text, caret) => BindingCompletion.At(_shell.World, text, caret));
        window = new Window { Content = view, Width = 420, Height = 300 };
        window.Show();
        view.Box.Focus();
        Dispatcher.UIThread.RunJobs();
        return view;
    }

    private static void Type(Window window, string text)
    {
        foreach (var c in text)
        {
            window.KeyTextInput(c.ToString());
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key switch
        {
            Key.Down => PhysicalKey.ArrowDown,
            Key.Enter => PhysicalKey.Enter,
            Key.Tab => PhysicalKey.Tab,
            Key.Escape => PhysicalKey.Escape,
            _ => PhysicalKey.Space,
        }, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void TheList_OpensOnBraceAndDot_Narrows_AndTabOrEnterAccepts()
    {
        Create(TypeKeys.Label, "Orders");
        Create(TypeKeys.Label, "Other");
        var view = Show(out var window);

        Type(window, "Total ");
        Assert.False(view.IsOpen);

        Type(window, "{");
        Assert.True(view.IsOpen);
        Assert.Equal(4, view.List.ItemCount); // Desktop, Orders, Other, World

        Type(window, "Or");
        Assert.Equal(1, view.List.ItemCount);
        Press(window, Key.Tab);
        Assert.Equal("Total {Orders", view.Box.Text);
        Assert.False(view.IsOpen);

        Type(window, ".te");
        Press(window, Key.Enter);
        Assert.Equal("Total {Orders.text", view.Box.Text);
        Assert.Equal(view.Box.Text!.Length, view.Box.CaretIndex);
        window.Close();
    }

    [AvaloniaFact]
    public void TextSetAsAWhole_PutsTheCaretAtTheEnd_AndOpensTheList()
    {
        Create(TypeKeys.Label, "Orders");
        var view = Show(out var window);

        view.Box.CaretIndex = 0;
        view.Box.Text = "Total {";
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(view.Box.Text.Length, view.Box.CaretIndex);
        Assert.True(view.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public void ArrowsMove_EscapeClosesTheListOnly_AndCtrlSpaceOpensIt()
    {
        Create(TypeKeys.Label, "Orders");
        Create(TypeKeys.Label, "Other");
        var view = Show(out var window);
        var escapes = 0;
        window.KeyDown += (_, e) => escapes += e.Key == Key.Escape ? 1 : 0;

        Type(window, "{");
        Press(window, Key.Down);
        Press(window, Key.Down);
        Assert.Equal("Other", ((BindingSuggestion)view.List.SelectedItem!).Text);
        Press(window, Key.Escape);
        Assert.False(view.IsOpen);
        Assert.Equal(0, escapes);
        Press(window, Key.Escape);
        Assert.Equal(1, escapes);

        Press(window, Key.Space, RawInputModifiers.Control);
        Assert.True(view.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public void State_bindings_complete_the_object_then_its_stored_keys()
    {
        var counter = Create(TypeKeys.Counter, "Visits");
        Create(TypeKeys.Counter, "Other");
        using var state = new SqliteWorldState(null);
        state.SetValue(ScriptState.ObjectScope(counter), "last-seen", "1");
        state.SetValue(ScriptState.ObjectScope(counter), "last-error", "\"x\"");
        state.SetValue(ScriptState.ObjectScope(counter), "total", "5");
        state.SetValue(ScriptState.SharedScope, "mode", "\"fast\"");

        string[] At(string typed) => [.. BindingCompletion.At(_shell.World, typed, typed.Length, state)?.Items.Select(i => i.Text) ?? []];

        Assert.Equal(["Visits"], At("{state:Vis"));
        Assert.Contains("shared", At("{state:sh"));
        Assert.Equal(["last-error", "last-seen", "total"], At("{state:Visits."));
        Assert.Equal(["last-error", "last-seen"], At("{state:Visits.last"));
        Assert.Equal(["mode"], At("{state:shared."));
        Assert.Empty(At("{state:Nobody."));
        Assert.Empty(At("{state:Other."));

        // Where the text is replaced: only the key typed so far.
        var typed = "Result: {state:Visits.la";
        Assert.Equal(typed.Length - 2, BindingCompletion.At(_shell.World, typed, typed.Length, state)!.Start);
        // Without a state (an app) only the names are offered.
        Assert.Null(BindingCompletion.At(_shell.World, "{state:Visits.", 14, null));
        Assert.Contains("Visits", BindingCompletion.At(_shell.World, "{state:V", 8, null)!.Items.Select(i => i.Text));
    }

    [Fact]
    public void File_paths_are_offered_after_file_and_only_those_that_can_be_bound() // Spec 41 §9
    {
        Core.Files.FileId Make(string name, string? type) => _shell.World.ExecuteOrThrow(new Core.Files.CreateFileCommand(null, name,
            _shell.World.Contents.Add(new MemoryStream("x"u8.ToArray())), type, DateTimeOffset.UtcNow)).FileId!.Value;
        Make("todo.md", "markdown");
        Make("Tea.txt", "text");
        Make("odd}.txt", "text");
        Make("logo.png", "image");
        _shell.World.ExecuteOrThrow(new Core.Files.DeleteFileCommand(Make("trashed.txt", "text"), DateTimeOffset.UtcNow));
        Assert.Equal(["/Tea.txt", "/todo.md"], Offered("{file:"));
        Assert.Equal(["/Tea.txt", "/todo.md"], Offered("Now: {file:/t"));
        Assert.Equal(["/todo.md"], Offered("{file:/to"));
        Assert.Equal(6, BindingCompletion.At(_shell.World, "{file:/to", 9)!.Start);
        Assert.Empty(Offered("{file:/x"));
    }
}
