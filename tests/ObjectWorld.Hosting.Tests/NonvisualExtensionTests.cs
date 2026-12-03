using System.Text;
using System.Text.Json.Nodes;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Persistence;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting.Tests;

/// <summary>
/// E2 "done when": an extension's nonvisual type does IO in its runtime, raises an event that runs a
/// behavior, is disposed on delete and close, and its world round-trips.
/// </summary>
public sealed class NonvisualExtensionTests : IDisposable
{
    private readonly ManualDispatcher _dispatcher = new();
    private readonly ExtensionCatalog _catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, TestExtensionFixture.Source with { Version = "1.0.0" }]);
    private readonly WorldRuntime _world;
    private readonly ScriptingSession _session;
    private readonly ObjectRuntimeManager _runtimes;
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"objectworld-read-{Guid.NewGuid():N}.txt");

    public NonvisualExtensionTests()
    {
        _world = WorldRuntime.CreateNew(_dispatcher, _catalog.CreateTypeRegistry(), _catalog.Handles);
        _session = new ScriptingSession(_world, new ScriptCompiler(_catalog.ScriptAssemblies, _catalog.ScriptImports), trusted: true);
        _runtimes = new ObjectRuntimeManager(_world, _catalog, _session.Behaviors.Events, new ExtensionServices(_world.Diagnostics, TimeProvider.System, new InMemorySecretStore()));
        File.WriteAllText(_file, "hello world");
    }

    public void Dispose()
    {
        _world.Close();
        _session.Shutdown(TimeSpan.FromSeconds(5));
        _runtimes.ShutdownAsync().GetAwaiter().GetResult();
        File.Delete(_file);
    }

    private void Pump(Func<bool> until) => Assert.True(_dispatcher.RunUntil(until, TimeSpan.FromSeconds(60)), "Timed out.");

    private object RuntimeOf(ObjectHandle obj) => _world.RuntimeProvider!.GetRuntime(obj.Id)!;

    private static bool IsDisposed(object runtime) => (bool)runtime.GetType().GetProperty("IsDisposed")!.GetValue(runtime)!;

    private ObjectHandle Reader(string name)
    {
        var reader = _world.Create("test.filereader", name);
        reader.SetProperty("path", _file);
        return reader;
    }

    private async Task<WorkspaceResult> Run(string code)
    {
        var task = _session.Workspace.RunAsync(code, null, _ => { });
        Pump(() => task.IsCompleted);
        return await task;
    }

    [Fact]
    public async Task RuntimeIO_RaisesEvent_ThatRunsABehavior()
    {
        var reader = Reader("Reader");
        var label = _world.Create<LabelObject>("Out");
        reader.SetBehavior("Completed", """World.Find<LabelObject>("Out").Text = $"read {Event.Data}";""");

        var result = await Run("""await World.Find<FileReaderObject>("Reader").ReadAsync(CancellationToken)""");

        Assert.Equal(WorkspaceOutcome.Completed, result.Outcome);
        Assert.Equal(11L, result.ReturnValue);
        Pump(() => label.Text == "read {length: 11}");
        Assert.Equal(11L, reader.GetProperty("lastLength").AsInt());
    }

    [Fact]
    public async Task FailedIO_RaisesFailedEvent_AndSurfacesTheException()
    {
        var reader = Reader("Reader");
        reader.SetProperty("path", Path.Combine(Path.GetTempPath(), "definitely-missing-" + Guid.NewGuid()));
        var label = _world.Create<LabelObject>("Out");
        reader.SetBehavior("Failed", """World.Find<LabelObject>("Out").Text = "failed";""");

        var result = await Run("""await World.Find<FileReaderObject>("Reader").ReadAsync()""");

        Assert.Equal(WorkspaceOutcome.Threw, result.Outcome);
        Assert.IsType<FileNotFoundException>(result.Exception);
        Pump(() => label.Text == "failed");
    }

    [Fact]
    public async Task EventRaisedFromBehavior_CountsTowardChainDepth()
    {
        var reader = Reader("Reader");
        // Each Completed reads again: an infinite chain unless depth is tracked through the runtime.
        reader.SetBehavior("Completed", """await World.Get<FileReaderObject>(Self.Id).ReadAsync(CancellationToken);""");

        await Run("""await World.Find<FileReaderObject>("Reader").ReadAsync()""");

        Pump(() => _world.Diagnostics.Entries.Any(e => e.Message.Contains("Event chain exceeded")));
    }

    [Fact]
    public async Task UntrustedWorld_DoesIOOnRequest_ButRunsNoBehavior()
    {
        _session.Trusted = false;
        var reader = Reader("Reader");
        var label = _world.Create<LabelObject>("Out");
        reader.SetBehavior("Completed", """World.Find<LabelObject>("Out").Text = "ran";""");

        // The action is an explicit user request: it runs even untrusted.
        var action = Assert.Single(_catalog.ActionsFor("test.filereader"));
        object? result = null;
        var job = _session.Scheduler.TryEnqueue("action", async ct => result = await action.Run(reader, ct))!;
        Pump(() => job.Completion.IsCompleted);
        _dispatcher.RunPending();

        Assert.Equal("11 bytes", result);
        Assert.Equal("Label", label.Text);
        Assert.Equal(0, _session.Behaviors.CompletedInvocations);
    }

    [Fact]
    public async Task RuntimesAreDisposed_OnDelete_AndOnClose()
    {
        var deleted = RuntimeOf(Reader("Deleted"));
        var kept = RuntimeOf(Reader("Kept"));

        _world.Delete(_world.Find("Deleted").Id);
        Assert.True(SpinWait.SpinUntil(() => IsDisposed(deleted), TimeSpan.FromSeconds(5)));
        Assert.False(IsDisposed(kept));

        _world.Close();
        Assert.True(await _runtimes.ShutdownAsync());
        Assert.True(IsDisposed(kept));
    }

    [Fact]
    public async Task World_RoundTrips_WithoutRuntimeState_AndListsItsExtension()
    {
        var reader = Reader("Reader");
        await Run("""await World.Find<FileReaderObject>("Reader").ReadAsync()""");
        Assert.Equal(11L, reader.GetProperty("lastLength").AsInt());

        var bytes = WorldDocumentSerializer.Serialize(_world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, _world.Types);
        var json = JsonNode.Parse(bytes)!;

        var requires = Assert.Single(json["requires"]!.AsArray())!;
        Assert.Equal("test.extension", requires["extension"]!.GetValue<string>());
        Assert.Equal("1.0.0", requires["version"]!.GetValue<string>());
        Assert.Equal(["test.filereader"], requires["types"]!.AsArray().Select(t => t!.GetValue<string>()));
        Assert.DoesNotContain("lastLength", Encoding.UTF8.GetString(bytes));

        var loaded = WorldDocumentSerializer.Deserialize(bytes, _catalog.CreateTypeRegistry);
        var restored = loaded.Snapshot.Objects[reader.Id];
        Assert.Equal(_file, restored.GetProperty("path").AsString());
        Assert.Equal(0L, restored.GetProperty("lastLength").AsInt()); // runtime-only: reset to default
        Assert.Empty(loaded.Warnings);
    }

    [Fact]
    public void MissingExtension_WorldLoadsWithPlaceholders_NamingTheExtension_AndSavesRequirementBack()
    {
        Reader("Reader");
        var bytes = WorldDocumentSerializer.Serialize(_world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, _world.Types);

        var builtInsOnly = ExtensionCatalog.Build([BuiltInTypesExtension.Source]);
        var loaded = WorldDocumentSerializer.Deserialize(bytes, builtInsOnly.CreateTypeRegistry);

        Assert.True(loaded.Registry.Get("test.filereader").IsPlaceholder);
        Assert.Contains(loaded.Warnings, w => w.Contains("need extension 'test.extension' 1.0.0"));

        var resaved = JsonNode.Parse(WorldDocumentSerializer.Serialize(loaded.Snapshot, WorldMetadata.Empty, DateTimeOffset.UnixEpoch, loaded.Registry))!;
        Assert.Equal("test.extension", resaved["requires"]![0]!["extension"]!.GetValue<string>());
    }
}
