using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Files;
using ObjectWorld.Extensibility.Sql;
using static ObjectWorld.Extensibility.Sql.Tests.ShopDatabase;

namespace ObjectWorld.Extensions.SqlTools.Tests;

/// <summary>Spec 44.6: making a map in its editor.</summary>
public sealed class DataMapEditorTests : IDisposable
{
    private readonly ShopWorld _w = new(foreignKeys: false);
    private readonly FakeFile _file;
    private readonly List<IDisposable> _open = [];

    public DataMapEditorTests() => _file = new FakeFile(_w.World, new DataMap().Write());

    public void Dispose()
    {
        foreach (var view in _open) view.Dispose();
        _w.Dispose();
    }

    private DataMap Saved => DataMap.Read(_file.Contents, out _)!;

    private async Task<DataMapEditorView> Open(bool read = true)
    {
        var view = new DataMapEditorView(_file);
        _open.Add(view);
        Drive.Show(view);
        if (read)
        {
            view.Click("Read tables");
            await Drive.Until(() => view.Model.Schema is not null && !view.Model.IsBusy);
        }
        return view;
    }

    [AvaloniaFact]
    public async Task AMap_IsMadeFromATable_AndThoseAroundIt()
    {
        var view = await Open();
        Assert.Contains("11 tables and views", view.Model.Status);

        view.Click("Add tables…");
        view.Pick("Tables to add", "main.Carriers");
        view.Get<NumericUpDown>("Steps").Value = 2;
        view.Click("With linked tables");
        Assert.Equal(5, view.Items("Tables to add").Length);
        Assert.Contains("its CarrierId points at Carriers (by its name)", view.Items("Tables to add")[1]);
        view.Click("Add");
        Assert.Equal(5, Saved.Tables.Count);
        Assert.Equal(1, _file.Saves); // one undo step

        view.Tab("Links");
        view.Click("Suggest links…");
        var before = view.Items("Suggested links").Length;
        view.Pick("Suggested links", "main.Shipments (CarrierId)", "main.Shipments (StatusId)");
        view.Click("Accept");
        view.Pick("Suggested links", "main.ShipmentEvents (ShipmentId)");
        view.Click("Dismiss");
        Assert.Equal(before - 3, view.Items("Suggested links").Length);
        Assert.Equal(2, Saved.Links.Count);
        Assert.Single(Saved.Dismissed);
        Assert.Contains(view.Items("Links"), l => l.Contains("suggested, accepted") && l.Contains("May be slow: no index on main.Shipments (CarrierId)"));

        view.Pick("Links", "main.Carriers");
        view.Type("Name", "Carried by");
        Assert.Equal("Carried by", Saved.Links.Single(l => l.To == Ref("Carriers")).Name);
        view.Click("Check this link");
        await Drive.Until(() => view.Get<TextBlock>("Result of the check").Text == "1 of 1 found.");
        view.Click("Remove");
        Assert.Single(Saved.Links);
    }

    [AvaloniaFact]
    public async Task TablesAndTheirColumns_AreDescribed()
    {
        _file.Change((await _w.Shop.CreateMapAsync(new Extensibility.Sql.Tests.SqliteDialect())).Write());
        var view = await Open();

        view.Type("Search tables", "ordernames");
        Assert.Equal("main.OrderNames\nNo key: rows can't be opened. Choose key columns.", Assert.Single(view.Items("Tables")));
        view.Pick("Tables", "OrderNames");
        view.Type("Friendly name", "Order name");
        view.Get<CheckBox>("Key: OrderId").IsChecked = true;
        view.Get<CheckBox>("First: Customer").IsChecked = true;
        view.Get<CheckBox>("Hide: Number").IsChecked = true;
        view.Get<CheckBox>("Hide: Number").IsChecked = false;

        var table = Saved.Find(Ref("OrderNames"))!;
        Assert.Equal(("Order name", "OrderId", "Customer", 0), (table.Title, Assert.Single(table.Key), Assert.Single(table.First), table.Hidden.Count));
        Assert.Equal("Order name (main.OrderNames)", Assert.Single(view.Items("Tables")));
    }

    [AvaloniaFact]
    public async Task ALinkWithSeveralColumnsAndACondition_IsAddedByHand()
    {
        _file.Change((await _w.Shop.CreateMapAsync(new Extensibility.Sql.Tests.SqliteDialect())).Write());
        var view = await Open();
        view.Tab("Links");
        view.Click("New link…");
        view.Choose("From table", "main.ImportMessages");
        view.Choose("To table", "main.OrderLines");
        view.Click("Add link");
        Assert.True(view.Model.IsError);
        view.Choose("From column 1", "EntityId");
        view.Choose("To column 1", "OrderId");
        view.Click("Another column");
        view.Choose("From column 2", "Id");
        view.Choose("To column 2", "LineNo");
        view.Choose("Condition column", "EntityType");
        view.Type("Condition value", "Line");
        view.Click("Add link");

        var link = Saved.Links[^1];
        Assert.Equal((DataMapLinkOrigin.Added, "main.ImportMessages (EntityId, Id) → main.OrderLines (OrderId, LineNo)"), (link.Origin, link.ToString()));
        Assert.Equal(new DataMapCondition("EntityType", "Line"), Assert.Single(link.Conditions));
        Assert.False(view.Model.IsError);
    }

    [AvaloniaFact]
    public async Task StartingPoints_ByKeyByColumnsAndByQuery()
    {
        _file.Change((await _w.Shop.CreateMapAsync(new Extensibility.Sql.Tests.SqliteDialect())).Write());
        var view = await Open();
        view.Tab("Starting points");
        view.Click("New starting point…");
        view.Choose("Root table", "main.Orders");
        view.Click("Orders by Number");
        view.Type("Name", "Order number");
        view.Type("Number: label", "Number, such as A-1042");

        view.Click("New starting point…");
        view.Choose("Root table", "main.Orders");
        view.Click("By other columns");
        view.Choose("New box for column", "Store");
        view.Choose("New box for column", "StatusId");
        view.Get<CheckBox>("StatusId: may be empty").IsChecked = true;
        view.Choose("StatusId: choices from", "main.Statuses");

        view.Click("New starting point…");
        view.Choose("Root table", "main.Orders");
        view.Click("By a query");
        view.Type("Query", "SELECT OrderId AS Id FROM OrderShipments WHERE ShipmentId = @shipment");
        view.Type("New box for parameter", "@shipment");
        view.Type("shipment: type", "int");

        var starts = Saved.Starts;
        Assert.Equal(3, starts.Count);
        Assert.Equal(("Order number", "Number", "Number, such as A-1042"), (starts[0].Name, starts[0].Boxes[0].Name, starts[0].Boxes[0].Label));
        Assert.Equal(["Store", "StatusId"], starts[1].Boxes.Select(b => b.Name));
        Assert.True(starts[1].Boxes[1].Optional);
        Assert.Equal(new DataMapChoices(Ref("Statuses"), "Id", "Name"), starts[1].Boxes[1].Choices);
        Assert.Equal(("shipment", "int"), (starts[2].Boxes[0].Name, starts[2].Boxes[0].Type));
        Assert.Contains("@shipment", starts[2].Sql);

        view.Click("Remove");
        Assert.Equal(2, Saved.Starts.Count);
    }

    [AvaloniaFact]
    public async Task Sections_AreRenamedAndMoved()
    {
        var map = await _w.Shop.CreateMapAsync(new Extensibility.Sql.Tests.SqliteDialect());
        string Link(string from, string to) => map.Links.First(l => l.From == Ref(from) && l.To == Ref(to)).Id;
        map = map with
        {
            Sections = [new("Lines", Ref("Orders")) { Path = [new(Link("OrderLines", "Orders"), true)] }, new("Other", Ref("Carriers")) { Path = [new(Link("Shipments", "Carriers"), true)] },
                new("Shipments", Ref("Orders")) { Path = [new(Link("OrderShipments", "Orders"), true), new(Link("OrderShipments", "Shipments"))] }],
        };
        _file.Change(map.Write());
        var view = await Open();
        view.Tab("Sections");
        view.Pick("Sections", "Orders: Shipments");
        Assert.Equal("Orders › OrderShipments › Shipments", view.Model.Describe(view.Model.Map!.Sections[2]));
        view.Type("Tab", "Transport");
        view.Click("Move up");
        view.Click("Move up"); // already the first of its table
        Assert.Equal(["Shipments", "Other", "Lines"], Saved.Sections.Select(s => s.Name));
        Assert.Equal("Transport", Saved.Sections[0].Tab);
    }

    [AvaloniaFact]
    public async Task WithoutAConnection_OrTrust_ItSaysSo_AndAsksNothing()
    {
        var view = await Open(read: false);
        Assert.Contains("Press Read tables", view.Model.Status);
        view.Click("Add tables…");
        _w.Trusted = false;
        view.Click("Read tables");
        await Drive.Until(() => view.Model.IsError);
        Assert.Contains("isn't trusted", view.Model.Status);

        using var alone = new DataMapEditorModel(new FakeFile(null, new DataMap().Write()));
        Assert.Contains("no SQL connection", alone.Status);
        await alone.ReadTablesAsync();
        Assert.Null(alone.Schema);
    }

    [AvaloniaFact]
    public async Task AFileThatIsNoMap_IsNeverChanged_AndOutsideChangesAreFollowed()
    {
        _file.Change("{ \"format\": \"other\" }"u8.ToArray());
        var view = await Open(read: false);
        Assert.Contains("isn't an ObjectWorld data map", view.Model.Problem);
        Assert.False(view.Model.Edit(m => m with { Dismissed = ["x"] }));
        Assert.Equal(0, _file.Saves);

        _file.Change(new DataMap { Tables = [new(Ref("Orders"))] }.Write());
        Assert.Single(view.Items("Tables"));
        view.Pick("Tables", "Orders");
        _file.Refuse = "The disk is full.";
        view.Type("Friendly name", "Order");
        Assert.Equal("The disk is full.", view.Model.Status);
        Assert.Null(view.Model.Map!.Tables[0].Title);
        _file.Refuse = null;
        _file.IsReadOnly = true;
        _file.Change(new DataMap().Write()); // undone, and marked read-only
        Assert.Empty(view.Items("Tables"));
        Assert.False(view.Get<Button>("Add tables…").IsEnabled);
    }

    [AvaloniaFact]
    public async Task FiveThousandTables_StayUsable()
    {
        var tables = Enumerable.Range(0, 5000).Select(i => new SqlTableInfo("s", $"Thing{i:0000}x", false, [new("Id", "int"), new("Name", "varchar"), new($"Thing{i + 1:0000}xId", "int")]) { PrimaryKey = new("pk", ["Id"], true) }).ToList();
        _file.Change(DataMapEditing.AddTables(new DataMap(), new Extensibility.Sql.Tests.SqliteDialect(), tables).Write());
        var view = await Open();
        var list = view.Get<ListBox>("Tables");
        Assert.Equal(5000, list.ItemCount);
        Assert.InRange(list.GetRealizedContainers().Count(), 1, 100); // only what can be seen is made
        view.Type("Search tables", "Thing4321");
        Assert.Single(view.Items("Tables"));
    }

    [Fact]
    public void TheFileType_IsRegistered_WithAnEmptyMapAsTemplate()
    {
        var type = _w.Catalog.FileTypes.Find(DataMap.TypeId)!;
        Assert.Empty(DataMap.Read(type.Template!(), out _)!.Tables);
    }
}
