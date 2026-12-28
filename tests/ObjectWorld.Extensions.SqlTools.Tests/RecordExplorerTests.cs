using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Extensibility.Sql;
using ObjectWorld.Extensibility.Sql.Tests;
using static ObjectWorld.Extensibility.Sql.Tests.ShopDatabase;

namespace ObjectWorld.Extensions.SqlTools.Tests;

public sealed class FakeRenderContext(WorldRuntime world) : IRenderContext
{
    public WorldRuntime World => world;
    public CanvasMode Mode => CanvasMode.Interact;
    public ObjectId? SelectedId { get; set; }
    public List<string> Infos { get; } = [];
    public CommandResult Run(WorldCommand command)
    {
        var result = world.Execute(command);
        if (!result.Succeeded)
            Infos.Add(result.Error!);
        return result;
    }
    public void ReportError(string message, ObjectId? objectId = null) => Infos.Add(message);
    public void ShowInfo(string message) => Infos.Add(message);
    public void RaiseObjectEvent(ObjectId target, string slot, WorldValue? data = null) { }
    public IDataSource? GetDataSource(ObjectId id) => null;
    public event EventHandler<HostObjectEvent>? HostEventRaised { add { } remove { } }
    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
}

/// <summary>Spec 44.7 to 44.11 in the control, with the made-up shop.</summary>
public sealed class RecordExplorerTests : IDisposable
{
    private readonly ShopWorld _w = new();
    private readonly List<IDisposable> _open = [];
    private FileId _map;
    private ObjectId _id;
    private RecordExplorerView _view = null!;
    private FakeRenderContext _context = null!;

    public void Dispose()
    {
        foreach (var item in _open) item.Dispose();
        _w.Dispose();
    }

    private RecordExplorerRuntime Runtime => _w.World.GetRuntime<RecordExplorerRuntime>(_id);

    private async Task OpenAsync(Func<DataMap, DataMap>? change = null, bool prepare = true, params (string Key, WorldValue Value)[] properties)
    {
        var map = (await _w.Shop.CreateMapAsync(new SqliteDialect())) with
        {
            Starts = [new("Order number", Ref("Orders"), [new("Number")]), new("Store and year", Ref("Orders"), [new("Store"), new("Year") { Optional = true }, new("StatusId") { Label = "Status", Optional = true, Choices = new(Ref("Statuses"), "Id", "Name") }]),
                new("By shipment", Ref("Orders"), [new("shipment") { Type = "int" }]) { Sql = "SELECT OrderId AS Id FROM OrderShipments WHERE ShipmentId = @shipment" }],
        };
        map = change?.Invoke(map) ?? map;
        _map = _w.World.Execute(new CreateFileCommand(null, "Shop.owdatamap", _w.World.Contents.Add(map.Write()), DataMap.TypeId, DateTimeOffset.UnixEpoch)).FileId!.Value;
        _id = _w.World.Execute(new CreateObjectCommand(RecordExplorerObject.Type, Name: "Explorer",
            InitialProperties: new Dictionary<string, WorldValue>(properties.Select(p => KeyValuePair.Create(p.Key, p.Value))) { ["map"] = WorldValue.Of(new FileReference(_map).ToString()) })).ObjectId!.Value;
        _w.World.Execute(new SetReferenceCommand(_id, "connection", _w.Connection));
        _context = new FakeRenderContext(_w.World);
        _view = new RecordExplorerView(_context, _id);
        _w.World.Changed += OnChanged;
        _open.Add(_view);
        _view.Apply(_w.World.GetSnapshot(_id));
        Drive.Show(_view);
        if (prepare)
        {
            _view.Click("Read the map");
            await Idle();
        }
    }

    private void OnChanged(object? sender, WorldChange change)
    {
        if (change.ObjectId == _id && _w.World.TryGetSnapshot(_id) is { } snapshot)
            _view.Apply(snapshot);
    }

    /// <summary>Waits until nothing is running: neither the explorer nor any of its sections.</summary>
    private async Task Idle()
    {
        await Drive.Until(() =>
        {
            _w.Dispatcher.RunPending();
            return !Runtime.IsBusy && !Runtime.IsFinding && (Runtime.Record?.Sections ?? []).Concat(Runtime.Beside?.Sections ?? []).All(s => s.State != SectionState.Loading);
        });
        _w.Dispatcher.RunPending();
        Drive.Pump();
        Drive.Pump();
    }

    private async Task LookUp(string number)
    {
        _view.Get<TextBox>("Number").Text = number;
        _view.Click("Look up");
        await Idle();
    }

    private async Task Click(string name)
    {
        _view.Click(name);
        await Idle();
    }

    private async Task Expand(string section)
    {
        _view.Get<Expander>(section).IsExpanded = true;
        await Idle();
    }

    private string[] Texts() => [.. _view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")];

    private WorldValue Property(string name) => _w.World.GetSnapshot(_id).GetProperty(name);

    [AvaloniaFact]
    public async Task AnInvestigation_FromAnId_ToItsCarrier_AndBack()
    {
        await OpenAsync();
        await LookUp("A-1042");

        Assert.Equal("Orders A-1042", _view.Get<TextBlock>("Record").Text);
        Assert.Contains("(Failed)", Texts());
        Assert.Contains("(Example Ltd)", Texts());
        Assert.Equal(("main.Orders", "1042"), (Property("table").AsString(), Property("key").AsString()));
        Assert.Equal(WorldValue.Of(42L), ((MapValue)Property("row")).Entries["CustomerId"]);
        Assert.Contains(_w.Raised, r => r.Source == _id && r.Slot == "RecordOpened");
        Assert.All(Runtime.Record!.Sections, s => Assert.Equal(SectionState.NotLoaded, s.State)); // only when opened

        await Expand("Shipments");
        Assert.Equal("2", Runtime.Record.Sections.Single(s => s.Definition.Name == "Shipments").Count);
        await Click("Open 77");
        Assert.Equal("Shipments 77", _view.Get<TextBlock>("Record").Text);
        await Click("Follow CarrierId");
        Assert.Equal("Carriers Quick Parcels", _view.Get<TextBlock>("Record").Text);
        Assert.Equal(["Orders A-1042", "Shipments 77", "Carriers Quick Parcels"], Runtime.Trail.Select(t => t.Title));

        await Click("Back");
        Assert.Equal("77", Property("key").AsString());
        await Click("Go to Orders A-1042");
        Assert.Equal("1042", Property("key").AsString());
        Assert.Equal(SectionState.Loaded, Runtime.Record!.Sections.Single(s => s.Definition.Name == "Shipments").State); // still open
        await Click("Forward");
        await Click("Forward");
        Assert.Equal("5", Property("key").AsString());
        Assert.False(Runtime.CanGoForward);
    }

    [AvaloniaFact]
    public async Task SeveralNoneAndWrong_AreEachSaid()
    {
        await OpenAsync();
        await LookUp("X-1");
        Assert.Equal("No Orders with Number 'X-1' in Shop.", Runtime.Status);
        Assert.Contains(_w.Raised, r => r.Slot == "NotFound" && !r.Data!.ToString()!.Contains("X-1"));

        await LookUp("B-2\nA-1042\nX-1");
        Assert.Equal("2 rows; not found: X-1.", Runtime.Status);
        Assert.Equal(["B-2", "A-1042"], Runtime.Found!.Rows.Rows.Select(r => r.DisplayLabel));
        await Click("Open B-2");
        Assert.Contains("(not there)", Texts()); // its customer
        Assert.Equal("1045", Property("key").AsString());
        await Click("Open A-1042"); // the list stays, to step through
        Assert.Equal("1042", Property("key").AsString());

        _view.Choose("Starting point", "Store and year");
        await Drive.Until(() => _view.Get<ComboBox>("Status").ItemCount == 4);
        _view.Get<TextBox>("Store").Text = "South";
        _view.Get<TextBox>("Year").Text = "last";
        await Click("Look up");
        Assert.True(Runtime.IsError);
        Assert.Contains("not a value for Year", Runtime.Status);
        Assert.Contains(_w.Raised, r => r.Slot == "Failed" && !r.Data!.ToString()!.Contains("last"));
        _view.Get<TextBox>("Year").Text = "";
        _view.Choose("Status", "Sent (2)");
        await Click("Look up");
        Assert.Equal(2, Runtime.Found!.Rows.Rows.Count);

        _view.Choose("Starting point", "By shipment");
        _view.Get<TextBox>("shipment").Text = "77";
        await Click("Look up");
        Assert.Equal("1042", Property("key").AsString());
        Assert.Equal(["By shipment: 77", "Store and year: South, 2", "Store and year: South, last"], Runtime.Recent.Take(3).Select(r => r.ToString()));
    }

    [AvaloniaFact]
    public async Task ASectionThatFails_OrIsSlow_LeavesTheOthersAlone()
    {
        await OpenAsync(m => m with { Sections = [new("Own", Ref("Orders")) { Sql = "SELECT Number, 'x' AS Note FROM Orders WHERE CustomerId = 42 AND Id <> @Id" }, new("Broken", Ref("Orders")) { Sql = "SELECT * FROM not_there" }] });
        await LookUp("A-1042");
        await Expand("Broken");
        await Expand("Own");
        Assert.Contains("not_there", _view.Get<TextBlock>("Problem of Broken").Text);
        Assert.Equal(["A-1043"], Runtime.Record!.Sections[0].Rows!.Rows.Select(r => r.Cells[0].Text));
        Assert.Contains("-- @Id = 1042", Runtime.ScriptOf(Runtime.Record.Sections[0]));

        // One that hangs, until it is cancelled.
        var arrived = new TaskCompletionSource();
        var never = new TaskCompletionSource();
        _w.Lite.DuringSelect = () =>
        {
            arrived.TrySetResult();
            return never.Task;
        };
        var lines = Runtime.Record.Sections.Single(s => s.Definition.Name == "OrderLines");
        _view.Get<Expander>("OrderLines").IsExpanded = true;
        await arrived.Task;
        _w.Lite.DuringSelect = null;
        await Drive.Until(() => _view.TryGet<Button>("Cancel OrderLines") is not null);
        await Expand2("Shipments");
        Assert.Equal(SectionState.Loading, lines.State);
        _view.Click("Cancel OrderLines");
        never.SetResult();
        await Idle();
        Assert.Equal((SectionState.Failed, "Cancelled."), (lines.State, lines.Error));
        await Click("Refresh OrderLines");
        Assert.Equal((SectionState.Loaded, "2"), (lines.State, lines.Count));

        async Task Expand2(string name)
        {
            _view.Get<Expander>(name).IsExpanded = true;
            await Drive.Until(() => Runtime.Record!.Sections.Single(s => s.Definition.Name == name).State == SectionState.Loaded);
        }
    }

    [AvaloniaFact]
    public async Task Beside_SqlAndQueryObject()
    {
        await OpenAsync(properties: [("sections", WorldValue.Of("orders, Shipments")), ("loadAll", WorldValue.Of(true))]);
        await LookUp("A-1042");
        Assert.Equal(["Orders", "Shipments"], Runtime.Record!.Sections.Select(s => s.Definition.Name));
        Assert.All(Runtime.Record.Sections, s => Assert.Equal(SectionState.Loaded, s.State));
        await Click("Open A-1043 beside");
        Assert.Equal("Orders A-1043", _view.Get<TextBlock>("Record beside").Text);
        Assert.Equal("1042", Property("key").AsString());

        var script = Runtime.ScriptOf(Runtime.Record);
        Assert.Contains("\"Id\" = 1042", script);
        await Click("Close beside");
        _view.Click("Make a query object");
        Assert.StartsWith("Made", _context.Infos[^1]);
        var query = _w.World.CaptureSnapshot().Objects.Values.Single(o => o.TypeKey == "lite.query");
        Assert.Contains("= @Id", query.GetProperty("sql").AsString());
        Assert.Equal(WorldValue.Null, ((MapValue)query.GetProperty("parameters")).Entries["Id"]);
        Assert.Contains("Give its parameters a value: Id", _context.Infos[^1]);
        await _w.World.GetRuntime<SqlConnectionRuntime>(_w.Connection).QueryAsync(query.GetProperty("sql").AsString(), new Dictionary<string, WorldValue> { ["Id"] = WorldValue.Of(1042L) }, CancellationToken.None);
    }

    [AvaloniaFact]
    public async Task ASectionThroughSeveralTables_IsAddedToTheMap()
    {
        await OpenAsync();
        await LookUp("A-1042");
        _view.Click("Add section…");
        _view.Get<TextBox>("Search reachable tables").Text = "events";
        _view.Pick("Reachable tables", "ShipmentEvents");
        Assert.Equal("Orders › OrderShipments › Shipments › ShipmentEvents", _view.Items("Ways")[0]);
        _view.Get<CheckBox>("Also show Shipments.Weight").IsChecked = true;
        _view.Get<TextBox>("Section name").Text = "Events";
        await Click("Add section");
        await Idle();

        using var stream = _w.World.Contents.Open(_w.World.Files.Find(_map)!.Content!.Value);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var section = Assert.Single(DataMap.Read(copy.ToArray(), out _)!.Sections);
        Assert.Equal(("Events", 3, new DataMapSectionColumn(2, "Weight")), (section.Name, section.Path.Count, section.Columns[0]));
        var shown = Runtime.Record!.Sections[0];
        Assert.Equal(("Events", "3"), (shown.Definition.Name, shown.Count));
        Assert.Contains("Shipments.Weight", Texts());
    }

    [AvaloniaFact]
    public async Task FindingAValue_AndComparing()
    {
        await OpenAsync();
        await LookUp("A-1042");
        _view.Click("Find a value…");
        _view.Get<TextBox>("Value to find").Text = "1042";
        await Click("Find");
        Assert.Contains(Runtime.Places!, p => p.Place.ToString() == "ImportMessages.EntityId" && p.Count is null && p.Problem!.Contains("no index"));
        Assert.Contains(Runtime.Places!, p => p.Place.ToString() == "OrderLines.OrderId" && p.Count == 2);
        _view.Get<CheckBox>("Also columns without an index").IsChecked = true;
        await Click("Find");
        Assert.Contains(Runtime.Places!, p => p.Place.ToString() == "ImportMessages.EntityId" && p.Count == 3);
        await Click("Open rows of OrderLines.OrderId");
        Assert.Equal(2, Runtime.Found!.Rows.Rows.Count);
        _view.Click("Find a value…");

        await Click("Remember this");
        _w.Shop.Execute("UPDATE Orders SET StatusId = 2, Note = 'changed' WHERE Id = 1042; INSERT INTO OrderLines VALUES (1042, 3, 1, 1);");
        _view.Click("Compare…");
        _view.Get<TextBox>("Leave out columns").Text = "note";
        await Click("Compare with now");
        Assert.Equal(["StatusId", null], Runtime.Comparison!.Differences.Select(d => d.Column).OrderByDescending(c => c));
        Assert.Equal("2 differences", _view.Get<TextBlock>("Differences").Text);

        using var other = new ShopDatabase(foreignKeys: false);
        _w.Secrets.Set("other", other.ConnectionString);
        _w.AddConnection("Test shop", "other");
        _view.Click("Compare…");
        _view.Click("Compare…");
        _view.Choose("Other connection", "Test shop");
        await Click("Compare databases");
        Assert.Equal("Test shop", Runtime.Beside!.Connection);
        Assert.Contains(Runtime.Comparison!.Differences, d => d is { Column: "StatusId", Before: "2", After: "3" });
        Assert.Contains(Runtime.Comparison.Differences, d => d is { Section: "OrderLines", Change: RowChange.Removed, Row: "1042, 3" });
    }

    [AvaloniaFact]
    public async Task WhatIsMissing_IsSaid_AndNothingIsAskedWithoutTrust()
    {
        await OpenAsync(prepare: false);
        Assert.Contains("press Read the map", _view.Get<TextBlock>("Status").Text);
        _w.Trusted = false;
        await Click("Read the map");
        Assert.Contains("isn't trusted", Runtime.Status);
        _w.Trusted = true;
        _w.World.Execute(new SetReferenceCommand(_id, "connection", null));
        await Click("Read the map");
        Assert.Contains("Choose a connection", Runtime.Status);
        _w.World.Execute(new SetReferenceCommand(_id, "connection", _w.Connection));
        _w.World.Execute(new WriteFileCommand(_map, _w.World.Contents.Add("no map"u8.ToArray()), DateTimeOffset.UnixEpoch));
        await Click("Read the map");
        Assert.Contains("The data map can't be read", Runtime.Status);
    }

    [AvaloniaFact]
    public async Task Scripts_OpenRecords_WithTheirHandle()
    {
        await OpenAsync(prepare: false);
        var handle = (RecordExplorerObject)_w.World.Get(_id);
        async Task<bool> Run(Task<bool> work)
        {
            await Drive.Until(() =>
            {
                _w.Dispatcher.RunPending();
                return work.IsCompleted;
            });
            return await work;
        }
        Assert.True(await Run(handle.Open("order number", "A-1042")));
        Assert.Equal("1042", handle.Key);
        Assert.True(await Run(handle.OpenRecord("OrderLines", 1042, 2)));
        Assert.Equal(("main.OrderLines", "1042, 2"), (handle.Table, handle.Key));
        Assert.True(await Run(handle.Back()));
        Assert.False(await Run(handle.Back()));
        Assert.False(await Run(handle.Open("Store and year", new Dictionary<string, object?> { ["Store"] = "West", ["Year"] = 2026 })));
        Assert.False(await Run(handle.OpenRecord("nowhere", 1)));
        Assert.True(await Run(handle.Refresh()));
        Assert.Equal("1042", handle.Key);
    }

    [Theory]
    [InlineData("Conversion failed for 'A-1042' to int.", "Conversion failed for '…' to int.")]
    [InlineData("invalid input syntax for type integer: \"A-1042\"", "invalid input syntax for type integer: \"…\"")]
    [InlineData("Key (id)=(1042) exists", "Key (id)=(…) exists")]
    public void DatabaseMessages_GoOutWithoutValues(string message, string expected) => Assert.Equal(expected, RecordExplorerRuntime.WithoutValues(message));

    [Theory]
    [InlineData("{\"a\":[1,2]}", true)]
    [InlineData("<a><b/></a>", true)]
    [InlineData("<!DOCTYPE a [<!ENTITY x SYSTEM 'file:///c:/x'>]><a>&x;</a>", false)]
    [InlineData("{not json}", false)]
    [InlineData("plain", false)]
    public void JsonAndXml_AreFormatted(string text, bool changes) => Assert.Equal(changes, RecordExplorerView.Formatted(text) != text);
}
