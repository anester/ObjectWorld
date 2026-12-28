using System.Text;
using static ObjectWorld.Extensibility.Sql.Tests.ShopDatabase;

namespace ObjectWorld.Extensibility.Sql.Tests;

/// <summary>Spec 44.5: the map's file, and laying it over a database.</summary>
public sealed class DataMapTests : IDisposable
{
    private static readonly SqliteDialect Dialect = new();
    private readonly ShopDatabase _shop = new();

    public void Dispose() => _shop.Dispose();

    private static DataMap Full => new()
    {
        Tables = [new(new("a.b", "Odd \"name\"")) { Title = "注文", Label = ["Name"], Hidden = ["x"], First = ["y"], Key = ["k1", "k2"] }, new(new("shop", "Plain"))],
        Links = [new("l1", new("a.b", "Odd \"name\""), ["p", "q"], new("shop", "Plain"), ["r", "s"]) { Origin = DataMapLinkOrigin.Suggested, Name = "to", ReverseName = "back", Conditions = [new("Type", "Order")] }],
        Starts = [new("By store", new("shop", "Plain"), [new("Store") { Label = "The store", Type = "int", Optional = true, Choices = new(new("shop", "Stores"), "Id", "Name") }]) { Sql = "SELECT 1" }],
        Sections = [new("Events", new("shop", "Plain")) { Tab = "More", Path = [new("l1", true)], Columns = [new(1, "c")], Filters = [new("c", SqlComparison.StartsWith, "x")], Sort = [new("c", true)] }],
        Dismissed = ["something"],
    };

    [Fact]
    public void File_KeepsEverything_AsReadableJson()
    {
        var bytes = Full.Write();
        var text = Encoding.UTF8.GetString(bytes);

        Assert.Contains("注文", text);
        Assert.Contains("\"origin\": \"suggested\"", text);
        Assert.DoesNotContain("signature", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain('\r', text);
        var again = DataMap.Read(bytes, out var error);
        Assert.Null(error);
        Assert.Equal(bytes, again!.Write());
        Assert.Equal(Full.Links[0].Signature, again.Links[0].Signature);
        Assert.NotNull(DataMap.Read((byte[])[0xEF, 0xBB, 0xBF, .. bytes], out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("""{"format":"other","version":1,"map":{}}""")]
    [InlineData("""{"format":"objectworld.datamap","version":2,"map":{}}""")]
    [InlineData("""{"format":"objectworld.datamap","version":1}""")]
    [InlineData("""{"format":"objectworld.datamap","version":1,"map":{"rows":[]}}""")]
    [InlineData("""{"format":"objectworld.datamap","version":1,"map":{"tables":null}}""")]
    [InlineData("""{"format":"objectworld.datamap","version":1,"map":{"tables":[{"table":{"schema":"s","name":"t"}},{"table":{"schema":"s","name":"t"}}]}}""")]
    [InlineData("""{"format":"objectworld.datamap","version":1,"map":{"links":[{"id":"a","from":{"schema":"s","name":"t"},"fromColumns":["x"],"to":{"schema":"s","name":"t"},"toColumns":[]}]}}""")]
    public void WhatIsNotAWholeMap_IsRefused_WithAReason(string text)
    {
        Assert.Null(DataMap.Read(Encoding.UTF8.GetBytes(text), out var error));
        Assert.StartsWith("The data map can't be read: ", error);
    }

    [Fact]
    public async Task ForeignKeys_AreUsed_WithoutBeingInTheMap_UnlessTakenOut()
    {
        var schema = await _shop.ReadSchemaAsync(Dialect);
        var map = DataMapEditing.AddTables(new DataMap(), Dialect, schema.Tables);
        var database = new MappedDatabase(map, schema, Dialect);

        Assert.Equal(schema.ForeignKeys.Count, database.Links.Count);
        Assert.All(database.Links, l => Assert.Equal(DataMapLinkOrigin.Declared, l.Map.Origin));
        Assert.Equal(database.Links.Count, database.Links.Select(l => l.Map.Id).Distinct().Count());

        var status = database.Links.Single(l => l.From.Map.Table == Ref("Orders") && l.To.Map.Table == Ref("Statuses"));
        Assert.True(status.IsToOne);
        Assert.Contains("Orders (StatusId)", status.SlowReason);
        Assert.Null(database.Links.Single(l => l.FromColumns[0].Name == "CustomerId").SlowReason);

        // Saving one doesn't double it.
        Assert.Equal(database.Links.Count, new MappedDatabase(DataMapEditing.AddLinks(map, [status.Map]), schema, Dialect).Links.Count);
        Assert.Equal(database.Links.Count - 1, new MappedDatabase(DataMapEditing.RemoveLink(map, status.Map), schema, Dialect).Links.Count);
    }

    [Fact]
    public async Task Tables_KnowTheirKeyLabelAndColumns()
    {
        var schema = await _shop.ReadSchemaAsync(Dialect);
        var map = await _shop.CreateMapAsync(Dialect);
        var database = new MappedDatabase(map, schema, Dialect);

        Assert.Equal(["OrderId", "LineNo"], database.Find(Ref("OrderLines"))!.Key.Select(c => c.Name));
        Assert.Equal(["Name"], database.Find(Ref("Customers"))!.Label.Select(c => c.Name));
        Assert.Equal(["Number"], database.Find(Ref("Orders"))!.Label.Select(c => c.Name));
        Assert.Empty(database.Find(Ref("OrderNames"))!.Key);
        Assert.Equal(["OrderShipments"], database.Tables.Where(t => t.IsJoinTable).Select(t => t.Info.Name));

        var changed = map with { Tables = [.. map.Tables.Select(t => t.Table.Name switch
        {
            "OrderNames" => t with { Key = ["orderid"], First = ["Customer"], Hidden = ["Number"] },
            "Orders" => t with { Key = ["Id", "Gone"] },
            _ => t,
        })] };
        database = new MappedDatabase(changed, schema, Dialect);
        Assert.Equal(["OrderId"], database.Find(Ref("OrderNames"))!.Key.Select(c => c.Name));
        Assert.Equal(["Customer", "OrderId"], database.Find(Ref("OrderNames"))!.Columns.Select(c => c.Name));
        Assert.Equal(["Id"], database.Find(Ref("Orders"))!.Key.Select(c => c.Name)); // half a key isn't used
        Assert.Contains(database.Problems, p => p.Text.Contains("Gone") && !p.IsOff);
    }

    [Fact]
    public async Task WhatADatabaseDoesNotHave_TurnsOffOnlyWhatUsesIt()
    {
        var map = await _shop.CreateMapAsync(Dialect);
        var link = map.Links.Single(l => l.From == Ref("Shipments") && l.To == Ref("Carriers"));
        var events = map.Links.Single(l => l.From == Ref("ShipmentEvents"));
        map = map with
        {
            Starts = [new("Order", Ref("Orders"), [new("Number")]), new("Carrier", Ref("Carriers"), [new("Id")]), new("Gone", Ref("Orders"), [new("Gone")]),
                new("View", Ref("OrderNames"), []) { Sql = "SELECT 1" }, new("Pick", Ref("Orders"), [new("StatusId") { Choices = new(Ref("Carriers"), "Id") }])],
            Sections = [new("Lines", Ref("Orders")) { Path = [new(map.Links.Single(l => l.From == Ref("OrderLines") && l.To == Ref("Orders")).Id, true)] },
                new("Shipments of it", Ref("Carriers")) { Path = [new(link.Id, true)] }, new("Broken", Ref("Orders")) { Path = [new(events.Id, true)] }],
        };
        _shop.Execute("DROP TABLE Carriers; ALTER TABLE ShipmentEvents DROP COLUMN Message;");
        var database = new MappedDatabase(map, await _shop.ReadSchemaAsync(Dialect), Dialect);

        Assert.Equal(["Order"], database.Starts.Select(s => s.Name));
        Assert.Equal(["Lines"], database.Sections.Select(s => s.Name));
        Assert.Equal("OrderLines", Assert.Single(database.PathOf(database.Sections[0])).Target.Info.Name);
        Assert.Null(database.FindLink(link.Id));
        Assert.NotNull(database.FindLink(events.Id));
        Assert.Contains(database.Problems, p => ReferenceEquals(p.Item, map.Find(Ref("Carriers"))) && p.IsOff);
        Assert.Contains(database.Problems, p => p.Text.Contains("doesn't begin at"));
    }

    [Fact]
    public async Task AnotherSchemaOrOtherCapitals_AreFound_WhenThereIsOnlyOne()
    {
        var schema = await _shop.ReadSchemaAsync(Dialect);
        var map = new DataMap
        {
            Tables = [new(new("shop", "orders")) { Label = ["number"] }, new(new("shop", "customers"))],
            Links = [new("c", new("shop", "orders"), ["customerid"], new("shop", "customers"), ["id"])],
        };
        var database = new MappedDatabase(map, schema, Dialect);

        Assert.Equal("Orders", database.Find(new("shop", "orders"))!.Info.Name);
        Assert.Equal("CustomerId", database.FindLink("c")!.FromColumns[0].Name);
        Assert.Contains(database.Problems, p => !p.IsOff && p.Text == "shop.orders is main.Orders in this database.");
        Assert.Single(database.Links, l => l.FromColumns[0].Name == "CustomerId"); // the foreign key is the same link

        var twice = schema with { Tables = [.. schema.Tables, .. schema.Tables.Where(t => t.Name == "Orders").Select(t => t with { Schema = "old" })] };
        Assert.Null(new MappedDatabase(map, twice, Dialect).Find(new("shop", "orders")));
        Assert.NotNull(new MappedDatabase(map with { Tables = [new(new("old", "Orders"))], Links = [] }, twice, Dialect).Find(new("old", "Orders")));
    }

    [Fact]
    public async Task AConditionOfAnotherType_TurnsTheLinkOff()
    {
        var map = await _shop.CreateMapAsync(Dialect);
        map = map with { Links = [.. map.Links.Select(l => l.Id == "messages" ? l with { Conditions = [new("Id", "Order")] } : l)] };
        var database = new MappedDatabase(map, await _shop.ReadSchemaAsync(Dialect), Dialect);
        Assert.Null(database.FindLink("messages"));
        Assert.Contains(database.Problems, p => ReferenceEquals(p.Item, map.FindLink("messages")) && p.Text.Contains("not a value for Id"));
    }

    [Fact]
    public async Task RemovingATable_TakesWhatUsesItWithIt()
    {
        var map = await _shop.CreateMapAsync(Dialect);
        var line = map.Links.Single(l => l.From == Ref("OrderLines") && l.To == Ref("Orders"));
        map = map with
        {
            Starts = [new("Line", Ref("OrderLines"), [new("OrderId")]), new("Order", Ref("Orders"), [new("Id")])],
            Sections = [new("Lines", Ref("Orders")) { Path = [new(line.Id, true)] }],
        };
        map = DataMapEditing.RemoveTable(map, Ref("OrderLines"));
        Assert.Null(map.Find(Ref("OrderLines")));
        Assert.DoesNotContain(map.Links, l => l.From == Ref("OrderLines"));
        Assert.Empty(map.Sections);
        Assert.Equal("Order", Assert.Single(map.Starts).Name);
        Assert.Null(map.Check());
    }

    [Fact]
    public async Task UniqueKeys_AreOfferedAsStartingPoints()
    {
        var database = new MappedDatabase(await _shop.CreateMapAsync(Dialect), await _shop.ReadSchemaAsync(Dialect), Dialect);
        Assert.Equal(["Orders by Id", "Orders by Number"], DataMapEditing.ReadyStarts(database.Find(Ref("Orders"))!).Select(s => s.Name));
        Assert.Equal(["OrderId", "LineNo"], Assert.Single(DataMapEditing.ReadyStarts(database.Find(Ref("OrderLines"))!)).Boxes.Select(b => b.Name));
    }
}

/// <summary>Spec 44.6: guessing links from names, checking them, and finding related tables.</summary>
public sealed class LinkSuggestionTests
{
    private static readonly SqliteDialect Dialect = new();

    private static SqlTableInfo Table(string name, string columns, string? key = "Id", string schema = "s") =>
        new(schema, name, false, [.. columns.Split(' ').Select(c => c.Split(':')).Select(c => new SqlColumnInfo(c[0], c.Length > 1 ? c[1] : "int"))])
        { PrimaryKey = key is null ? null : new("pk", key.Split(' '), true) };

    private static string[] Suggest(params SqlTableInfo[] tables)
    {
        var suggestions = new LinkSuggestions(Dialect, tables);
        return [.. tables.SelectMany(suggestions.From).Select(s => $"{s.From.Name}.{string.Join("+", s.FromColumns.Select(c => c.Name))}>{s.To.Name}.{string.Join("+", s.ToColumns.Select(c => c.Name))}")];
    }

    [Theory]
    [InlineData("CustomerId", "Customers", "Id")]
    [InlineData("customer_id", "customer", "id")]
    [InlineData("CUSTOMER_ID", "TBL_CUSTOMERS", "ID")]
    [InlineData("fk_customer", "Customers", "Id")]
    [InlineData("BillingCustomerId", "Customers", "Id")]
    [InlineData("CustomerId", "Customers", "CustomerId")]
    [InlineData("WarehouseNo", "Warehouses", "Id")]
    [InlineData("StatusCode", "Statuses", "Code")]
    [InlineData("CategoryId", "Categories", "Id")]
    [InlineData("OrderLineId", "OrderLines", "Id")]
    public void UsualNames_AreRecognized(string column, string table, string key) =>
        Assert.Equal([$"Orders.{column}>{table}.{key}"], Suggest(Table("Orders", $"Id {column}"), Table(table, key, key)));

    [Theory]
    [InlineData("CustomerId:varchar")] // another type
    [InlineData("Customer")] // not a key by its name
    [InlineData("Code")]
    [InlineData("ProductId")]
    public void OthersAreNot(string column) => Assert.Empty(Suggest(Table("Orders", $"Id {column}"), Table("Customers", "Id Code", "Id")));

    [Fact]
    public void SpecialCases()
    {
        Assert.Equal(["Orders.ParentId>Orders.Id"], Suggest(Table("Orders", "Id ParentId")));
        Assert.Equal(["Orders.ParentOrderId>Orders.Id"], Suggest(Table("Orders", "Id ParentOrderId")));
        Assert.Equal(["ShipmentLines.OrderId+LineNo>OrderLines.OrderId+LineNo"], Suggest(Table("ShipmentLines", "Id OrderId LineNo"), Table("OrderLines", "OrderId LineNo", "OrderId LineNo")));
        // A table that shares its key points at the main one, not the other way round.
        Assert.Equal(["OrderNotes.OrderId>Orders.OrderId"], Suggest(Table("Orders", "OrderId", "OrderId"), Table("OrderNotes", "OrderId", "OrderId")));
        Assert.Equal(["Lines.OrderId>Orders.OrderId"], Suggest(Table("Orders", "OrderId", "OrderId"), Table("OrderNotes", "OrderId:varchar", "OrderId"), Table("Lines", "Id OrderId")));
        // The table of the same schema, when both have one.
        Assert.Equal(["Orders.CustomerId>Customers.Id"], Suggest(Table("Orders", "Id CustomerId"), Table("Customers", "Id"), Table("Customers", "Id", schema: "old")));
        // Without any key, a column called Id is taken for one.
        Assert.Equal(["Orders.CustomerId>Customers.Id"], Suggest(Table("Orders", "Id CustomerId", null), Table("Customers", "Id Name", null)));
    }

    [Fact]
    public async Task WithoutForeignKeys_AcceptedSuggestions_GiveTheSameLinks()
    {
        using var with = new ShopDatabase();
        using var without = new ShopDatabase(foreignKeys: false);
        Assert.Empty((await without.ReadSchemaAsync(Dialect)).ForeignKeys);

        static string[] Links(DataMap map) => [.. map.Links.Select(l => l.Signature).Order(StringComparer.Ordinal)];
        var (first, second) = (await with.CreateMapAsync(Dialect), await without.CreateMapAsync(Dialect));
        Assert.Equal(Links(first), Links(second));
        Assert.All(second.Links.Where(l => l.Id != "messages"), l => Assert.Equal(DataMapLinkOrigin.Suggested, l.Origin));
    }

    [Fact]
    public async Task ADismissedSuggestion_DoesNotComeBack()
    {
        using var shop = new ShopDatabase(foreignKeys: false);
        var schema = await shop.ReadSchemaAsync(Dialect);
        var map = DataMapEditing.AddTables(new DataMap(), Dialect, schema.Tables);
        var suggested = DataMapEditing.Suggest(new MappedDatabase(map, schema, Dialect));
        Assert.All(suggested, s => Assert.NotEmpty(s.Reason));

        map = DataMapEditing.Dismiss(map, [suggested[0].Link]);
        Assert.Equal(suggested.Count - 1, DataMapEditing.Suggest(new MappedDatabase(map, schema, Dialect)).Count);
        map = DataMapEditing.AddLinks(map, [suggested[1].Link]);
        Assert.Equal(suggested.Count - 2, DataMapEditing.Suggest(new MappedDatabase(map, schema, Dialect)).Count);
    }

    [Fact]
    public async Task CheckingALink_SaysHowManyValuesAreFound()
    {
        using var shop = new ShopDatabase();
        var database = new MappedDatabase(await shop.CreateMapAsync(Dialect), await shop.ReadSchemaAsync(Dialect), Dialect);
        async Task<string> Check(MappedLink link) =>
            DataMapEditing.DescribeCheck(await SqlExecutor.SelectAsync(Dialect, shop.Settings, DataMapEditing.CheckQuery(link), CancellationToken.None));

        Assert.Equal("2 of 3 found", await Check(database.Links.Single(l => l.FromColumns[0].Name == "CustomerId")));
        Assert.Equal("1 of 1 found", await Check(database.FindLink("messages")!)); // only the values its condition allows
        shop.Execute("DELETE FROM ImportMessages");
        Assert.Equal("There are no values to check.", await Check(database.FindLink("messages")!));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RelatedTables_AreFoundByTheNumberOfSteps(bool foreignKeys)
    {
        using var shop = new ShopDatabase(foreignKeys);
        var schema = await shop.ReadSchemaAsync(Dialect);
        string[] Names(int steps) => [.. DataMapEditing.Related(schema, Dialect, schema.Find("main", "Carriers")!, steps).Select(r => r.Table.Name).Order()];

        Assert.Equal(["Carriers"], Names(0));
        Assert.Equal(["Carriers", "Shipments"], Names(1));
        Assert.Equal(["Carriers", "OrderShipments", "ShipmentEvents", "Shipments", "Statuses"], Names(2));
        Assert.Contains("Orders", Names(3));
    }

    [Fact]
    public void AVeryLargeSchema_IsHandled()
    {
        var tables = Enumerable.Range(0, 5000).Select(i => Table($"Thing{(char)('A' + i % 26)}{i}", $"Id Name:varchar Parent Thing{(char)('A' + (i + 1) % 26)}{i + 1}Id")).ToList();
        var schema = new SqlSchema(tables, false);
        Assert.Equal(4, DataMapEditing.Related(schema, Dialect, tables[0], 3).Count);
        var map = DataMapEditing.AddTables(new DataMap(), Dialect, tables);
        var database = new MappedDatabase(map, schema, Dialect);
        var suggested = DataMapEditing.Suggest(database);
        Assert.Equal(4999, suggested.Count);
        map = DataMapEditing.AddLinks(map, suggested.Select(s => s.Link));
        Assert.Equal(4999, new MappedDatabase(map, schema, Dialect).Links.Count);
        Assert.NotNull(DataMap.Read(map.Write(), out _));
    }
}
