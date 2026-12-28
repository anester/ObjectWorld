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
using ObjectWorld.Persistence;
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

    // Care with data

    [AvaloniaFact]
    public async Task AfterASession_NoValueOfARowIsInTheWorldOrTheLog()
    {
        const string marker = "MARKER7Q";
        _w.Shop.Execute($"UPDATE Orders SET Number = '{marker}-1', Note = '{marker}-2' WHERE Id = 1042; UPDATE Customers SET Name = '{marker}-3'; UPDATE ShipmentEvents SET Message = '{marker}-4'; UPDATE Statuses SET Name = '{marker}-5'");
        (await WizardAsync()).Click("Create");
        var table = await WizardAsync();
        table.Choose("Kind of page", "One table: filters and rows");
        table.Click("Create");
        foreach (var each in All(RecordExplorerObject.Type))
        {
            var runtime = _w.World.GetRuntime<RecordExplorerRuntime>(each.Id);
            async Task Do(Task work) => await Idle(() => work.IsCompleted);
            await Do(runtime.OpenAsync("Orders by Number", new Dictionary<string, string> { ["Number"] = $"{marker}-1" }));
            Assert.Contains(marker, runtime.Record!.Title);
            foreach (var section in runtime.Record.Sections)
                await Do(runtime.LoadAsync(section));
            await Do(runtime.RememberAsync());
            await Do(runtime.CompareAsync(runtime.Snapshots[0], []));
            await Do(runtime.FindAsync($"{marker}-1"));
            await Do(runtime.OpenAsync("Orders by Number", new Dictionary<string, string> { ["Number"] = $"{marker}-9" })); // not found
            await Do(runtime.OpenRecordAsync("Orders", [$"{marker}-8"])); // doesn't fit
        }
        var view = _w.World.GetRuntime<RecordTableRuntime>(One(RecordTableObject.Type).Id);
        var searching = view.SearchAsync(new Dictionary<string, string> { ["Number"] = marker });
        await Idle(() => searching.IsCompleted);
        var selecting = view.SelectAsync(view.Rows!.Rows.Single());
        await Idle(() => selecting.IsCompleted);

        // The running world has them, for bindings; the saved one and the log don't.
        Assert.Contains(marker, _w.World.GetSnapshot(One(RecordTableObject.Type).Id).GetProperty("row").ToString());
        var saved = WorldDocumentSerializer.Serialize(_w.World.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, _w.World.Types, _w.World.Contents);
        Assert.DoesNotContain(marker, System.Text.Encoding.UTF8.GetString(saved));
        foreach (var file in _w.World.Files.Entries.Values.Where(f => f.Content is not null))
        {
            using var reader = new StreamReader(_w.World.Contents.Open(file.Content!.Value));
            Assert.DoesNotContain(marker, await reader.ReadToEndAsync(CancellationToken.None));
        }
        Assert.DoesNotContain(_w.World.Diagnostics.Entries, e => e.ToString().Contains(marker, StringComparison.Ordinal));
        Assert.DoesNotContain(_w.Raised, r => r.Slot is "Failed" or "NotFound" && r.Data?.ToString()?.Contains(marker, StringComparison.Ordinal) == true);
    }

    private static string Repository()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "ObjectWorld.sln")))
            folder = folder.Parent;
        return folder.FullName;
    }

    /// <summary>What differs between databases is in their dialects. Only texts for people may say which ones there are.</summary>
    [Fact]
    public void TheSharedCode_NamesNoDatabase()
    {
        var files = new[] { "src/ObjectWorld.Extensibility.Sql", "extensions/ObjectWorld.Extensions.SqlTools" }
            .SelectMany(f => Directory.EnumerateFiles(Path.Combine(Repository(), f), "*.cs")).ToList();
        Assert.True(files.Count > 20);
        foreach (var file in files)
        {
            var code = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(file), @"(^|\s)//[^\r\n]*", "");
            code = System.Text.RegularExpressions.Regex.Replace(code, "SQL Server (and|or) PostgreSQL", "");
            Assert.False(System.Text.RegularExpressions.Regex.IsMatch(code, "sql ?server|mssql|postgres|npgsql|sqlite|mysql|oracle|\"pg\\.", System.Text.RegularExpressions.RegexOptions.IgnoreCase), $"{Path.GetFileName(file)} names a database.");
        }
    }

    /// <summary>The sample's script and map, here in a third database.</summary>
    [Fact]
    public async Task TheSamplesMap_FitsTheDatabaseItsScriptMakes()
    {
        using var stream = File.OpenRead(Path.Combine(Repository(), "samples", "data-page.oworld.json"));
        using var json = await System.Text.Json.JsonDocument.ParseAsync(stream, cancellationToken: CancellationToken.None);
        var file = json.RootElement.GetProperty("files").EnumerateArray().Single();
        var map = DataMap.Read(Bytes(file), out var error);
        Assert.Null(error);

        using var shop = new ShopDatabase();
        shop.Execute("DROP VIEW OrderNames; " + string.Concat(new[] { "ShipmentEvents", "OrderShipments", "OrderLines", "ImportMessages", "Shipments", "Orders", "Carriers", "Products", "Customers", "Statuses" }.Select(t => $"DROP TABLE {t};")));
        shop.Execute(await File.ReadAllTextAsync(Path.Combine(Repository(), "samples", "data-page.sql"), CancellationToken.None));
        var lite = new SqliteDialect();
        var database = new MappedDatabase(map!, await shop.ReadSchemaAsync(lite), lite);
        Assert.DoesNotContain(database.Problems, p => p.IsOff);
        Assert.Equal(3, database.Starts.Count);
        Assert.Equal(4, database.Sections.Count);
        var queries = new RecordQueries(database);
        var found = queries.Lookup(database.Starts[0], new Dictionary<string, IReadOnlyList<string>> { ["order_number"] = ["A-1042"] }, 10);
        var order = found.Read(await SqlExecutor.SelectAsync(lite, shop.Settings, found.Select, CancellationToken.None)).Rows.Single();
        Assert.Contains(order.Cells.SelectMany(c => c.Links), l => l.Label == "Failed");
        int[] expected = [2, 2, 3, 2];
        for (var i = 0; i < 4; i++)
        {
            var section = queries.Section(order.Key!, database.Sections[i], 100);
            Assert.Equal(expected[i], section.Read(await SqlExecutor.SelectAsync(lite, shop.Settings, section.Select, CancellationToken.None)).Rows.Count);
        }

        static byte[] Bytes(System.Text.Json.JsonElement file) => file.EnumerateObject().Where(p => p.Value.ValueKind == System.Text.Json.JsonValueKind.String).Select(p => p.Value.GetString()!)
            .Where(t => t.Length > 200).Select(t => t[0] == '{' ? System.Text.Encoding.UTF8.GetBytes(t) : Convert.FromBase64String(t)).Single();
    }
}
