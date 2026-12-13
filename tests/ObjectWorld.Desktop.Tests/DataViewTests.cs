using System.Globalization;
using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 2 data-bound controls (stat tile, list) driven by a fake data source.</summary>
public class DataViewTests
{
    public sealed class FakeTableRuntime(ObjectRuntimeContext context) : DataSourceRuntime(context)
    {
        public void PublishResult(DataResult result) => Publish(result);
    }

    private sealed class FakeSourceExtension : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) =>
            builder.AddType(new ObjectTypeDefinition("fake.table", "Fake table", isVisual: false, isUserCreatable: true, ContainmentKind.None, [])
                { Capabilities = [DataSources.Capability] })
                .WithRuntime(ctx => new FakeTableRuntime(ctx));
    }

    private sealed record Setup(ShellViewModel Shell, ScriptingViewModel Scripting, WorldViewHost Host, List<ObjectEvent> Events) : IDisposable
    {
        public void Dispose()
        {
            Host.Dispose();
            Shell.World.Close();
            Scripting.Dispose();
        }
    }

    private static Setup Create()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("fake", new FakeSourceExtension())]));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        var scripting = new ScriptingViewModel(shell, environment.CreateCompiler(), catalog: environment.Catalog);
        var events = new List<ObjectEvent>();
        shell.ObjectEventRaised += (_, e) => events.Add(e);
        return new Setup(shell, scripting, new WorldViewHost(shell, environment.CreateRenderers()), events);
    }

    private static DataResult Orders() => DataResult.FromRows(
        [
            Row(("status", WorldValue.Of("open")), ("total", WorldValue.Of(12_000.0)), ("items", WorldValue.Of(3L))),
            Row(("status", WorldValue.Of("closed")), ("total", WorldValue.Of(900.5)), ("items", WorldValue.Of(1L))),
            Row(("status", WorldValue.Of("open")), ("total", WorldValue.Null), ("items", WorldValue.Of(2L))),
        ], DateTimeOffset.UnixEpoch);

    private static IReadOnlyDictionary<string, WorldValue> Row(params (string Key, WorldValue Value)[] cells) =>
        cells.ToDictionary(c => c.Key, c => c.Value);

    private static void Publish(Setup s, ObjectHandle source, DataResult result)
    {
        var runtime = s.Shell.World.GetRuntime<FakeTableRuntime>(source.Id);
        Task.Run(() => runtime.PublishResult(result)).Wait();
        s.Shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Bindings_ReadDataSourceColumnsAndTotals()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.table", "Orders");
        var dropdown = world.Create<DropdownObject>("Status");
        var total = world.Create<LabelObject>("Total");
        dropdown.Bind("items", "{Orders.status}");
        total.Bind("text", "{Orders.rowCount} orders, {Orders.sum(\"total\")} in all");
        s.Shell.PumpUntil(() => !s.Scripting.Session.Bindings.Busy);
        // Nothing has run yet: no error, and the values stay.
        Assert.Equal("Label", total.Text);
        Assert.Null(s.Scripting.Session.Bindings.ErrorFor(total.Id, "text"));

        Publish(s, source, Orders());
        s.Shell.PumpUntil(() => total.Text != "Label");

        Assert.Equal("3 orders, 12900.5 in all", total.Text);
        Assert.Equal(["open", "closed", "open"], dropdown.Items);

        Publish(s, source, DataResult.FromRows([Row(("status", WorldValue.Of("new")), ("total", WorldValue.Of(1.0)))], DateTimeOffset.UnixEpoch));
        s.Shell.PumpUntil(() => total.Text == "1 orders, 1 in all");
        Assert.Equal(["new"], dropdown.Items);
    }

    [Fact]
    public void StatModel_Aggregates()
    {
        var result = Orders();
        WorldValue? Compute(string column, string aggregate) => StatTileModel.Compute(result, column, aggregate, out _);

        Assert.Equal(WorldValue.Of(12_900.5), Compute("", StatAggregates.Sum)); // first numeric column; nulls skipped
        Assert.Equal(WorldValue.Of(3.0), Compute("", StatAggregates.Count));
        Assert.Equal(WorldValue.Of("open"), Compute("", StatAggregates.First));
        Assert.Equal(WorldValue.Of(2.0), Compute("items", StatAggregates.Average));
        Assert.Equal(WorldValue.Of(900.5), Compute("total", StatAggregates.Min));
        Assert.Equal(WorldValue.Of(3.0), Compute("items", StatAggregates.Max));

        Assert.Null(StatTileModel.Compute(result, "nope", StatAggregates.Sum, out var problem));
        Assert.Equal("No column named 'nope'", problem);
        Assert.Null(StatTileModel.Compute(null, "", StatAggregates.Sum, out problem));
        Assert.Equal("No data yet", problem);
        Assert.Null(StatTileModel.Compute(result, "status", StatAggregates.Average, out problem));
        Assert.Equal("No numbers", problem);
    }

    [Fact]
    public void StatModel_FormatsCompactly()
    {
        var c = CultureInfo.InvariantCulture;
        Assert.Equal("12.9K", StatTileModel.Format(WorldValue.Of(12_900.5), NumberFormats.Number, 0, c));
        Assert.Equal("3M", StatTileModel.Format(WorldValue.Of(3_000_000.0), NumberFormats.Number, 2, c));
        Assert.Equal("9,999.50", StatTileModel.Format(WorldValue.Of(9_999.5), NumberFormats.Number, 2, c));
        Assert.Equal("¤1,234", StatTileModel.Format(WorldValue.Of(1234L), NumberFormats.Currency, 0, c));
        Assert.Equal("¤45.5K", StatTileModel.Format(WorldValue.Of(45_500.0), NumberFormats.Currency, 0, c));
        Assert.Equal("25.0 %", StatTileModel.Format(WorldValue.Of(0.25), NumberFormats.Percent, 1, c));
        Assert.Equal("open", StatTileModel.Format(WorldValue.Of("open"), NumberFormats.Number, 0, c));
        Assert.Equal("—", StatTileModel.Format(WorldValue.Null, NumberFormats.Number, 0, c));
    }

    [Fact]
    public void StatTileAndList_AreDataViews_WithASourceSlot()
    {
        var registry = BuiltInTypes.CreateRegistry();
        foreach (var key in new[] { TypeKeys.StatTile, TypeKeys.List })
        {
            var type = registry.Get(key);
            Assert.Equal(RibbonGroups.DataViews, RibbonGroups.For(type));
            Assert.Equal("source", Assert.Single(type.ReferenceSlots).Name);
            Assert.Equal(DataSources.Capability, type.ReferenceSlots[0].TargetCapability);
        }
        Assert.Equal([SlotNames.Click], registry.Get(TypeKeys.StatTile).BehaviorSlots);
        Assert.Equal([SlotNames.SelectionChanged], registry.Get(TypeKeys.List).BehaviorSlots);
    }

    [AvaloniaFact]
    public void StatTile_ShowsItsValueWithoutASource_AndTheSummaryWithOne()
    {
        using var s = Create();
        var world = s.Shell.World;
        var tile = world.Create<StatTileObject>("Revenue");
        var view = Assert.IsType<StatTileView>(s.Host.Views[tile.Id]);
        Assert.Equal("Total", view.DisplayedLabel);
        Assert.Equal(0.0.ToString("N0", CultureInfo.CurrentCulture), view.DisplayedValue);

        tile.Value = 42; // a script sets it when there's no source
        Assert.Equal(42.0.ToString("N0", CultureInfo.CurrentCulture), view.DisplayedValue);

        var source = world.Create("fake.table", "Orders");
        tile.SetReference("source", source);
        Assert.Equal("—", view.DisplayedValue);
        Assert.Equal("No data yet", view.MessageText);

        Publish(s, source, Orders());
        Assert.Equal(StatTileModel.Format(WorldValue.Of(12_900.5), NumberFormats.Number, 0, CultureInfo.CurrentCulture), view.DisplayedValue);
        Assert.Equal("", view.MessageText);

        tile.Aggregate = StatAggregates.Count;
        tile.Label = "Orders";
        Assert.Equal(3.0.ToString("N0", CultureInfo.CurrentCulture), view.DisplayedValue);
        Assert.Equal("Orders", view.DisplayedLabel);

        view.Click();
        Assert.Empty(s.Events);
        s.Shell.Mode = CanvasMode.Interact;
        view.Click();
        Assert.Equal([new ObjectEvent(tile.Id, SlotNames.Click)], s.Events);
    }

    [AvaloniaFact]
    public void List_ShowsAColumn_AndRaisesSelectionChangedWithTheRow()
    {
        using var s = Create();
        var world = s.Shell.World;
        var list = world.Create<ListObject>("Statuses");
        var view = Assert.IsType<DataListView>(s.Host.Views[list.Id]);
        Assert.Contains("Pick a source", view.MessageText);

        var source = world.Create("fake.table", "Orders");
        list.SetReference("source", source);
        Publish(s, source, Orders());
        Assert.Equal(["open", "closed", "open"], view.Items); // first column by default
        list.Column = "items";
        Assert.Equal(["3", "1", "2"], view.Items);

        list.Selected = "1"; // a script: shown, no event
        Assert.Equal(1, view.SelectedIndex);
        Assert.Empty(s.Events);

        view.Select(2); // design mode: ignored
        Assert.Equal(1, view.SelectedIndex);
        Assert.Equal("1", list.Selected);

        s.Shell.Mode = CanvasMode.Interact;
        view.Select(0);
        Assert.Equal("3", list.Selected);
        var evt = Assert.Single(s.Events);
        Assert.Equal(SlotNames.SelectionChanged, evt.Slot);
        var row = Assert.IsType<MapValue>(evt.Data);
        Assert.Equal(WorldValue.Of("open"), row.Entries["status"]);
        Assert.Equal(WorldValue.Of(12_000.0), row.Entries["total"]);

        list.Column = "nope";
        Assert.Empty(view.Items);
        Assert.Equal("No column named 'nope'", view.MessageText);
    }
}
