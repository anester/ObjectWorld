using static ObjectWorld.Extensibility.Sql.Tests.ShopDatabase;

namespace ObjectWorld.Extensibility.Sql.Tests;

/// <summary>Spec 44.7 to 44.11 without a screen: lookups, labels, paths, finding a value, comparing.</summary>
public sealed class RecordQueryTests : IDisposable
{
    private static readonly SqliteDialect Dialect = new();
    private readonly ShopDatabase _with = new();
    private readonly ShopDatabase _without = new(foreignKeys: false);

    public void Dispose()
    {
        _with.Dispose();
        _without.Dispose();
    }

    private ShopDatabase Shop(bool foreignKeys) => foreignKeys ? _with : _without;

    private static async Task<RecordQueries> Queries(ShopDatabase shop, Func<DataMap, DataMap>? change = null)
    {
        var map = await shop.CreateMapAsync(Dialect);
        return new RecordQueries(new MappedDatabase(change?.Invoke(map) ?? map, await shop.ReadSchemaAsync(Dialect), Dialect));
    }

    private static async Task<RecordRows> Run(ShopDatabase shop, RecordQuery query)
    {
        SqlReadOnlyCheck.Check(query.Select.ToScript(Dialect), Dialect.TextRules, false);
        return query.Read(await SqlExecutor.SelectAsync(Dialect, shop.Settings, query.Select, CancellationToken.None));
    }

    private static async Task<long> Count(ShopDatabase shop, RecordQuery query) =>
        (long)(await SqlExecutor.SelectAsync(Dialect, shop.Settings, query.CountSelect, CancellationToken.None)).Rows[0][0]!;

    private static Dictionary<string, IReadOnlyList<string>> Values(params (string Name, string Value)[] values) => values.ToDictionary(v => v.Name, v => (IReadOnlyList<string>)v.Value.Split('\n'));

    private static string Show(RecordRow row, string column)
    {
        var cell = row.Cells.Single(c => c.Column.Name == column);
        return cell.Text + string.Concat(cell.Links.Select(l => l.IsMissing ? " (missing)" : $" ({l.Label})"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARecord_ShowsTheLabelsOfWhatItPointsAt(bool foreignKeys)
    {
        var shop = Shop(foreignKeys);
        var queries = await Queries(shop);
        var order = Assert.Single((await Run(shop, queries.Record(queries.ParseKey(Ref("Orders"), ["1042"])))).Rows);

        Assert.Equal("A-1042", order.DisplayLabel);
        Assert.Equal("42 (Example Ltd)", Show(order, "CustomerId"));
        Assert.Equal("43 (Sample Stores)", Show(order, "ShippingCustomerId"));
        Assert.Equal("3 (Failed)", Show(order, "StatusId"));
        Assert.Equal("", Show(order, "ParentOrderId"));
        Assert.Equal(new RecordKey(Ref("Customers"), [new(new("Id", "int"), 42L)]), order.Cells.Single(c => c.Column.Name == "CustomerId").Links[0].Key);

        var next = Assert.Single((await Run(shop, queries.Record(queries.ParseKey(Ref("Orders"), ["1043"])))).Rows);
        Assert.Equal("1042 (A-1042)", Show(next, "ParentOrderId"));
        var dangling = Assert.Single((await Run(shop, queries.Record(queries.ParseKey(Ref("Orders"), ["1045"])))).Rows);
        Assert.Equal("99 (missing)", Show(dangling, "CustomerId"));

        // A link with a condition speaks only of the rows it is for.
        var message = Assert.Single((await Run(shop, queries.Record(queries.ParseKey(Ref("ImportMessages"), ["1"])))).Rows);
        Assert.Equal("1042 (A-1042)", Show(message, "EntityId"));
        var other = Assert.Single((await Run(shop, queries.Record(queries.ParseKey(Ref("ImportMessages"), ["3"])))).Rows);
        Assert.Equal("1042", Show(other, "EntityId"));
        Assert.Empty((await Run(shop, queries.Record(queries.ParseKey(Ref("Orders"), ["7"])))).Rows);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AutomaticSections_PassThroughJoinTables(bool foreignKeys)
    {
        var shop = Shop(foreignKeys);
        var queries = await Queries(shop);
        var sections = queries.AutomaticSections(queries.Database.Find(Ref("Orders"))!);
        Assert.Equal(["Import messages", "OrderLines", "OrderNames", "Orders", "Shipments"], sections.Select(s => s.Name).Order());

        var key = queries.ParseKey(Ref("Orders"), ["1042"]);
        async Task<RecordRows> Rows(string name) => await Run(shop, queries.Section(key, sections.Single(s => s.Name == name), 100));
        Assert.Equal(["77", "78"], (await Rows("Shipments")).Rows.Select(r => r.Key!.Text));
        Assert.Equal("5 (Quick Parcels)", Show((await Rows("Shipments")).Rows[0], "CarrierId"));
        Assert.Equal(["1042, 1", "1042, 2"], (await Rows("OrderLines")).Rows.Select(r => r.Key!.Text));
        Assert.Equal("1 (Kettle)", Show((await Rows("OrderLines")).Rows[0], "ProductId"));
        Assert.Equal(["1", "2"], (await Rows("Import messages")).Rows.Select(r => r.Key!.Text)); // not the one of a customer
        Assert.Equal(["1043"], (await Rows("Orders")).Rows.Select(r => r.Key!.Text));

        // Two links between the same tables are told apart.
        Assert.Equal(["Orders (CustomerId)", "Orders (ShippingCustomerId)"], queries.AutomaticSections(queries.Database.Find(Ref("Customers"))!).Select(s => s.Name).Order());
    }

    [Fact]
    public async Task ALongPath_WithColumnsOnTheWay_AFilterAndASort()
    {
        var queries = await Queries(_with);
        var order = queries.Database.Find(Ref("Orders"))!;
        var path = queries.Reachable(order).Single(r => r.Table.Info.Name == "ShipmentEvents").Paths[0];
        Assert.Equal("Orders › OrderShipments › Shipments › ShipmentEvents", queries.Describe(order, path));
        var key = queries.ParseKey(Ref("Orders"), ["1042"]);
        var section = new DataMapSection("Events", Ref("Orders")) { Path = [.. path.Select(RecordQueries.Saved)], Columns = [new(2, "Weight")], Sort = [new("Id", true)] };

        var query = queries.Section(key, section, 100);
        var rows = await Run(_with, query);
        Assert.Equal(["3", "2", "1"], rows.Rows.Select(r => r.Key!.Text));
        Assert.Equal(("Shipments", "0.5"), (rows.Rows[0].Way[0].Title, rows.Rows[0].Way[0].Cell.Text));
        Assert.Equal(3, await Count(_with, query));

        rows = await Run(_with, queries.Section(key, section with { Filters = [new("Message", SqlComparison.StartsWith, "Picked")] }, 100));
        Assert.Equal(["3", "1"], rows.Rows.Select(r => r.Key!.Text));
        rows = await Run(_with, queries.Section(key, section, 2));
        Assert.True(rows.Truncated);
        Assert.Equal(2, rows.Rows.Count);
    }

    [Fact]
    public async Task ARowReachedTwice_IsShownOnce_WithTheNumberOfTimes()
    {
        var queries = await Queries(_with);
        var carrier = queries.Database.Find(Ref("Carriers"))!;
        var path = queries.Reachable(carrier).Single(r => r.Table.Info.Name == "Orders").Paths[0];
        var rows = await Run(_with, queries.Section(queries.ParseKey(Ref("Carriers"), ["5"]), new("Orders", Ref("Carriers")) { Path = [.. path.Select(RecordQueries.Saved)] }, 100));
        Assert.Equal([("1042", 2), ("1043", 1)], rows.Rows.Select(r => (r.Key!.Text, r.Times)));
    }

    [Fact]
    public async Task Paths_GoEveryWay_WithoutGoingRound()
    {
        var queries = await Queries(_with);
        var order = queries.Database.Find(Ref("Orders"))!;
        var reachable = queries.Reachable(order);

        var customers = reachable.Single(r => r.Table.Info.Name == "Customers").Paths;
        Assert.Contains("Orders › Customers (CustomerId)", customers.Select(p => queries.Describe(order, p)));
        Assert.Contains("Orders › Customers (ShippingCustomerId)", customers.Select(p => queries.Describe(order, p)));
        Assert.Single(reachable.Single(r => r.Table == order).Paths[0]); // to itself, over its own link
        Assert.All(reachable.SelectMany(r => r.Paths), p =>
        {
            Assert.InRange(p.Count, 1, 6);
            var visited = p.Where(s => s.Source != s.Target).Select(s => s.Target).ToList();
            Assert.Equal(visited.Count, visited.Distinct().Count());
        });
        Assert.All(reachable, r => Assert.Equal(r.Paths.Min(p => p.Count), r.Paths[0].Count));
    }

    [Fact]
    public async Task SixSteps_AreFollowed()
    {
        _with.Execute(string.Concat(Enumerable.Range(1, 7).Select(i => $"CREATE TABLE Step{i} (Id INTEGER PRIMARY KEY, Before int REFERENCES Step{i - 1 + (i == 1 ? 1 : 0)}(Id)); INSERT INTO Step{i} VALUES ({i}, {i - 1});")));
        var queries = await Queries(_with);
        var root = queries.Database.Find(Ref("Step1"))!;
        var reachable = queries.Reachable(root);
        var last = reachable.Single(r => r.Table.Info.Name == "Step7").Paths.Single(p => p.Count == 6);
        Assert.Equal("7", Assert.Single((await Run(_with, queries.Section(queries.ParseKey(Ref("Step1"), ["1"]), new("Last", Ref("Step1")) { Path = [.. last.Select(RecordQueries.Saved)] }, 10))).Rows).Key!.Text);
    }

    [Fact]
    public async Task Lookups_ByOneBoxSeveralBoxesAndAPastedList()
    {
        var queries = await Queries(_with);
        var number = new DataMapStart("Number", Ref("Orders"), [new("Number")]);
        async Task<string[]> Find(DataMapStart start, params (string, string)[] values) => [.. (await Run(_with, queries.Lookup(start, Values(values), 100))).Rows.Select(r => r.DisplayLabel)];

        Assert.Equal(["A-1042"], await Find(number, ("Number", "  A-1042\t")));
        Assert.Empty(await Find(number, ("Number", "x' OR '1'='1")));
        Assert.Equal(["A-1042", "B-1"], await Find(number, ("Number", "B-1\nA-1042\n\nnone")));

        var store = new DataMapStart("Store", Ref("Orders"), [new("Store"), new("Year") { Optional = true }]);
        Assert.Equal(["B-1", "B-2"], await Find(store, ("Store", "South"), ("Year", "")));
        Assert.Empty(await Find(store, ("Store", "South"), ("Year", "1999")));
        Assert.Contains("Store is empty", Assert.Throws<FormatException>(() => queries.Lookup(store, Values(("Year", "2026")), 1)).Message);
        Assert.Contains("not a value for Year", Assert.Throws<FormatException>(() => queries.Lookup(store, Values(("Store", "South"), ("Year", "last")), 1)).Message);
        Assert.Contains("at least one", Assert.Throws<FormatException>(() => queries.Lookup(new("All", Ref("Orders"), [new("Year") { Optional = true }]), Values(), 1)).Message);

        var choices = await SqlExecutor.SelectAsync(Dialect, _with.Settings, queries.Choices(new(Ref("Statuses"), "Id", "Name")), CancellationToken.None);
        Assert.Equal(["Failed", "New", "Sent"], choices.Rows.Select(r => r[1]));
    }

    [Fact]
    public async Task ALookupByQuery_ReturnsKeys()
    {
        var queries = await Queries(_with);
        var start = new DataMapStart("Shipment", Ref("Orders"), [new("shipment") { Type = "int" }, new("store") { Optional = true, Type = "varchar(50)" }])
        {
            Sql = "SELECT o.Number, o.id FROM Orders o JOIN OrderShipments s ON s.OrderId = o.Id WHERE s.ShipmentId = @shipment AND (@store IS NULL OR o.Store = @store)",
        };
        async Task<string[]> Find(DataMapStart s, params (string, string)[] values) =>
            [.. queries.KeysOf(Ref("Orders"), await SqlExecutor.ReadTextAsync(Dialect, _with.Settings, s.Sql!, queries.Parameters(s, Values(values)), 100, CancellationToken.None)).Select(k => k.Text)];

        Assert.Equal(["1042", "1043"], (await Find(start, ("shipment", "78"))).Order());
        Assert.Empty(await Find(start, ("shipment", "78"), ("store", "South")));
        Assert.Contains("must return the key of Orders: Id", (await Assert.ThrowsAsync<InvalidOperationException>(() => Find(start with { Sql = "SELECT 1 AS x" }, ("shipment", "1")))).Message);
        await Assert.ThrowsAsync<SqlReadOnlyException>(() => Find(start with { Sql = "DELETE FROM Orders" }, ("shipment", "1")));
        Assert.Equal(4, _with.Settings.MaxRows > 0 ? (await Run(_with, queries.Records([.. new[] { "1042", "1043", "1044", "1045", "9" }.Select(k => queries.ParseKey(Ref("Orders"), [k]))]))).Rows.Count : 0);
    }

    [Fact]
    public async Task FindingAValue_LooksWhereItFits_IndexedColumnsFirst()
    {
        var queries = await Queries(_with);
        var places = queries.Places("1042");
        Assert.Contains(places, p => p.ToString() == "ImportMessages.EntityId" && !p.IsIndexed);
        Assert.Contains(places, p => p.ToString() == "Orders.Number" && p.IsIndexed);
        Assert.Equal(places.Select(p => p.IsIndexed).OrderDescending(), places.Select(p => p.IsIndexed));
        Assert.DoesNotContain(queries.Places("A-1042"), p => p.Column.DataType == "int");

        var counts = new Dictionary<string, long>();
        foreach (var place in places)
            counts[place.ToString()] = await Count(_with, queries.Rows(place, 1));
        Assert.Equal((1, 1, 2, 2, 3), (counts["Orders.Id"], counts["Orders.ParentOrderId"], counts["OrderLines.OrderId"], counts["OrderShipments.OrderId"], counts["ImportMessages.EntityId"]));
        Assert.Equal(["Imported", "Carrier refused", "Another kind of thing"], (await Run(_with, queries.Rows(places.Single(p => p.ToString() == "ImportMessages.EntityId"), 10))).Rows.Select(r => Show(r, "Message")));
    }

    [Fact]
    public async Task Text_ToPaste_HasItsValues_AndNamedParametersForAQuery()
    {
        var queries = await Queries(_with);
        var lookup = queries.Lookup(new("Number", Ref("Orders"), [new("Number")]), Values(("Number", "it's")), 10).Select;
        Assert.Contains("\"Number\" = 'it''s'", lookup.ToScript(Dialect));
        Assert.EndsWith("LIMIT 10", lookup.ToScript(Dialect));

        var (sql, parameters) = queries.Record(queries.ParseKey(Ref("OrderLines"), ["1042", "2"])).Select.ToQuery(Dialect);
        Assert.Equal(["@OrderId", "@LineNo"], parameters.Select(p => p.Name));
        Assert.Contains("\"LineNo\" = @LineNo", sql);
        Assert.DoesNotContain("1042", sql);
    }

    private async Task<RecordSnapshot> Remember(RecordQueries queries, string id)
    {
        var key = queries.ParseKey(Ref("Orders"), [id]);
        var record = await Run(_with, queries.Record(key));
        var sections = new List<SnapshotSection>();
        foreach (var section in queries.AutomaticSections(queries.Database.Find(Ref("Orders"))!))
            sections.Add(SnapshotSection.Of(section.Name, await Run(_with, queries.Section(key, section, RecordSnapshot.MaxRows))));
        return new(DateTimeOffset.UnixEpoch, "Shop", key, "Order", SnapshotSection.Of("Order", record), sections);
    }

    [Fact]
    public async Task Comparing_ShowsWhatWasAddedRemovedAndChanged()
    {
        var queries = await Queries(_with);
        var before = await Remember(queries, "1042");
        Assert.Contains("Nothing is different", RecordComparison.Compare(before, await Remember(queries, "1042"), []).ToText());

        _with.Execute("""
            UPDATE Orders SET StatusId = 2, Note = '=1+1, "now"' WHERE Id = 1042; DELETE FROM OrderLines WHERE LineNo = 2; INSERT INTO OrderLines VALUES (1042, 3, 2, 9);
            UPDATE ImportMessages SET Message = NULL WHERE Id = 1;
            """);
        var after = await Remember(queries, "1042");
        var comparison = RecordComparison.Compare(before, after, []);
        Assert.Equal(
            ["Order Changed 1042 StatusId 3 2", "Order Changed 1042 Note  =1+1, \"now\"", "OrderLines Removed 1042, 2   ", "OrderLines Added 1042, 3   ", "Import messages Changed 1 Message Imported "],
            comparison.Differences.OrderBy(d => d.Section switch { "Order" => 0, "OrderLines" => 1, _ => 2 })
                .Select(d => $"{d.Section} {d.Change} {d.Row} {d.Column} {(d.Column is null ? "" : d.Before)} {(d.Column is null ? "" : d.After)}"));
        Assert.Equal(4, RecordComparison.Compare(before, after, ["note"]).Differences.Count);
        Assert.Contains("\"'=1+1, \"\"now\"\"\"", comparison.ToCsv());
        Assert.Contains("* 1042  StatusId: 3 → 2", comparison.ToText());
    }

    [Fact]
    public void WithoutKeys_OrWithTooManyRows_TheComparisonSaysSo()
    {
        static SnapshotSection Section(bool keys, bool truncated, params string[] values) => new("Rows", ["Name"], [.. values.Select((v, i) => (keys ? $"{i}" : "", (IReadOnlyList<string?>)[v]))], keys, truncated);
        static RecordSnapshot Snapshot(SnapshotSection rows) => new(default, "Shop", new(Ref("Orders"), []), "Order", Section(true, false, "x"), [rows]);

        var comparison = RecordComparison.Compare(Snapshot(Section(false, false, "a", "a", "b")), Snapshot(Section(false, false, "a", "c")), []);
        Assert.Equal([(RowChange.Removed, "Name: a"), (RowChange.Removed, "Name: b"), (RowChange.Added, "Name: c")], comparison.Differences.Select(d => (d.Change, d.Before ?? d.After!)));
        Assert.Contains(comparison.Notes, n => n.Contains("no key"));
        Assert.Contains(RecordComparison.Compare(Snapshot(Section(true, true, "a")), Snapshot(Section(true, false, "a")), []).Notes, n => n.Contains("more than"));
    }
}
