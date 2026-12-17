using System.Text;
using System.Text.Json.Nodes;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using static ObjectWorld.Persistence.Tests.TestSupport;

namespace ObjectWorld.Persistence.Tests;

public class SerializerTests
{
    private static WorldRuntime CounterWorld()
    {
        var world = NewWorld();
        var count = world.Create<CounterObject>("Count");
        count.Value = 7;
        var panel = world.Create<PanelObject>("Tools");
        var label = world.Create<LabelObject>("CountLabel");
        label.Text = "7 \"quoted\" ✓\nline two";
        world.ExecuteOrThrow(new ReparentCommand(label.Id, panel.Id));
        var button = world.Create<ButtonObject>("Increment");
        button.X = 12.5;
        button.SetReference("counter", count);
        button.SetReference("label", label);
        button.SetBehavior(SlotNames.Click, "var c = World.Get<CounterObject>(Self.GetReference(\"counter\"));\nc.Value++;");
        world.Create<NoteObject>(); // unnamed
        world.Create<ClockObject>("Clock").Running = false;
        return world;
    }

    [Fact]
    public void Documents_RoundTrip_WithTheirContentExactly() // Spec 34 §6
    {
        var world = NewWorld();
        var text = world.Create<DocumentObject>("Notes");
        text.Kind = "markdown";
        text.Content = "# Title\r\nsecond line\nunicode: ÅÄÖ ✓ \"quoted\"\n" + new string('z', 300_000);
        var table = world.Create<DocumentObject>("Orders");
        table.Kind = "table";
        table.Columns = "name:text\nqty:number\nsize:choice:S|M";
        table.Content = "\"a, b\",2.5,M\n\"two\nlines\",,S\n";
        table.ReadOnly = true;

        var loaded = RoundTrip(world.CaptureSnapshot()).Snapshot;

        AssertGraphEqual(world.CaptureSnapshot(), loaded);
        var back = loaded.Objects.Values.Single(o => o.Name == "Orders");
        Assert.Equal("table", back.GetProperty("kind").AsString());
        Assert.Equal("\"a, b\",2.5,M\n\"two\nlines\",,S\n", back.GetProperty("content").AsString());
        Assert.True(back.GetProperty("readOnly").AsBool());
        Assert.Equal(text.Content, loaded.Objects.Values.Single(o => o.Name == "Notes").GetProperty("content").AsString());
    }

    [Fact]
    public void RoundTrip_PreservesTheWholeGraph() // A08
    {
        var snapshot = CounterWorld().CaptureSnapshot();
        var loaded = RoundTrip(snapshot, new WorldMetadata("Print(1);"));

        AssertGraphEqual(snapshot, loaded.Snapshot);
        Assert.Equal("Print(1);", loaded.Metadata.WorkspaceText);
        Assert.Equal(1, loaded.BehaviorCount);
        Assert.Empty(loaded.Warnings);
    }

    [Fact]
    public void RoundTrip_RestoredRuntimeBehavesLikeTheOriginal()
    {
        var snapshot = CounterWorld().CaptureSnapshot();
        var loaded = RoundTrip(snapshot);

        var restored = WorldRuntime.Restore(loaded.Snapshot, new InlineDispatcher(), loaded.Registry);
        var count = restored.Find<CounterObject>("Count");
        count.Value++;

        Assert.Equal(8, count.Value);
        Assert.Equal(snapshot.Revision + 1, restored.Revision);
        Assert.Equal(restored.Find("Increment").GetReference("counter"), count.Id);
    }

    [Fact]
    public void CyclicReferences_RoundTrip() // A09
    {
        var world = NewWorld();
        var a = world.Create<CounterObject>("A");
        var b = world.Create<CounterObject>("B");
        a.SetReference("other", b);
        b.SetReference("other", a);
        a.SetReference("self", a);

        var loaded = RoundTrip(world.CaptureSnapshot()).Snapshot;

        Assert.Equal(b.Id, loaded.Objects[a.Id].References["other"]);
        Assert.Equal(a.Id, loaded.Objects[b.Id].References["other"]);
        Assert.Equal(a.Id, loaded.Objects[a.Id].References["self"]);
    }

    [Fact]
    public void EveryBuiltInType_RoundTrips_WithChangedValues() // Spec 2 §5 persistence
    {
        var world = NewWorld();
        foreach (var type in BuiltInTypes.Definitions().Where(t => t.IsUserCreatable))
            world.Create(type.Key, type.DisplayName.Replace(" ", ""));
        var box = world.Find<CheckBoxObject>("Checkbox");
        box.Checked = true;
        box.Style = CheckBoxStyles.Switch;
        var dropdown = world.Find<DropdownObject>("Dropdown");
        dropdown.Items = ["open", "closed ✓"];
        dropdown.Selected = "closed ✓";
        world.Find<RadioGroupObject>("Radiogroup").Orientation = Orientations.Horizontal;
        var number = world.Find<NumberBoxObject>("Numberbox");
        number.Decimals = 2;
        number.Value = 3.25;
        world.Find<SliderObject>("Slider").SetRange(-10, 10);
        var bar = world.Find<ProgressBarObject>("Progressbar");
        bar.Value = 70;
        bar.State = ProgressStates.Error;
        var date = world.Find<DatePickerObject>("Datepicker");
        date.IncludeTime = true;
        date.Value = new DateTimeOffset(2026, 12, 4, 17, 5, 30, TimeSpan.Zero);
        var tile = world.Find<StatTileObject>("Stattile");
        tile.Aggregate = StatAggregates.Average;
        tile.Format = NumberFormats.Currency;
        tile.Value = 12.5;
        tile.SetReference("source", world.Find("Counter"));
        world.Find<ListObject>("List").Selected = "b";
        world.Find<ImageObject>("Image").Path = @"pictures\logo.png";
        world.Find<HyperlinkObject>("Hyperlink").Url = "https://example.com/?q=1&r=2";
        var snapshot = world.CaptureSnapshot();

        var loaded = RoundTrip(snapshot);

        AssertGraphEqual(snapshot, loaded.Snapshot);
        Assert.Empty(loaded.Warnings);
    }

    [Fact]
    public void EveryValueKind_RoundTrips()
    {
        var world = NewWorld();
        var counter = world.Create<CounterObject>();
        var value = WorldValue.FromObject(new Dictionary<string, object?>
        {
            ["null"] = null,
            ["bool"] = true,
            ["int"] = long.MaxValue,
            ["double"] = 0.1 + 0.2,
            ["whole"] = 40.0,
            ["string"] = "tab\t\"q\" \u0001",
            ["time"] = new DateTimeOffset(2026, 12, 3, 9, 30, 15, 123, TimeSpan.FromHours(-5)),
            ["ref"] = counter.Id,
            ["list"] = new object?[] { 1, "two", new[] { 3.5 } },
        });
        // Use a placeholder-free route: stash the value in a known Double-free slot via a raw snapshot.
        var snapshot = world.CaptureSnapshot();
        var obj = snapshot.Objects[counter.Id];
        snapshot = snapshot with { Objects = snapshot.Objects.SetItem(counter.Id, obj with { Properties = obj.Properties.SetItem("extra", value) }) };

        var loaded = RoundTrip(snapshot);

        Assert.Equal(value, loaded.Snapshot.Objects[counter.Id].Properties["extra"]);
        Assert.Contains(loaded.Warnings, w => w.Contains("extra"));
    }

    [Fact]
    public void Output_IsPlatformIndependent()
    {
        var bytes = WorldDocumentSerializer.Serialize(CounterWorld().CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch);
        Assert.DoesNotContain((byte)'\r', bytes);
    }

    [Fact]
    public void Format_UsesTaggedValuesAndStableTypeKeys()
    {
        var world = NewWorld();
        world.Create<ButtonObject>("Increment").Text = "Click me";
        var json = JsonNode.Parse(WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch))!;

        Assert.Equal(WorldFormat.CurrentVersion, json["formatVersion"]!.GetValue<int>());
        var button = json["objects"]!.AsArray().Single(o => o!["type"]!.GetValue<string>() == "button")!;
        Assert.Equal("string", button["properties"]!["text"]!["kind"]!.GetValue<string>());
        Assert.Equal("Click me", button["properties"]!["text"]!["value"]!.GetValue<string>());
        Assert.DoesNotContain("ObjectWorld.Core", json.ToJsonString());
    }

    // ---- Malformed and unsupported input (A13) ----

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2,3]")]
    [InlineData("{}")]
    [InlineData("""{"format":"something-else","formatVersion":1}""")]
    [InlineData("""{"formatVersion":"one"}""")]
    public void MalformedDocuments_AreRejected(string text) =>
        Assert.Throws<WorldLoadException>(() => WorldDocumentSerializer.Deserialize(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void FutureFormatVersion_IsRejectedWithClearMessage()
    {
        var json = Mutate(CounterWorld(), doc => doc["formatVersion"] = 99);
        var ex = Assert.Throws<WorldLoadException>(() => WorldDocumentSerializer.Deserialize(json));
        Assert.Contains("newer version", ex.Message);
    }

    [Theory]
    [InlineData("dangling reference")]
    [InlineData("child cycle")]
    [InlineData("duplicate id")]
    [InlineData("wrong value kind")]
    [InlineData("invalid property value")]
    [InlineData("missing desktop")]
    [InlineData("bad guid")]
    [InlineData("unknown value kind")]
    [InlineData("non-finite double")]
    [InlineData("undeclared slot")]
    [InlineData("counter under desktop")]
    public void InconsistentDocuments_AreRejected(string corruption)
    {
        var json = Mutate(CounterWorld(), doc =>
        {
            var objects = doc["objects"]!.AsArray();
            JsonObject Find(string type) => objects.Single(o => o!["type"]!.GetValue<string>() == type)!.AsObject();
            switch (corruption)
            {
                case "dangling reference":
                    Find("button")["references"]!["counter"] = Guid.NewGuid().ToString();
                    break;
                case "child cycle":
                    var panel = Find("panel");
                    var label = Find("label");
                    panel["parentId"] = label["id"]!.GetValue<string>();
                    label["children"]!.AsArray().Add(panel["id"]!.GetValue<string>());
                    break;
                case "duplicate id":
                    objects.Add(Find("note").DeepClone());
                    break;
                case "wrong value kind":
                    Find("label")["properties"]!["text"] = JsonNode.Parse("""{"kind":"int","value":5}""");
                    break;
                case "invalid property value":
                    Find("label")["properties"]!["width"] = JsonNode.Parse("""{"kind":"double","value":-10}""");
                    break;
                case "missing desktop":
                    objects.Remove(Find("desktop"));
                    break;
                case "bad guid":
                    Find("note")["id"] = "not-a-guid";
                    break;
                case "unknown value kind":
                    Find("label")["properties"]!["text"] = JsonNode.Parse("""{"kind":"blob","value":"x"}""");
                    break;
                case "non-finite double":
                    Find("label")["properties"]!["x"] = JsonNode.Parse("""{"kind":"double","value":"NaN"}""");
                    break;
                case "undeclared slot":
                    Find("label")["behaviors"] = JsonNode.Parse("""{"Click":{"source":"x","enabled":true}}""");
                    break;
                case "counter under desktop":
                    var counter = Find("counter");
                    var world = Find("world");
                    var desktop = Find("desktop");
                    var id = counter["id"]!.GetValue<string>();
                    world["children"]!.AsArray().Remove(world["children"]!.AsArray().Single(c => c!.GetValue<string>() == id));
                    desktop["children"]!.AsArray().Add(id);
                    counter["parentId"] = desktop["id"]!.GetValue<string>();
                    break;
            }
        });

        Assert.Throws<WorldLoadException>(() => WorldDocumentSerializer.Deserialize(json));
    }

    [Fact]
    public void ExcessiveNesting_IsRejected()
    {
        var deep = string.Concat(Enumerable.Repeat("[", 500)) + string.Concat(Enumerable.Repeat("]", 500));
        Assert.Throws<WorldLoadException>(() => WorldDocumentSerializer.Deserialize(Encoding.UTF8.GetBytes(deep)));
    }

    // ---- Forward compatibility: never silently drop data ----

    [Fact]
    public void UnknownTypes_ArePreservedAsInertPlaceholders_AndRoundTrip()
    {
        var json = Mutate(CounterWorld(), doc =>
        {
            var objects = doc["objects"]!.AsArray();
            var desktop = objects.Single(o => o!["type"]!.GetValue<string>() == "desktop")!;
            var id = Guid.NewGuid().ToString();
            desktop["children"]!.AsArray().Add(id);
            var slider = JsonNode.Parse("""
                {"type":"future.gauge","name":"Future","children":[],"revision":3,
                 "properties":{"x":{"kind":"double","value":5},"min":{"kind":"int","value":0}},
                 "references":{},"behaviors":{"Moved":{"source":"Print(1);","enabled":true}}}
                """)!;
            slider["id"] = id;
            slider["parentId"] = desktop["id"]!.GetValue<string>();
            objects.Add(slider);
        });

        var loaded = WorldDocumentSerializer.Deserialize(json);
        var slider = loaded.Snapshot.Objects.Values.Single(o => o.TypeKey == "future.gauge");
        Assert.True(loaded.Registry.Get("future.gauge").IsPlaceholder);
        Assert.True(loaded.Registry.Get("future.gauge").IsVisual);
        Assert.Contains(loaded.Warnings, w => w.Contains("future.gauge"));

        // Inert: edits and behavior binding are rejected; data survives a save.
        var world = WorldRuntime.Restore(loaded.Snapshot, new InlineDispatcher(), loaded.Registry);
        Assert.False(world.Execute(new SetPropertyCommand(slider.Id, "min", WorldValue.Of(1L))).Succeeded);
        Assert.False(world.Execute(new ReparentCommand(slider.Id, world.Find("Tools").Id)).Succeeded);
        var again = RoundTrip(world.CaptureSnapshot());
        AssertObjectEqual(slider, again.Snapshot.Objects[slider.Id]);
    }

    [Fact]
    public void MissingBuiltInProperties_GetDefaults()
    {
        var json = Mutate(CounterWorld(), doc =>
        {
            var label = doc["objects"]!.AsArray().Single(o => o!["type"]!.GetValue<string>() == "label")!;
            label["properties"]!.AsObject().Remove("fontSize");
        });

        var loaded = WorldDocumentSerializer.Deserialize(json);
        var label = loaded.Snapshot.Objects.Values.Single(o => o.TypeKey == TypeKeys.Label);
        Assert.Equal(14.0, label.GetProperty(PropertyKeys.FontSize).AsDouble());
    }

    [Fact]
    public void Windows_KeepTheirStateAndIconPlace() // Spec 10 §4
    {
        var world = NewWorld();
        var window = world.Create<WindowObject>("Orders");
        window.Maximize();
        window.Minimize();
        window.SetProperty(PropertyKeys.IconX, 200.0);
        window.SetProperty(PropertyKeys.IconY, 120.0);
        var loaded = RoundTrip(world.CaptureSnapshot()).Snapshot.Objects[window.Id];
        Assert.Equal(WindowStates.Minimized, loaded.GetProperty(PropertyKeys.WindowState).AsString());
        Assert.Equal(WindowStates.Maximized, loaded.GetProperty(PropertyKeys.RestoreState).AsString());
        Assert.Equal((200.0, 120.0), (loaded.GetProperty(PropertyKeys.IconX).AsDouble(), loaded.GetProperty(PropertyKeys.IconY).AsDouble()));
    }

    [Fact]
    public void AnOldWorldFile_LoadsWithAFixedDesktop() // Spec 8 §3
    {
        var json = Mutate(CounterWorld(), doc =>
        {
            foreach (var o in doc["objects"]!.AsArray())
            {
                var properties = o!["properties"]!.AsObject();
                properties.Remove("desktopSize");
                properties.Remove("minWidth");
                properties.Remove("minHeight");
            }
        });

        var loaded = WorldDocumentSerializer.Deserialize(json).Snapshot;
        Assert.Equal(DesktopSizes.Fixed, loaded.Objects[loaded.RootId].GetProperty(PropertyKeys.DesktopSize).AsString());
        Assert.Equal(800.0, loaded.Objects[loaded.DesktopId].GetProperty(PropertyKeys.MinWidth).AsDouble());
        Assert.Equal(600.0, loaded.Objects[loaded.DesktopId].GetProperty(PropertyKeys.MinHeight).AsDouble());
    }

    private static byte[] Mutate(WorldRuntime world, Action<JsonObject> change)
    {
        var doc = JsonNode.Parse(WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch))!.AsObject();
        change(doc);
        return Encoding.UTF8.GetBytes(doc.ToJsonString());
    }
}
