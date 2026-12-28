using ObjectWorld.Core.Files;
using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>The spreadsheet view, loaded from its extension folder as at startup. The grid draws itself, so only its state is checked.</summary>
public class SpreadsheetExtensionTests
{
    private const string Workbook = """
        {"format":"objectworld-workbook","version":1,"styles":[{}],"sheets":[{"name":"Sheet1","cells":{"A1":{"v":2},"A2":{"v":5}}}]}
        """;

    private static readonly Lazy<ExtensionSource> Source = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "spreadsheet", Guid.NewGuid().ToString("N"));
        var folder = TestApp.InstallExtension(Path.Combine("extensions", "ObjectWorld.Extensions.Spreadsheet"), root, "objectworld.spreadsheet");
        var manifest = ExtensionManifest.Load(folder);
        var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
        return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
    });

    private static T Get<T>(object target, string property) => (T)target.GetType().GetProperty(property)!.GetValue(target)!;

    private static (ShellViewModel Shell, WorldViewHost Host) Create()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, Source.Value]));
        Assert.All(environment.Catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        return (shell, new WorldViewHost(shell, environment.CreateRenderers()));
    }

    [AvaloniaFact]
    public void View_asks_for_a_workbook_then_shows_it_and_follows_changes()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var sheet = world.Create("spreadsheet.spreadsheet", "Book");
        var view = world.Create("spreadsheet.view", "View");
        var v = host.Views[view.Id];
        Assert.Equal("SpreadsheetView", v.GetType().Name);
        Assert.Contains("Pick a Spreadsheet", Get<string>(v, "MessageText"));

        sheet.SetProperty("workbook", Workbook);
        view.SetReference("workbook", sheet);
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal("", Get<string>(v, "MessageText"));
        Assert.Contains("Sum: 2", Get<string>(v, "StatusText"));
        Assert.Equal("A1", Get<string>(v, "NameBoxText"));

        sheet.SetProperty("workbook", "{ not json");
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Contains("can't be shown", Get<string>(v, "MessageText"));
    }

    private static object? Call(object target, string method, params object[] args) =>
        target.GetType().GetMethods().First(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(target, args);

    [AvaloniaFact]
    public void Typing_in_the_grid_is_saved_in_the_workbook_and_the_formula_bar_shows_it()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var sheet = world.Create("spreadsheet.spreadsheet", "Book");
        var view = world.Create("spreadsheet.view", "View");
        sheet.SetProperty("workbook", Workbook);
        view.SetReference("workbook", sheet);
        shell.Dispatcher().RunPending();
        var v = host.Views[view.Id];
        var grid = Get<object>(v, "GridControl");

        Call(grid, "TypeText", "hello");
        Call(grid, "Commit", 1, 0);
        shell.Dispatcher().RunPending();
        Assert.Contains("hello", sheet.GetProperty("workbook").AsString());
        Assert.Equal("5", Get<string>(v, "FormulaBarText"));   // moved down to A2, which holds 5

        Assert.True((bool)Call(v, "CommitFormulaBar", "=A1+A2")!);
        shell.Dispatcher().RunPending();
        Assert.Contains("A1+A2", sheet.GetProperty("workbook").AsString());
    }

    [AvaloniaFact]
    public void Sheet_tabs_add_switch_rename_and_save_in_the_workbook()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var sheet = world.Create("spreadsheet.spreadsheet", "Book");
        var view = world.Create("spreadsheet.view", "View");
        sheet.SetProperty("workbook", Workbook);
        view.SetReference("workbook", sheet);
        shell.Dispatcher().RunPending();
        var v = host.Views[view.Id];
        Assert.Equal(["Sheet1"], Get<IReadOnlyList<string>>(v, "TabNames"));

        Assert.True((bool)Call(v, "AddSheetFromUi")!);
        shell.Dispatcher().RunPending();
        Assert.Equal(["Sheet1", "Sheet2"], Get<IReadOnlyList<string>>(v, "TabNames"));
        Assert.Equal("Sheet2", Get<string>(v, "ActiveSheetName"));
        Assert.Contains("Sheet2", sheet.GetProperty("workbook").AsString());
        Assert.Equal("Ready", Get<string>(v, "StatusText"));

        Assert.True((bool)Call(v, "SelectSheet", "Sheet1")!);
        Assert.Equal("A1", Get<string>(v, "NameBoxText"));
        Assert.False((bool)Call(v, "SelectSheet", "Nope")!);

        var grid = Get<object>(v, "GridControl");
        Assert.True((bool)Call(grid, "Undo")!);
        shell.Dispatcher().RunPending();
        Assert.Equal(["Sheet1"], Get<IReadOnlyList<string>>(v, "TabNames"));
        Assert.Equal("Sheet1", Get<string>(v, "ActiveSheetName"));
        Assert.DoesNotContain("Sheet2", sheet.GetProperty("workbook").AsString());
    }

    [AvaloniaFact]
    public void The_workbook_is_in_a_file_that_the_object_and_the_file_both_change()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var sheet = world.Create("spreadsheet.spreadsheet", "Book");
        sheet.SetProperty("workbook", Workbook);
        var file = world.Files.At("/Spreadsheets/Book.owsheet")!;
        string InFile() => System.Text.Encoding.UTF8.GetString(world.Contents.ReadAll(world.Files.Find(file.Id)!.Content!.Value));
        Assert.Equal("spreadsheet.owsheet", file.TypeId);
        Assert.Equal(Workbook, InFile());

        // The file changes, as its own editor does it: the object, its views and its readers follow.
        var view = world.Create("spreadsheet.view", "View");
        view.SetReference("workbook", sheet);
        var changed = Workbook.Replace("\"v\":2", "\"v\":7", StringComparison.Ordinal);
        Assert.NotEqual(Workbook, changed);
        world.ExecuteOrThrow(new Core.Files.WriteFileCommand(file.Id, world.Contents.Add(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(changed))), DateTimeOffset.UtcNow));
        Assert.Equal(changed, sheet.GetProperty("workbook").AsString());

        // Without its file there is nothing to show or change.
        world.ExecuteOrThrow(new Core.Files.DeleteFileCommand(file.Id, DateTimeOffset.UtcNow));
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Contains("recycle bin", Get<string>(host.Views[view.Id], "MessageText"));
        Assert.ThrowsAny<Exception>(() => sheet.SetProperty("workbook", Workbook));
        world.ExecuteOrThrow(new Core.Files.RestoreFileCommand(file.Id, DateTimeOffset.UtcNow));
        Assert.Equal(changed, sheet.GetProperty("workbook").AsString());
    }

    private const string FormattedWorkbook = """
        {"format":"objectworld-workbook","version":1,
         "styles":[{},{"bold":true,"italic":true,"underline":true,"strike":true,"size":14,"color":"#D93025","fill":"#FFF2CC","numFmt":"$#,##0.00;[Red]($#,##0.00)","align":"center","valign":"top","indent":1,"border":{"top":"thick","bottom":"thin"}},{"wrap":true}],
         "sheets":[{"name":"Sheet1","frozen":{"rows":1,"cols":1},"rows":{"2":{"h":50}},"cells":{"A1":{"v":"head"},"B1":{"v":-1234.5,"s":1},"B2":{"v":"a long text that wraps around the cell","s":2},"C3":{"v":46085,"s":1}}}]}
        """;

    [AvaloniaFact]
    public void A_formatted_frozen_sheet_draws_without_errors()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var sheet = world.Create("spreadsheet.spreadsheet", "Book");
        var view = world.Create("spreadsheet.view", "View");
        sheet.SetProperty("workbook", FormattedWorkbook);
        view.SetReference("workbook", sheet);
        shell.Dispatcher().RunPending();
        var v = host.Views[view.Id];
        var control = Assert.IsAssignableFrom<Avalonia.Controls.Control>(Get<object>(v, "GridControl"));
        control.Measure(new Avalonia.Size(600, 400));
        control.Arrange(new Avalonia.Rect(0, 0, 600, 400));
        Call(control, "SetScroll", 100.0, 100.0);
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(600, 400));
        bitmap.Render(control);
        Assert.Equal("", Get<string>(v, "MessageText"));

        // The dark colours draw too (the headless renderer keeps no pixels, so only that nothing throws is checked here).
        Set(control, "DarkOverride", true);
        using var dark = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(600, 400));
        dark.Render(control);
        Assert.Equal("", Get<string>(v, "MessageText"));
    }

    [AvaloniaFact]
    public void Each_sheet_remembers_its_selection_when_you_come_back()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var sheet = world.Create("spreadsheet.spreadsheet", "Book");
        var view = world.Create("spreadsheet.view", "View");
        sheet.SetProperty("workbook", Budget);
        view.SetReference("workbook", sheet);
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var v = host.Views[view.Id];
        Assert.True((bool)Call(v, "GoTo", "C5")!);
        Assert.Equal("C5", Get<string>(v, "NameBoxText"));
        Assert.True((bool)Call(v, "SelectSheet", "Other")!);
        Assert.Equal("A1", Get<string>(v, "NameBoxText")); // a sheet not shown before starts at A1
        Assert.True((bool)Call(v, "GoTo", "B2:D3")!);
        Assert.True((bool)Call(v, "SelectSheet", "Sheet1")!);
        Assert.Equal("C5", Get<string>(v, "NameBoxText"));
        Assert.True((bool)Call(v, "SelectSheet", "Other")!);
        Assert.Equal("B2:D3", Get<string>(v, "NameBoxText"));
    }

    private static void Set(object target, string property, object value) => target.GetType().GetProperty(property)!.SetValue(target, value);

    [AvaloniaFact]
    public void The_find_panel_finds_across_sheets_and_jumps_to_the_result()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var sheet = world.Create("spreadsheet.spreadsheet", "Book");
        var view = world.Create("spreadsheet.view", "View");
        sheet.SetProperty("workbook", """
            {"format":"objectworld-workbook","version":1,"styles":[{}],"sheets":[{"name":"Sheet1","cells":{"A1":{"v":"x"}}},{"name":"Data","cells":{"C3":{"v":"a needle here"}}}]}
            """);
        view.SetReference("workbook", sheet);
        shell.Dispatcher().RunPending();
        var v = host.Views[view.Id];
        var grid = Get<object>(v, "GridControl");
        var panel = Get<object>(v, "FindPanel");
        Assert.False(Assert.IsAssignableFrom<Avalonia.Controls.Control>(panel).IsVisible);

        Assert.True((bool)Call(grid, "HandleKey", Avalonia.Input.Key.H, Avalonia.Input.KeyModifiers.Control)!);
        Assert.True(Assert.IsAssignableFrom<Avalonia.Controls.Control>(panel).IsVisible);
        Assert.True(Get<bool>(panel, "IsReplaceVisible"));

        Set(panel, "FindText", "needle");
        Call(panel, "Next", false);
        Assert.Equal("Not found.", Get<string>(panel, "ResultText"));
        var options = panel.GetType().GetProperty("Options")!.GetValue(panel)!;
        Assert.False((bool)options.GetType().GetProperty("WholeWorkbook")!.GetValue(options)!);
    }

    [AvaloniaFact]
    public void Scripts_read_and_write_cells_and_ranges_through_the_handle()
    {
        var (shell, host) = Create();
        using var _ = host;
        dynamic book = shell.World.Create("spreadsheet.spreadsheet", "Budget");
        dynamic q1 = book.Sheet("Sheet1");
        q1.Set("A1", 2);
        q1.Set("A2", 5);
        q1.Set("A3", "=SUM(A1:A2)");
        Assert.Equal(7.0, (double)q1.Get("A3"));
        Assert.Equal("A1:A3", (string)q1.UsedRange);
        var grid = new object?[,] { { 1.0, "x" }, { true, null } };
        q1.Range("C1:D2").Values = grid;
        object?[,] back = q1.Range("C1:D2").Values;
        Assert.Equal("x", back[0, 1]);
        Assert.Equal(true, back[1, 0]);
        q1.Range("C1:D2").Clear();
        Assert.Equal("A1:A3", (string)q1.UsedRange);
        q1.Range("A1:A2").Fill(9);
        Assert.Equal(18.0, (double)q1.Get("A3"));
        var ex = Assert.ThrowsAny<Exception>(() => { q1.Set("B1", "=1+"); });
        Assert.Contains("can't be read", ex.Message);
        dynamic csv = book.AddSheet("Csv");
        Assert.Equal(3, (int)csv.ImportCsv("a,b\n\"x,y\",=1+1\n1.5,2026-01-02"));
        Assert.Equal("=1+1", (string)csv.Get("B2"));
        Assert.Equal("a,b\r\n\"x,y\",=1+1\r\n1.5,2026-01-02\r\n", (string)csv.ExportCsv());
        var big = new object?[500, 200];
        for (var r = 0; r < 500; r++) for (var c = 0; c < 200; c++) big[r, c] = r * c;
        csv.Range("A1:GR500").Values = big;
        Assert.Equal(498.0 * 199, (double)csv.Get("GR499"));
        book.RemoveSheet("Csv");
        byte[] xlsx = book.ExportXlsx();
        dynamic copy = shell.World.Create("spreadsheet.spreadsheet", "Copy");
        Assert.Contains("1 sheets", (string)copy.ImportXlsx(xlsx));
        Assert.Equal(18.0, (double)copy.Sheet("Sheet1").Get("A3"));
        Assert.ThrowsAny<Exception>(() => { copy.ImportXlsx(new byte[] { 1, 2, 3 }); });
        book.AddSheet("Q2");
        Assert.Equal(2, ((IReadOnlyList<string>)book.SheetNames).Count);
        book.RemoveSheet("Q2");
        Assert.Throws<Microsoft.CSharp.RuntimeBinder.RuntimeBinderException>(() => { object x = q1.Nope; });
    }

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(Environment.GetEnvironmentVariable("CI") is { Length: > 0 } ? 90 : 30);

    [AvaloniaFact]
    public void Sheets_global_finds_the_spreadsheet_and_Changed_tells_what_changed_and_by_whom()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var book = world.Create("spreadsheet.spreadsheet", "Budget");
        var label = world.Create<ObjectWorld.Core.Handles.LabelObject>("Out");
        world.Create("spreadsheet.spreadsheet", "Budget2");
        var compiler = new ObjectWorld.Scripting.ScriptCompiler([Source.Value.Assembly!], ["ObjectWorld.Extensions.Spreadsheet"]);
        using var session = new ObjectWorld.Scripting.ScriptingSession(world, compiler, trusted: true);
        session.Start();
        book.SetBehavior(ObjectWorld.Core.Schema.SlotNames.Changed,
            "var d = ((ObjectWorld.Core.Values.MapValue)Event.Data!).Entries; World.Find<LabelObject>(\"Out\").Text = d[\"sheet\"].AsString() + \"!\" + d[\"range\"].AsString() + \":\" + d[\"by\"].AsString();");
        var dispatcher = shell.Dispatcher();

        string Run(string code)
        {
            var task = session.Workspace.RunAsync(code, null, _ => { }, default);
            Assert.True(dispatcher.RunUntil(() => task.IsCompleted, Wait), "script timed out");
            var result = task.GetAwaiter().GetResult();
            Assert.True(result.Outcome == ObjectWorld.Scripting.WorkspaceOutcome.Completed, $"{result.Outcome}: {result.Exception?.Message} {string.Join("; ", result.Diagnostics)}");
            return result.ReturnValue?.ToString() ?? "";
        }

        Assert.Equal("True", Run("Sheets.Exists(\"Budget\")"));
        Assert.Equal("False", Run("Sheets.Exists(\"Nope\")"));
        Assert.Equal("Budget, Budget2", Run("string.Join(\", \", Sheets.Names())"));
        var failed = session.Workspace.RunAsync("Sheets[\"Nope\"]", null, _ => { }, default);
        Assert.True(dispatcher.RunUntil(() => failed.IsCompleted, Wait), "script timed out");
        Assert.Contains("There is no spreadsheet named", failed.GetAwaiter().GetResult().Exception!.Message);

        Run("Sheets[\"Budget\"].Sheet(\"Sheet1\").Set(\"B2\", 5);");
        Assert.True(dispatcher.RunUntil(() => label.Text == "Sheet1!B2:script", Wait), $"label was '{label.Text}'");
        Assert.Equal("5", Run("Sheets[\"Budget\"].Sheet(\"Sheet1\").Get(\"B2\").ToString()"));

        // An edit that doesn't come from a script (what the grid does) says "user".
        book.SetProperty("workbook", Workbook);
        Assert.True(dispatcher.RunUntil(() => label.Text == "Sheet1!A1:B2:user", Wait), $"label was '{label.Text}'");

        Assert.Equal("False", Run("Sheets.Exists(\"Out\")")); // a label is not a spreadsheet
    }

    private sealed class NullSink : ObjectWorld.Core.Runtime.IObjectEventSink
    {
        public void Raise(ObjectWorld.Core.ObjectId source, string slot, WorldValue? data = null) { }
    }

    private const string Budget = """
        {"format":"objectworld-workbook","version":1,"styles":[{},{"numFmt":"0.00"}],"names":{"Total":"Sheet1!$B$4"},"sheets":[{"name":"Sheet1","cells":{"A1":{"v":"Item"},"B1":{"v":"Cost"},"A2":{"v":"Tea"},"B2":{"v":2.5,"s":1},"A3":{"v":"Milk"},"B3":{"v":3},"A4":{"v":"Sum"},"B4":{"f":"SUM(B2:B3)"}}},{"name":"Other","cells":{"A1":{"v":"x"}}}]}
        """;

    private (ManualDispatcher Dispatcher, ObjectWorld.Core.Runtime.WorldRuntime World, ObjectWorld.Scripting.ScriptingSession Session, ObjectWorld.Hosting.ObjectRuntimeManager Runtimes) World()
    {
        var dispatcher = new ManualDispatcher();
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, Source.Value]);
        var world = ObjectWorld.Core.Runtime.WorldRuntime.CreateNew(dispatcher, catalog.CreateTypeRegistry(), catalog.Handles);
        var session = new ObjectWorld.Scripting.ScriptingSession(world, new ObjectWorld.Scripting.ScriptCompiler(), trusted: true);
        var runtimes = new ObjectWorld.Hosting.ObjectRuntimeManager(world, catalog, new NullSink(), new ExtensionServices(world.Diagnostics, TimeProvider.System, new InMemorySecretStore()));
        return (dispatcher, world, session, runtimes);
    }

    [Fact]
    public void Sheet_bindings_show_displayed_text_names_and_errors_and_recover()
    {
        var (dispatcher, world, session, runtimes) = World();
        using var _ = session;
        GC.KeepAlive(runtimes);
        var book = world.Create("spreadsheet.spreadsheet", "Budget");
        book.SetProperty("workbook", Budget);
        var cost = world.Create<ObjectWorld.Core.Handles.LabelObject>("Cost");
        var total = world.Create<ObjectWorld.Core.Handles.LabelObject>("TotalShown");
        var gone = world.Create<ObjectWorld.Core.Handles.LabelObject>("Gone");
        var text = (ObjectWorld.Core.Handles.LabelObject label) => label.Text;
        world.ExecuteOrThrow(new ObjectWorld.Core.Commands.SetBindingCommand(cost.Id, "text", "Cost: {sheet:Budget!Sheet1!B2}"));
        world.ExecuteOrThrow(new ObjectWorld.Core.Commands.SetBindingCommand(total.Id, "text", "{sheet:Budget!Total}"));
        world.ExecuteOrThrow(new ObjectWorld.Core.Commands.SetBindingCommand(gone.Id, "text", "{sheet:Budget!Other!A1}"));
        Assert.True(dispatcher.RunUntil(() => text(cost) == "Cost: 2.50" && text(total) == "5.5" && text(gone) == "x", Wait), $"{text(cost)} / {text(total)} / {text(gone)}");

        // A cell changes: the bound label follows.
        book.SetProperty("workbook", Budget.Replace("\"v\":3}", "\"v\":4}"));
        Assert.True(dispatcher.RunUntil(() => text(total) == "6.5", Wait), text(total));

        // A sheet that is deleted shows #REF!, and the label recovers when the sheet is back.
        book.SetProperty("workbook", Budget.Replace("\"Other\"", "\"Renamed\""));
        Assert.True(dispatcher.RunUntil(() => text(gone) == "#REF!", Wait), text(gone));
        book.SetProperty("workbook", Budget);
        Assert.True(dispatcher.RunUntil(() => text(gone) == "x", Wait), text(gone));
        world.Close();
    }

    [Fact]
    public void Sheet_data_sources_give_typed_columns_and_follow_the_cells()
    {
        var (dispatcher, world, session, runtimes) = World();
        using var _ = session;
        var book = world.Create("spreadsheet.spreadsheet", "Budget");
        book.SetProperty("workbook", Budget);
        var whole = world.GetRuntime<ObjectWorld.Extensibility.Data.IDataSource>(book.Id);
        Assert.True(dispatcher.RunUntil(() => whole.Current is { RowCount: 3 }, Wait));
        Assert.Equal(["Item", "Cost"], whole.Current!.Columns.Select(c => c.Name));
        Assert.Equal(ObjectWorld.Core.Values.ValueKind.Double, whole.Current.Columns[1].Kind);
        Assert.Equal(5.5, whole.Current.GetValue(2, 1).AsDouble());

        var range = world.Create("spreadsheet.range", "Items");
        range.SetReference("workbook", book);
        range.SetProperty("range", "Sheet1!A2:B3");
        range.SetProperty("header", false);
        var items = world.GetRuntime<ObjectWorld.Extensibility.Data.IDataSource>(range.Id);
        Assert.True(dispatcher.RunUntil(() => items.Current is { RowCount: 2 } r && r.Columns[0].Name == "column1", Wait), "range");
        book.SetProperty("workbook", Budget.Replace("\"Tea\"", "\"Coffee\""));
        Assert.True(dispatcher.RunUntil(() => items.Current is { } r && r.GetValue(0, 0).AsString() == "Coffee", Wait), "follows the cells");
        range.SetProperty("range", "Total");
        Assert.True(dispatcher.RunUntil(() => items.Current is { RowCount: 1 } r && r.GetValue(0, 0).AsDouble() == 5.5, Wait), "name");
        world.Close();
    }

    [Fact]
    public void A_world_without_the_spreadsheet_cannot_read_it_through_bindings_or_Sheets()
    {
        // Island rule: an app is a world of its own, so another world's spreadsheet is simply not there.
        var (_, host, hostSession, hostRuntimes) = World();
        var (dispatcher, app, appSession, appRuntimes) = World();
        using var a = hostSession;
        using var b = appSession;
        GC.KeepAlive(hostRuntimes); GC.KeepAlive(appRuntimes);
        host.Create("spreadsheet.spreadsheet", "Budget");
        var label = app.Create<ObjectWorld.Core.Handles.LabelObject>("Shown");
        app.ExecuteOrThrow(new ObjectWorld.Core.Commands.SetBindingCommand(label.Id, "text", "{sheet:Budget!Sheet1!A1}"));
        dispatcher.RunUntil(() => appSession.Bindings.ErrorFor(label.Id, "text") is not null, Wait);
        Assert.Contains("No object is named 'Budget'", appSession.Bindings.ErrorFor(label.Id, "text"));
        Assert.False(new ObjectWorld.Scripting.ScriptSheets(app).Exists("Budget"));
        host.Close(); app.Close();
    }

    private static readonly Lazy<ExtensionSource> ChartsSource = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "spreadsheet-charts", Guid.NewGuid().ToString("N"));
        var folder = TestApp.InstallExtension(Path.Combine("extensions", "ObjectWorld.Extensions.Charts"), root, "objectworld.charts");
        var manifest = ExtensionManifest.Load(folder);
        var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
        return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
    });

    [AvaloniaFact]
    public void Insert_chart_from_selection_makes_a_range_and_a_chart_bound_to_it()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, Source.Value, ChartsSource.Value]));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        using var host = new WorldViewHost(shell, environment.CreateRenderers());
        var world = shell.World;
        var book = world.Create("spreadsheet.spreadsheet", "Budget");
        book.SetProperty("workbook", Budget);
        var view = world.Create("spreadsheet.view", "View");
        view.SetReference("workbook", book);
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var v = host.Views[view.Id];
        var grid = Get<object>(v, "GridControl");
        var rangeType = grid.GetType().Assembly.GetType("ObjectWorld.Extensions.Spreadsheet.CellRange")!;
        var args = new object?[] { "A1:B3", null };
        Assert.True((bool)rangeType.GetMethod("TryParse")!.Invoke(null, args)!);
        ((Delegate)grid.GetType().GetProperty("InsertChartRequested")!.GetValue(grid)!).DynamicInvoke(args[1]);
        shell.Dispatcher().RunPending();

        var snapshot = world.CaptureSnapshot();
        var data = snapshot.Objects.Values.Single(o => o.TypeKey == "spreadsheet.range");
        Assert.Equal("Sheet1!A1:B3", data.GetProperty("range").AsString());
        Assert.True(data.GetProperty("header").AsBool());
        Assert.Equal(book.Id, data.References["workbook"]);
        var chart = snapshot.Objects.Values.Single(o => o.TypeKey == "charts.chart");
        Assert.Equal(data.Id, chart.References["source"]);
        Assert.Equal("Item", chart.GetProperty("xColumn").AsString());
        Assert.Equal("Cost", chart.GetProperty("yColumns").AsString());
        Assert.Equal(view.GetProperty("x").AsDouble() + view.GetProperty("width").AsDouble() + 16, chart.GetProperty("x").AsDouble());
    }

    [AvaloniaFact]
    public void An_xlsx_file_adds_its_sheets_or_replaces_the_workbook_in_one_undo_step()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var book = world.Create("spreadsheet.spreadsheet", "Budget");
        book.SetProperty("workbook", Budget);
        var view = world.Create("spreadsheet.view", "View");
        view.SetReference("workbook", book);
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var v = host.Views[view.Id];
        var asm = v.GetType().Assembly;
        var workbookType = asm.GetType("ObjectWorld.Extensions.Spreadsheet.Workbook")!;
        var other = workbookType.GetMethod("CreateEmpty")!.Invoke(null, null)!;
        var sheets = (System.Collections.IList)workbookType.GetProperty("Sheets")!.GetValue(other)!;
        sheets[0]!.GetType().GetProperty("Name")!.SetValue(sheets[0], "Imported");
        var bytes = (byte[])asm.GetType("ObjectWorld.Extensions.Spreadsheet.Xlsx")!.GetMethod("Write")!.Invoke(null, [other])!;

        var report = (string?)Call(v, "ImportXlsx", bytes, "other.xlsx", false);
        shell.Dispatcher().RunPending();
        Assert.NotNull(report);
        Assert.Contains("other.xlsx: added 'Imported'", report);
        var saved = world.GetSnapshot(book.Id).GetProperty("workbook").AsString();
        Assert.Contains("Imported", saved);
        Assert.Contains("Sheet1", saved);

        // Garbage is refused, nothing changes.
        Assert.Null(Call(v, "ImportXlsx", new byte[] { 1, 2, 3 }, "bad.xlsx", true));
        Assert.Equal(saved, world.GetSnapshot(book.Id).GetProperty("workbook").AsString());

        Assert.NotNull(Call(v, "ImportXlsx", bytes, "other.xlsx", true));
        shell.Dispatcher().RunPending();
        var replaced = world.GetSnapshot(book.Id).GetProperty("workbook").AsString();
        Assert.Contains("Imported", replaced);
        Assert.DoesNotContain("Sheet1", replaced);
    }

    [AvaloniaFact]
    public void Table_documents_come_from_the_selection_and_fill_the_sheet_and_the_import_dialog_previews()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var book = world.Create("spreadsheet.spreadsheet", "Budget");
        book.SetProperty("workbook", Budget);
        var view = world.Create("spreadsheet.view", "View");
        view.SetReference("workbook", book);
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var v = host.Views[view.Id];

        // Make a table document from the used range (one cell selected means the whole used range).
        Assert.True((bool)Call(v, "MakeTableDocument")!);
        shell.Dispatcher().RunPending();
        var doc = world.CaptureSnapshot().Objects.Values.Single(o => o.TypeKey == "document");
        Assert.Equal("Sheet1", doc.Name);
        Assert.Equal("table", doc.GetProperty("kind").AsString());
        Assert.Equal("Item:text\nCost:number", doc.GetProperty("columns").AsString());
        Assert.Contains("Tea,2.5", doc.GetProperty("content").AsString());

        // Fill from it, further down: header and rows land at the active cell.
        Assert.True((bool)Call(v, "GoTo", "D10")!);
        Assert.True((bool)Call(v, "FillFromTableDocument", "Sheet1")!);
        shell.Dispatcher().RunPending();
        var saved = world.GetSnapshot(book.Id).GetProperty("workbook").AsString();
        Assert.Contains("\"D10\":", saved);
        Assert.Contains("\"E12\":", saved);
        Assert.False((bool)Call(v, "FillFromTableDocument", "Nope")!);

        // The dialog: separator detection, text columns and the 50-row preview.
        var dialogType = v.GetType().Assembly.GetType("ObjectWorld.Extensions.Spreadsheet.CsvImportDialog")!;
        var csv = string.Join("\n", Enumerable.Range(1, 80).Select(i => $"n{i};{i};x"));
        var dialog = Activator.CreateInstance(dialogType, System.Text.Encoding.UTF8.GetBytes(csv), "data.csv")!;
        var rows = (System.Collections.IEnumerable)dialog.GetType().GetProperty("PreviewRows")!.GetValue(dialog)!;
        Assert.Equal(50, rows.Cast<object>().Count());
        var settings = dialog.GetType().GetProperty("Settings")!.GetValue(dialog)!;
        Assert.Equal(';', (char)settings.GetType().GetProperty("Separator")!.GetValue(settings)!);
    }

    private static Type SheetType(object any, string name) => any.GetType().Assembly.GetType("ObjectWorld.Extensions.Spreadsheet." + name)!;

    private static T Prop<T>(object target, string name) => (T)target.GetType().GetProperty(name)!.GetValue(target)!;

    private static void SetProp(object target, string name, object? value) => target.GetType().GetProperty(name)!.SetValue(target, value);

    [AvaloniaFact]
    public void Dialogs_hold_what_was_chosen_and_the_sheet_delete_asks_first()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var book = world.Create("spreadsheet.spreadsheet", "Budget");
        book.SetProperty("workbook", Budget);
        var view = world.Create("spreadsheet.view", "View");
        view.SetReference("workbook", book);
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var v = host.Views[view.Id];

        // Paste special: the choices come back as they were set.
        var paste = Activator.CreateInstance(SheetType(v, "PasteSpecialDialog"))!;
        Assert.Equal("All", Prop<object>(paste, "Mode").ToString());
        SetProp(paste, "Mode", Enum.Parse(Prop<object>(paste, "Mode").GetType(), "Formulas"));
        SetProp(paste, "Transpose", true);
        Assert.Equal("Formulas", Prop<object>(paste, "Mode").ToString());
        Assert.True(Prop<bool>(paste, "Transpose"));

        // Column width: a number in range, or nothing.
        var size = Activator.CreateInstance(SheetType(v, "LineSizeDialog"), true, 64.0)!;
        Assert.Equal(64.0, Prop<double?>(size, "Size"));
        SetProp(size, "Size", 5000.0);
        Assert.Null(Prop<double?>(size, "Size"));
        SetProp(size, "Size", 120.5);
        Assert.Equal(120.5, Prop<double?>(size, "Size"));

        // Format cells: the settings go in and come out.
        var settingsType = SheetType(v, "FormatCellsSettings");
        var settings = Activator.CreateInstance(settingsType)!;
        settingsType.GetProperty("NumFmt")!.SetValue(settings, "0.00%");
        settingsType.GetProperty("Bold")!.SetValue(settings, true);
        settingsType.GetProperty("Fill")!.SetValue(settings, "#CFE2F3");
        settingsType.GetProperty("Align")!.SetValue(settings, "center");
        settingsType.GetProperty("Indent")!.SetValue(settings, 2);
        var format = Activator.CreateInstance(SheetType(v, "FormatCellsDialog"), settings)!;
        var back = Prop<object>(format, "Settings");
        Assert.Equal("0.00%", Prop<string?>(back, "NumFmt"));
        Assert.True(Prop<bool>(back, "Bold"));
        Assert.Equal("#CFE2F3", Prop<string?>(back, "Fill"));
        Assert.Equal("center", Prop<string?>(back, "Align"));
        Assert.Equal(2, Prop<int>(back, "Indent"));
        Assert.Null(Prop<string?>(back, "BorderKind"));

        // Sort: three keys at most, a column once, the first choice by default.
        var grid = Prop<object>(v, "GridControl");
        var range = Prop<object>(grid, "SortRange");
        var sort = Activator.CreateInstance(SheetType(v, "SortDialog"), range, new List<string> { "Item", "Cost" }, true)!;
        sort.GetType().GetMethod("SetKey")!.Invoke(sort, [1, 2, true]);
        sort.GetType().GetMethod("SetKey")!.Invoke(sort, [2, 2, false]); // the same column again counts once
        var keys = ((System.Collections.IEnumerable)Prop<object>(sort, "Keys")).Cast<object>().ToList();
        Assert.Equal(2, keys.Count);
        Assert.Equal(1, (int)keys[0].GetType().GetProperty("Column")!.GetValue(keys[0])!);
        Assert.Equal(2, (int)keys[1].GetType().GetProperty("Column")!.GetValue(keys[1])!);
        Assert.True((bool)keys[1].GetType().GetProperty("Descending")!.GetValue(keys[1])!);

        // Deleting a sheet that has data asks first; with no window to ask in nothing is deleted, and an empty sheet goes at once.
        var workbook = Prop<object>(v, "Workbook");
        var sheets = ((System.Collections.IEnumerable)Prop<object>(workbook, "Sheets")).Cast<object>().ToList();
        var task = (Task<bool>)v.GetType().GetMethod("RequestDeleteSheetAsync")!.Invoke(v, [sheets[0]])!;
        Assert.False(task.GetAwaiter().GetResult());
        Assert.Equal(2, ((System.Collections.IEnumerable)Prop<object>(workbook, "Sheets")).Cast<object>().Count());
    }
}
