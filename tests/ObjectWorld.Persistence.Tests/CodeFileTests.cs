using System.Text.Json.Nodes;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using static ObjectWorld.Persistence.Tests.TestSupport;

namespace ObjectWorld.Persistence.Tests;

/// <summary>Spec 13.2: shared code files on the world root, in the runtime and in the file (format 4).</summary>
public class CodeFileTests
{
    private static readonly CodeFile Money = new("Money", "public static class Money { }\n");

    [Fact]
    public void SetCodeFiles_replaces_them_and_marks_the_world_changed()
    {
        var world = NewWorld();
        var before = world.CaptureSnapshot().PersistentRevision;

        world.ExecuteOrThrow(new SetCodeFilesCommand([Money]));

        var snapshot = world.CaptureSnapshot();
        Assert.Equal([Money], snapshot.Root.Code);
        Assert.True(snapshot.PersistentRevision > before);

        // Setting the same files again changes nothing.
        world.ExecuteOrThrow(new SetCodeFilesCommand([Money]));
        Assert.Equal(snapshot.Revision, world.CaptureSnapshot().Revision);
    }

    [Fact]
    public void Bindings_round_trip()
    {
        var world = NewWorld();
        var label = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label, "A")).ObjectId!.Value;
        world.ExecuteOrThrow(new SetBindingCommand(label, "text", "{Other.text}"));
        world.ExecuteOrThrow(new SetBindingCommand(label, "width", "{Other.width * 2}", Enabled: false));

        var loaded = RoundTrip(world.CaptureSnapshot()).Snapshot.Objects[label];

        Assert.Equal(new BindingRecord("{Other.text}"), loaded.Bindings["text"]);
        Assert.Equal(new BindingRecord("{Other.width * 2}", false), loaded.Bindings["width"]);
    }

    [Fact]
    public void Code_files_round_trip_in_order_in_the_world_and_in_apps()
    {
        var world = NewWorld();
        var app = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "A")).ObjectId!.Value;
        var document = world.GetSnapshot(app).App!;
        var inner = WorldRuntime.Restore(document.World, new InlineDispatcher(), world.Types);
        inner.ExecuteOrThrow(new SetCodeFilesCommand([new CodeFile("Inside", "class I { }")]));
        world.ExecuteOrThrow(new SetAppDocumentCommand(app, document with { World = inner.CaptureSnapshot() }));
        world.ExecuteOrThrow(new SetCodeFilesCommand([new CodeFile("Z", ""), Money]));

        var loaded = RoundTrip(world.CaptureSnapshot()).Snapshot;

        AssertGraphEqual(world.CaptureSnapshot(), loaded);
        Assert.Equal(["Z", "Money"], loaded.Root.Code.Select(f => f.Name));
        Assert.Equal("class I { }", Assert.Single(loaded.Objects[app].App!.World.Root.Code).Source);
    }

    [Fact]
    public void A_world_without_code_writes_none_and_version_3_files_load()
    {
        var bytes = WorldDocumentSerializer.Serialize(NewWorld().CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch);
        var json = JsonNode.Parse(bytes)!;
        Assert.Equal(WorldFormat.CurrentVersion, json["formatVersion"]!.GetValue<int>());
        Assert.All(json["objects"]!.AsArray(), o => Assert.Null(o!["code"]));

        json["formatVersion"] = 3;
        var loaded = WorldDocumentSerializer.Deserialize(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString()));
        Assert.Empty(loaded.Snapshot.Root.Code);
    }

    [Fact]
    public void Bad_sets_of_files_are_refused()
    {
        var world = NewWorld();
        IReadOnlyList<CodeFile>[] bad =
        [
            [Money, Money with { Name = "MONEY" }],
            [new CodeFile(" ", "")],
            [new CodeFile(new string('n', CodeFile.MaxNameLength + 1), "")],
            [.. Enumerable.Range(0, CodeFile.MaxFiles + 1).Select(i => new CodeFile($"F{i}", ""))],
            [new CodeFile("A", new string(' ', CodeFile.MaxTotalLength)), new CodeFile("B", " ")],
        ];

        Assert.All(bad, files => Assert.False(world.Execute(new SetCodeFilesCommand(files)).Succeeded));
        Assert.Empty(world.CaptureSnapshot().Root.Code);
    }

    [Fact]
    public void A_file_with_code_anywhere_but_the_root_is_refused()
    {
        var world = NewWorld();
        world.ExecuteOrThrow(new SetCodeFilesCommand([Money]));
        var json = JsonNode.Parse(WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch))!;
        var objects = json["objects"]!.AsArray();
        var root = objects.Single(o => o!["type"]!.GetValue<string>() == TypeKeys.World)!;
        var desktop = objects.Single(o => o!["type"]!.GetValue<string>() == TypeKeys.Desktop)!;
        desktop["code"] = root["code"]!.DeepClone();

        var error = Assert.Throws<WorldLoadException>(() =>
            WorldDocumentSerializer.Deserialize(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString())));
        Assert.Contains("not the world root", error.Message);
    }
}
