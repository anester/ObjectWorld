using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Sql;
using ObjectWorld.Extensibility.Sql.Tests;
using static ObjectWorld.Extensibility.Sql.Tests.ShopDatabase;

namespace ObjectWorld.Extensions.SqlTools.Tests;

/// <summary>Spec 44.12 to 44.14: making pages, one table, and switching between databases, with the made-up shop.</summary>
public sealed class DataPageTests : IDisposable
{
    private readonly ShopWorld _w = new();
    private readonly FakeToolContext _tools;
    private readonly List<IDisposable> _open = [];

    public DataPageTests() => _tools = new FakeToolContext(_w.World);

    public void Dispose()
    {
        foreach (var item in _open) item.Dispose();
        _w.Dispose();
    }

    private ObjectSnapshot[] All(string type) => [.. _w.World.CaptureSnapshot().Objects.Values.Where(o => o.TypeKey == type).OrderBy(o => o.Name, StringComparer.Ordinal)];
    private ObjectSnapshot One(string type) => Assert.Single(All(type));
    private void Set(ObjectId id, string key, WorldValue value) => Assert.True(_w.World.Execute(new SetPropertyCommand(id, key, value)).Succeeded);

    /// <summary>Waits until everything on the pages has been read.</summary>
    private async Task Idle(Func<bool>? also = null)
    {
        await Drive.Until(() =>
        {
            _w.Dispatcher.RunPending();
            return All(RecordExplorerObject.Type).All(o => _w.World.GetRuntime<RecordExplorerRuntime>(o.Id) is var x && !x.IsBusy && !x.IsFinding && (x.Record?.Sections ?? []).All(s => s.State != SectionState.Loading))
                && All(RecordTableObject.Type).All(o => !_w.World.GetRuntime<RecordTableRuntime>(o.Id).IsBusy) && (also?.Invoke() ?? true);
        });
        _w.Dispatcher.RunPending();
        Drive.Pump();
    }

    private async Task<DataPageView> WizardAsync(string table = "Orders")
    {
        var view = new DataPageView(_tools, _w.Connection);
        Drive.Show(view);
        await Drive.Until(() => view.Ready.IsCompleted);
        Drive.Pump();
        view.Get<TextBox>("Search tables").Text = table;
        Drive.Pump();
        view.Pick("Tables", $"main.{table}");
        return view;
    }

    private async Task<(RecordExplorerRuntime Explorer, ObjectId Id)> InvestigateAsync(string number = "A-1042")
    {
        var explorer = One(RecordExplorerObject.Type);
        var runtime = _w.World.GetRuntime<RecordExplorerRuntime>(explorer.Id);
        var opening = runtime.OpenAsync("Orders by Number", new Dictionary<string, string> { ["Number"] = number });
        await Idle(() => opening.IsCompleted);
        return (runtime, explorer.Id);
    }

    [AvaloniaFact]
    public async Task AnInvestigation_WithAMapMadeNow_ShowsSectionsInGridsOfTheirOwn()
    {
        var view = await WizardAsync();
        view.Choose("Starting point", "Orders by Number");
        var preview = view.Get<TextBox>("Preview").Text!;
        Assert.Contains("Record explorer: Orders record", preview);
        Assert.Contains("WHERE", preview);
        Assert.Contains("@Id", preview);
        Assert.Empty(All(RecordExplorerObject.Type)); // nothing before Create
        Assert.True(_w.World.Files.IsEmpty);

        view.Click("Create");
        Assert.Equal(["New data page Orders"], _tools.Edits);
        var page = One(TypeKeys.Panel);
        Assert.Equal(page.Id, _tools.SelectedId);
        Assert.Single(_w.World.Files.Entries);
        Assert.Equal(page.Id, One(RecordExplorerObject.Type).ParentId);
        Assert.Equal(3, All(RecordRowsObject.Type).Length);
        Assert.Equal(3, All("grid.datagrid").Length);

        await InvestigateAsync();
        var rows = All(RecordRowsObject.Type).ToDictionary(o => o.GetProperty("section").AsString(), o => _w.World.GetRuntime<RecordRowsRuntime>(o.Id));
        await Idle(() => rows.Values.All(r => r.Current is not null));
        var lines = rows["OrderLines"].Current!;
        Assert.Equal(2, lines.RowCount);
        Assert.Contains("Products", lines.Columns.Select(c => c.Name)); // the label beside the raw value
    }

    [AvaloniaFact]
    public async Task ACompactPage_InAWindow_HasOneExplorer_AndASecondPageIsNew()
    {
        var view = await WizardAsync();
        view.Get<CheckBox>("One Record explorer only").IsChecked = true;
        Drive.Pump();
        view.Choose("Where", "In a new window");
        view.Click("Create");
        view.Click("Create");
        Assert.Equal(2, All(TypeKeys.Window).Length);
        Assert.Equal(2, All(RecordExplorerObject.Type).Length);
        Assert.Empty(All(RecordRowsObject.Type));
        Assert.Equal(["Orders (2).owdatamap", "Orders.owdatamap"], _w.World.Files.Entries.Values.Select(f => f.Name).Order(StringComparer.Ordinal));
    }

    [AvaloniaFact]
    public async Task AnApp_GetsItsOwnConnectionAndMap_AndOnlyTheSecretsName()
    {
        var view = await WizardAsync();
        view.Choose("Where", "In a new app");
        view.Click("Create");

        var app = One(TypeKeys.App);
        Assert.Equal(app.Id, One(TypeKeys.AppLauncher).References["app"]);
        Assert.Empty(app.App!.Validate(_w.World.Types));
        var inside = app.App.World;
        var connection = Assert.Single(inside.Objects.Values, o => o.TypeKey == "lite.connection");
        Assert.NotEqual(_w.Connection, connection.Id);
        Assert.Equal("shop", connection.GetProperty("connectionString").AsString());
        var explorer = Assert.Single(inside.Objects.Values, o => o.TypeKey == RecordExplorerObject.Type);
        Assert.Equal(connection.Id, explorer.References["connection"]);
        Assert.True(FileReference.TryParse(explorer.GetProperty("map").AsString(), out var map));
        Assert.NotNull(inside.Files.Find(map.Id));
        Assert.True(_w.World.Files.IsEmpty);
        Assert.Empty(All(RecordExplorerObject.Type));
    }

    [AvaloniaFact]
    public async Task ARefusedPart_LeavesNothingOfThePage()
    {
        var view = await WizardAsync();
        var before = _w.World.CaptureSnapshot().Objects.Count;
        _tools.RefuseType = "grid.datagrid";
        view.Click("Create");
        Assert.Equal("Refused.", view.Get<TextBlock>("Status of the page").Text);
        Assert.Equal(before, _w.World.CaptureSnapshot().Objects.Count);
        Assert.True(_w.World.Files.IsEmpty);
    }

    [AvaloniaFact]
    public void WithoutAConnection_ItSaysSo()
    {
        Assert.True(_w.World.Execute(new DeleteCommand(_w.Connection)).Succeeded);
        var view = new DataPageView(_tools);
        Drive.Show(view);
        Assert.StartsWith("This world has no SQL connections", view.Get<TextBlock>("Status of the page").Text);
        Assert.False(view.Get<Button>("Create").IsEnabled);
    }

    // One table

    private async Task<(RecordTableRuntime Table, RecordTableView View)> TableAsync(int pageSize)
    {
        var view = await WizardAsync();
        view.Choose("Kind of page", "One table: filters and rows");
        view.Get<CheckBox>("Filter on StatusId").IsChecked = true;
        Drive.Pump();
        view.Click("Create");
        var id = One(RecordTableObject.Type).Id;
        Set(id, "pageSize", WorldValue.Of((long)pageSize));
        var table = new RecordTableView(new FakeRenderContext(_w.World), id);
        _open.Add(table);
        table.Apply(_w.World.GetSnapshot(id));
        Drive.Show(table);
        return (_w.World.GetRuntime<RecordTableRuntime>(id), table);
    }

    private static string[] Keys(RecordTableRuntime table) => [.. table.Rows!.Rows.Select(r => r.Key!.Text)];

    [AvaloniaFact]
    public async Task OneTable_FiltersInTheDatabase_PagesByKey_AndShowsTheSelectedRow()
    {
        var (table, view) = await TableAsync(pageSize: 1);
        view.Click("Search");
        await Idle();
        Assert.Equal(["1042"], Keys(table));
        view.Click("Next page");
        await Idle();
        Assert.Equal(["1043"], Keys(table));
        view.Click("Previous page");
        await Idle();
        Assert.Equal(["1042"], Keys(table));
        Assert.False(view.Get<Button>("Previous page").IsEnabled);

        // 1044 isn't on the first page: the filter looks at the whole table.
        view.Type("Filter Id", ">=1044");
        await Idle();
        Assert.Equal("1044", Keys(table)[0]);
        Assert.Contains(">=", table.Script);

        view.Pick("Rows", "");
        await Idle(() => _w.World.GetRuntime<RecordExplorerRuntime>(One(RecordExplorerObject.Type).Id).Record is not null);
        Assert.Equal("1044", _w.World.GetSnapshot(One(RecordTableObject.Type).Id).GetProperty("key").AsString());
        Assert.Equal("1044", _w.World.GetRuntime<RecordExplorerRuntime>(One(RecordExplorerObject.Type).Id).Record!.Key.Text);
    }

    [AvaloniaFact]
    public async Task AFilterThatDoesNotFit_IsAMessage()
    {
        var (table, view) = await TableAsync(pageSize: 50);
        view.Type("Filter StatusId", "abc");
        await Idle();
        Assert.True(table.IsError);
        Assert.Contains("abc", table.Status);
        Assert.DoesNotContain(_w.Raised, r => r.Data?.ToString()?.Contains("abc", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task PagingByAKeyOfSeveralColumns_MissesNoRowAndRepeatsNone()
    {
        var lite = new SqliteDialect();
        var map = await _w.Shop.CreateMapAsync(lite);
        var schema = await _w.World.GetRuntime<SqlConnectionRuntime>(_w.Connection).GetSchemaAsync(CancellationToken.None);
        var queries = new RecordQueries(new MappedDatabase(map, schema, lite));
        var seen = new List<string>();
        for (RecordKey? after = null; ;)
        {
            var query = queries.Page(Ref("OrderLines"), [], [], after, 1);
            var rows = query.Read(await _w.World.GetRuntime<SqlConnectionRuntime>(_w.Connection).SelectAsync(query.Select, CancellationToken.None));
            seen.Add(rows.Rows[0].Key!.Text);
            if (!rows.Truncated)
                break;
            after = rows.Rows[^1].Key;
        }
        Assert.Equal(["1042, 1", "1042, 2", "1043, 1", "1044, 1"], seen);
    }

    [Theory]
    [InlineData("Number", "A-", SqlComparison.StartsWith)]
    [InlineData("Number", "= A-1042", SqlComparison.Equal)]
    [InlineData("StatusId", "3", SqlComparison.Equal)]
    [InlineData("StatusId", "<> 3", SqlComparison.NotEqual)]
    [InlineData("StatusId", "<=3", SqlComparison.LessOrEqual)]
    [InlineData("StatusId", "not empty", SqlComparison.IsNotNull)]
    [InlineData("StatusId", " EMPTY ", SqlComparison.IsNull)]
    public async Task AFilterBox_SaysHowToCompare(string column, string text, SqlComparison expected)
    {
        var lite = new SqliteDialect();
        var schema = await _w.World.GetRuntime<SqlConnectionRuntime>(_w.Connection).GetSchemaAsync(CancellationToken.None);
        var database = new MappedDatabase(await _w.Shop.CreateMapAsync(lite), schema, lite);
        Assert.Equal(expected, new RecordQueries(database).Filter(database.Find(Ref("Orders"))!.Column(column)!, text)!.Comparison);
    }

    // Several databases

    [AvaloniaFact]
    public async Task Switching_ClearsThePage_AndLooksUpTheSameValuesInTheOther()
    {
        using var other = new ShopDatabase();
        _w.Secrets.Set("test", other.ConnectionString);
        var test = _w.AddConnection("Shop test", "test");
        Set(test, "environment", WorldValue.Of("Test"));
        Set(test, "environmentColor", WorldValue.Of("#FFD700"));
        (await WizardAsync()).Click("Create");
        var (explorer, id) = await InvestigateAsync();
        await explorer.RememberAsync();

        var bar = One(ConnectionBarObject.Type);
        var view = new ConnectionBarView(new FakeRenderContext(_w.World), bar.Id);
        _open.Add(view);
        Drive.Show(view);
        Assert.Equal("Shop", view.Get<TextBlock>("Environment").Text);
        view.Choose("Connection", "Shop test");
        await Idle(() => explorer.Record?.Connection == "Shop test");

        Assert.Equal("1042", explorer.Record!.Key.Text);
        Assert.Single(explorer.Trail);
        Assert.Equal(test, _w.World.GetSnapshot(id).References["connection"]);
        view.Apply(_w.World.GetSnapshot(bar.Id));
        Assert.Equal("Test  ·  Shop test", view.Get<TextBlock>("Environment").Text);
    }

    [AvaloniaFact]
    public async Task Production_AsksBeforeLoadingEverything_AndBeforeSearchingWithoutAnIndex()
    {
        Set(_w.Connection, "environment", WorldValue.Of("production"));
        (await WizardAsync()).Click("Create");
        Set(One(RecordExplorerObject.Type).Id, "loadAll", WorldValue.Of(true));
        var (explorer, _) = await InvestigateAsync();
        Assert.Contains("production", explorer.Question!.Text);
        Assert.All(explorer.Record!.Sections, s => Assert.Equal(SectionState.NotLoaded, s.State));
        explorer.Answer(yes: true);
        await Idle();
        Assert.All(explorer.Record.Sections, s => Assert.Equal(SectionState.Loaded, s.State));

        var finding = explorer.FindAsync("42", withoutIndex: true);
        await Idle(() => finding.IsCompleted);
        Assert.NotNull(explorer.Question);
        Assert.Null(explorer.Places);
        explorer.Answer(yes: false);
        Assert.Null(explorer.Places);
        finding = explorer.FindAsync("42"); // only with an index: nothing to ask
        await Idle(() => finding.IsCompleted);
        Assert.Null(explorer.Question);
        Assert.NotEmpty(explorer.Places!);
    }
}
