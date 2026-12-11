using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using static ObjectWorld.Persistence.Tests.TestSupport;

namespace ObjectWorld.Persistence.Tests;

/// <summary>Spec 12.1: the App type and its app document, in the runtime and in the file (format 3).</summary>
public class AppDocumentTests
{
    private static (WorldRuntime World, ObjectId App) WorldWithApp()
    {
        var world = WorldRuntime.CreateNew(new InlineDispatcher());
        var app = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "Notes app", InitialProperties: new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Title] = WorldValue.Of("Notes"),
            [PropertyKeys.WindowWidth] = WorldValue.Of(500.0),
        })).ObjectId!.Value;
        return (world, app);
    }

    /// <summary>The app's document edited the way the app editor will: as its own world.</summary>
    private static AppDocument WithLabel(WorldRuntime host, ObjectId app, string text)
    {
        var document = host.GetSnapshot(app).App!;
        var inner = WorldRuntime.Restore(document.World, new InlineDispatcher(), host.Types);
        var label = inner.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Button, "Greeting", InitialProperties: new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Text] = WorldValue.Of(text),
        })).ObjectId!.Value;
        inner.ExecuteOrThrow(new BindBehaviorCommand(label, SlotNames.Click, "Print(\"hi\");"));
        return document with { World = inner.CaptureSnapshot(), WorkspaceText = "Print(1);" };
    }

    [Fact]
    public void A_new_app_has_an_empty_stretching_document_at_its_window_size()
    {
        var (world, app) = WorldWithApp();
        var document = world.GetSnapshot(app).App!;
        Assert.Equal(2, document.World.Objects.Count);
        Assert.Equal(DesktopSizes.Stretch, document.World.Root.GetProperty(PropertyKeys.DesktopSize).AsString());
        Assert.Equal("Notes", document.World.Root.GetProperty(PropertyKeys.Title).AsString());
        Assert.Equal(500.0, document.World.Desktop.GetProperty(PropertyKeys.Width).AsDouble());
        Assert.Equal(480.0, document.World.Desktop.GetProperty(PropertyKeys.Height).AsDouble());
        Assert.Empty(document.Validate(world.Types));
        Assert.Empty(WorldGraphValidator.Validate(world.CaptureSnapshot(), world.Types));
    }

    [Fact]
    public void SetAppDocument_replaces_it_and_marks_the_world_changed()
    {
        var (world, app) = WorldWithApp();
        var before = world.CaptureSnapshot().PersistentRevision;
        world.ExecuteOrThrow(new SetAppDocumentCommand(app, WithLabel(world, app, "Hello")));
        Assert.Equal(3, world.GetSnapshot(app).App!.World.Objects.Count);
        Assert.True(world.CaptureSnapshot().PersistentRevision > before);
    }

    [Fact]
    public void Only_apps_hold_documents()
    {
        var (world, app) = WorldWithApp();
        var label = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label, "L")).ObjectId!.Value;
        var result = world.Execute(new SetAppDocumentCommand(label, world.GetSnapshot(app).App!));
        Assert.False(result.Succeeded);
        Assert.Contains("not an app", result.Error);
    }

    [Fact]
    public void An_app_inside_an_app_is_refused()
    {
        var (world, app) = WorldWithApp();
        var document = world.GetSnapshot(app).App!;
        var inner = document.World.Objects.Values.Single(o => o.TypeKey == TypeKeys.World);
        var nested = world.GetSnapshot(app) with { ParentId = inner.Id };
        var root = inner with { Children = inner.Children.Add(nested.Id) };
        var bad = document with { World = document.World with { Objects = document.World.Objects.SetItem(root.Id, root).Add(nested.Id, nested) } };
        var result = world.Execute(new SetAppDocumentCommand(app, bad));
        Assert.False(result.Succeeded);
        Assert.Contains("can't contain another app", result.Error);
    }

    [Fact]
    public void References_outside_the_app_are_refused()
    {
        var (world, app) = WorldWithApp();
        var hostLabel = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label, "Host label")).ObjectId!.Value;
        var document = WithLabel(world, app, "x");
        var label = document.World.Objects.Values.Single(o => o.TypeKey == TypeKeys.Button);
        var forged = label with { Properties = label.Properties.SetItem(PropertyKeys.Text, WorldValue.Of(hostLabel)) };
        var bad = document with { World = document.World with { Objects = document.World.Objects.SetItem(label.Id, forged) } };
        var result = world.Execute(new SetAppDocumentCommand(app, bad));
        Assert.False(result.Succeeded);
        Assert.Contains(hostLabel.ToString(), result.Error);
    }

    [Fact]
    public void An_app_has_at_most_2000_objects()
    {
        var (world, app) = WorldWithApp();
        var document = world.GetSnapshot(app).App!;
        var desktop = document.World.Desktop;
        var objects = document.World.Objects.ToBuilder();
        var children = ImmutableArray.CreateBuilder<ObjectId>();
        var template = WithLabel(world, app, "x").World.Objects.Values.Single(o => o.TypeKey == TypeKeys.Button) with { Behaviors = ImmutableSortedDictionary.Create<string, BehaviorRecord>(StringComparer.Ordinal) };
        for (var i = 0; i < AppDocument.MaxObjects; i++)
        {
            var label = template with { Id = ObjectId.New(), ParentId = desktop.Id };
            objects[label.Id] = label;
            children.Add(label.Id);
        }
        objects[desktop.Id] = desktop with { Children = children.ToImmutable() };
        var big = document with { World = document.World with { Objects = objects.ToImmutable() } };
        Assert.Contains("at most 2000 objects", Assert.Single(big.Validate(world.Types)));
    }

    [Fact]
    public void Apps_round_trip_through_the_file()
    {
        var (world, app) = WorldWithApp();
        world.ExecuteOrThrow(new SetAppDocumentCommand(app, WithLabel(world, app, "Hello")));
        var bytes = WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, world.Types);

        var json = JsonNode.Parse(bytes)!;
        Assert.Equal(WorldFormat.CurrentVersion, json["formatVersion"]!.GetValue<int>());
        var record = json["objects"]!.AsArray().Single(o => o!["type"]!.GetValue<string>() == TypeKeys.App)!;
        Assert.Equal("Print(1);", record["app"]!["workspace"]!.GetValue<string>());
        Assert.Equal(3, record["app"]!["objects"]!.AsArray().Count);

        var loaded = WorldDocumentSerializer.Deserialize(bytes);
        var document = loaded.Snapshot.Objects[app].App!;
        var label = document.World.Objects.Values.Single(o => o.TypeKey == TypeKeys.Button);
        Assert.Equal("Hello", label.GetProperty(PropertyKeys.Text).AsString());
        Assert.Equal("Print(\"hi\");", label.Behaviors[SlotNames.Click].Source);
        Assert.Equal(world.GetSnapshot(app).App!.World.RootId, document.World.RootId);
        Assert.Equal(bytes, WorldDocumentSerializer.Serialize(loaded.Snapshot, WorldMetadata.Empty, DateTimeOffset.UnixEpoch, loaded.Registry));
    }

    [Fact]
    public void A_nested_app_in_a_file_is_refused()
    {
        var (world, app) = WorldWithApp();
        var json = JsonNode.Parse(WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, world.Types))!;
        var record = json["objects"]!.AsArray().Single(o => o!["type"]!.GetValue<string>() == TypeKeys.App)!;
        var inner = record["app"]!["objects"]!.AsArray()[1]!; // the app's desktop
        inner["app"] = record["app"]!.DeepClone();
        var error = Assert.Throws<WorldLoadException>(() => WorldDocumentSerializer.Deserialize(Encoding.UTF8.GetBytes(json.ToJsonString())));
        Assert.Contains("can't contain another app", error.Message);
    }

    [Fact]
    public void An_app_record_without_a_document_is_refused()
    {
        var (world, _) = WorldWithApp();
        var json = JsonNode.Parse(WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, world.Types))!;
        var record = json["objects"]!.AsArray().Single(o => o!["type"]!.GetValue<string>() == TypeKeys.App)!.AsObject();
        record.Remove("app");
        var error = Assert.Throws<WorldLoadException>(() => WorldDocumentSerializer.Deserialize(Encoding.UTF8.GetBytes(json.ToJsonString())));
        Assert.Contains("has no app document", error.Message);
    }

    [Fact]
    public void The_trust_hash_covers_the_behaviors_inside_apps()
    {
        var (world, app) = WorldWithApp();
        var empty = WorldLibrary.BehaviorHash(world.CaptureSnapshot());
        world.ExecuteOrThrow(new SetAppDocumentCommand(app, WithLabel(world, app, "Hello")));
        var bound = world.CaptureSnapshot();
        Assert.NotEqual(empty, WorldLibrary.BehaviorHash(bound));

        // The same app with other code, as if the file had been edited outside ObjectWorld.
        var document = bound.Objects[app].App!;
        var button = document.World.Objects.Values.Single(o => o.TypeKey == TypeKeys.Button);
        var changed = button with { Behaviors = button.Behaviors.SetItem(SlotNames.Click, button.Behaviors[SlotNames.Click] with { Source = "Print(\"other\");" }) };
        world.ExecuteOrThrow(new SetAppDocumentCommand(app, document with { World = document.World with { Objects = document.World.Objects.SetItem(button.Id, changed) } }));
        Assert.NotEqual(WorldLibrary.BehaviorHash(bound), WorldLibrary.BehaviorHash(world.CaptureSnapshot()));
    }

    [Fact]
    public void Version_2_files_load_unchanged()
    {
        var world = WorldRuntime.CreateNew(new InlineDispatcher());
        world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label, "L"));
        var json = JsonNode.Parse(WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, world.Types))!;
        json["formatVersion"] = 2;
        var loaded = WorldDocumentSerializer.Deserialize(Encoding.UTF8.GetBytes(json.ToJsonString()));
        Assert.Equal(2, loaded.FormatVersion);
        Assert.Equal(world.CaptureSnapshot().Objects.Count, loaded.Snapshot.Objects.Count);
    }
}
