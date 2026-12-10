using System.Text;
using System.Text.Json.Nodes;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using static ObjectWorld.Persistence.Tests.TestSupport;

namespace ObjectWorld.Persistence.Tests;

/// <summary>Format version 2: typeVersion, schema migration, requires, runtime-only properties.</summary>
public class FormatV2Tests
{
    private static ObjectTypeDefinition Widget(int schemaVersion, Action<int, IDictionary<string, WorldValue>>? migrate = null) =>
        new("acme.widget", "Widget", isVisual: false, isUserCreatable: true, ContainmentKind.None,
            schemaVersion == 1
                ? [new PropertyDefinition("label", ValueKind.String, WorldValue.Of(""))]
                : [new PropertyDefinition("caption", ValueKind.String, WorldValue.Of("")), new PropertyDefinition("status", ValueKind.String, WorldValue.Of("idle"), persisted: false)])
        {
            SchemaVersion = schemaVersion,
            MigrateProperties = migrate,
        };

    private static Func<TypeRegistry> RegistryWith(ObjectTypeDefinition type) => () =>
    {
        var registry = BuiltInTypes.CreateRegistry();
        registry.Register(type, new TypeOwner("acme.tools", "2.0.0"));
        return registry;
    };

    private static byte[] SaveWidget(ObjectTypeDefinition type, string labelOrCaption)
    {
        var registry = RegistryWith(type)();
        var world = WorldRuntime.CreateNew(new InlineDispatcher(), registry);
        var key = type.SchemaVersion == 1 ? "label" : "caption";
        world.ExecuteOrThrow(new CreateObjectCommand("acme.widget", "W", InitialProperties: new Dictionary<string, WorldValue> { [key] = WorldValue.Of(labelOrCaption) }));
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, registry);
    }

    [Fact]
    public void WritesCurrentVersion_WithTypeVersions()
    {
        var json = JsonNode.Parse(SaveWidget(Widget(1), "x"))!;

        Assert.Equal(WorldFormat.CurrentVersion, json["formatVersion"]!.GetValue<int>());
        Assert.All(json["objects"]!.AsArray(), o => Assert.Equal(1, o!["typeVersion"]!.GetValue<int>()));
    }

    [Fact]
    public void Version1Documents_StillLoad()
    {
        var world = NewWorld();
        world.Create<CounterObject>("Count").Value = 4;
        var doc = JsonNode.Parse(WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch))!.AsObject();
        doc["formatVersion"] = 1;
        doc.Remove("requires");
        foreach (var obj in doc["objects"]!.AsArray())
            obj!.AsObject().Remove("typeVersion");

        var loaded = WorldDocumentSerializer.Deserialize(Encoding.UTF8.GetBytes(doc.ToJsonString()));

        Assert.Equal(1, loaded.FormatVersion);
        Assert.Equal(4, loaded.Snapshot.Objects.Values.Single(o => o.Name == "Count").GetProperty("value").AsInt());
        Assert.All(loaded.Snapshot.Objects.Values, o => Assert.Equal(1, o.TypeVersion));
    }

    [Fact]
    public void OlderTypeVersion_IsMigrated()
    {
        var bytes = SaveWidget(Widget(1), "hello");
        var v2 = Widget(2, (from, props) =>
        {
            Assert.Equal(1, from);
            props["caption"] = props["label"];
            props.Remove("label");
        });

        var loaded = WorldDocumentSerializer.Deserialize(bytes, RegistryWith(v2));

        var widget = loaded.Snapshot.Objects.Values.Single(o => o.TypeKey == "acme.widget");
        Assert.Equal(2, widget.TypeVersion);
        Assert.Equal("hello", widget.GetProperty("caption").AsString());
        Assert.Equal("idle", widget.GetProperty("status").AsString());
        Assert.False(widget.Properties.ContainsKey("label"));
    }

    [Fact]
    public void OlderTypeVersion_WithoutMigration_IsRejected()
    {
        var bytes = SaveWidget(Widget(1), "hello");
        var ex = Assert.Throws<WorldLoadException>(() => WorldDocumentSerializer.Deserialize(bytes, RegistryWith(Widget(2))));
        Assert.Contains("provides no migration", ex.Message);
    }

    [Fact]
    public void NewerTypeVersion_BecomesPlaceholder_AndRoundTripsUnchanged()
    {
        var bytes = SaveWidget(Widget(2), "from the future");

        var loaded = WorldDocumentSerializer.Deserialize(bytes, RegistryWith(Widget(1)));

        Assert.True(loaded.Registry.Get("acme.widget").IsPlaceholder);
        Assert.Contains(loaded.Warnings, w => w.Contains("newer version of its extension"));
        var widget = loaded.Snapshot.Objects.Values.Single(o => o.TypeKey == "acme.widget");
        Assert.Equal(2, widget.TypeVersion);

        var again = WorldDocumentSerializer.Deserialize(
            WorldDocumentSerializer.Serialize(loaded.Snapshot, WorldMetadata.Empty, DateTimeOffset.UnixEpoch, loaded.Registry),
            RegistryWith(Widget(2)));
        Assert.Equal("from the future", again.Snapshot.Objects[widget.Id].GetProperty("caption").AsString());
    }

    [Fact]
    public void RuntimeOnlyProperties_AreNotWritten()
    {
        var text = Encoding.UTF8.GetString(SaveWidget(Widget(2), "c"));
        Assert.Contains("caption", text);
        Assert.DoesNotContain("status", text);
    }

    [Fact]
    public void OlderInstalledExtension_IsReported()
    {
        var bytes = SaveWidget(Widget(1), "x"); // saved with acme.tools 2.0.0
        Func<TypeRegistry> older = () =>
        {
            var registry = BuiltInTypes.CreateRegistry();
            registry.Register(Widget(1), new TypeOwner("acme.tools", "1.5.0"));
            return registry;
        };

        var loaded = WorldDocumentSerializer.Deserialize(bytes, older);
        Assert.Contains(loaded.Warnings, w => w.Contains("saved with extension 'acme.tools' 2.0.0; 1.5.0 is installed"));
    }

    [Fact]
    public void TextBoxFromBeforeSpec2_KeepsChangedOnEveryKeystroke() // Spec 2 §3
    {
        var world = NewWorld();
        world.Create<TextBoxObject>("Old").Text = "hi";
        world.Create<TextBoxObject>("New");
        var doc = JsonNode.Parse(WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch))!.AsObject();
        var old = doc["objects"]!.AsArray().Single(o => o!["name"]?.GetValue<string>() == "Old")!.AsObject();
        Assert.Equal(2, old["typeVersion"]!.GetValue<int>());
        old["typeVersion"] = 1;
        var props = old["properties"]!.AsObject();
        foreach (var key in new[] { PropertyKeys.Placeholder, PropertyKeys.Multiline, PropertyKeys.ReadOnly, PropertyKeys.ChangeOn })
            Assert.True(props.Remove(key), key);

        var loaded = WorldDocumentSerializer.Deserialize(Encoding.UTF8.GetBytes(doc.ToJsonString())).Snapshot.Objects.Values;

        var migrated = loaded.Single(o => o.Name == "Old");
        Assert.Equal(2, migrated.TypeVersion);
        Assert.Equal(TextChangeModes.Keystroke, migrated.GetProperty(PropertyKeys.ChangeOn).AsString());
        Assert.Equal("hi", migrated.GetProperty(PropertyKeys.Text).AsString());
        Assert.False(migrated.GetProperty(PropertyKeys.Multiline).AsBool());
        Assert.Equal(TextChangeModes.Commit, loaded.Single(o => o.Name == "New").GetProperty(PropertyKeys.ChangeOn).AsString());
    }
}
