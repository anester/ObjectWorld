using Microsoft.Extensions.Time.Testing;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>
/// An opened world must not run data sources (with the user's saved credentials) until it is trusted,
/// and safe mode stops auto-refresh like it stops behaviors and clocks.
/// </summary>
public sealed class AutoRefreshTrustTests : IDisposable
{
    private sealed class Source(ObjectRuntimeContext context, Action ran) : DataSourceRuntime(context), IRefreshable
    {
        public Task RefreshAsync(CancellationToken cancellationToken)
        {
            ran();
            return Task.CompletedTask;
        }
    }

    private sealed class SourceExtension(Action ran) : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) =>
            builder.AddType(new ObjectTypeDefinition("t.source", "Source", isVisual: false, isUserCreatable: true, ContainmentKind.None,
                [new PropertyDefinition("query", ValueKind.String, WorldValue.Of("")), .. DataSources.AutoRefreshProperties])
            {
                Capabilities = [DataSources.Capability],
            }).WithRuntime(ctx => new Source(ctx, ran));
    }

    private readonly FakeTimeProvider _time = new();
    private readonly WorldEnvironment _environment;
    private readonly ShellViewModel _shell;
    private readonly ScriptingViewModel _scripting;
    private int _runs;

    public AutoRefreshTrustTests()
    {
        _environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("t", new SourceExtension(() => Interlocked.Increment(ref _runs)))]));
        _shell = new ShellViewModel(() => _environment.CreateWorld());
        _scripting = new ScriptingViewModel(_shell, _environment.CreateCompiler(), _time, _environment.Catalog);
    }

    public void Dispose()
    {
        _shell.World.Close();
        _scripting.Dispose();
    }

    private void AssertRuns(int expected)
    {
        // Generous, like PumpUntil: the whole solution's tests in parallel can starve the thread pool for seconds.
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _runs) >= expected, TimeSpan.FromSeconds(60)), $"Expected {expected} runs, saw {_runs}.");
        Thread.Sleep(50);
        Assert.Equal(expected, Volatile.Read(ref _runs));
    }

    [Fact]
    public void OpenedWorld_WaitsForTrust_AndSafeModeStopsIt()
    {
        // Author a world with an auto-running source, as if saved earlier.
        var source = _shell.World.Create("t.source", "S");
        source.SetProperty(DataSources.AutoRunProperty, true);
        _time.Advance(TimeSpan.FromSeconds(1));
        AssertRuns(1); // a world created in this session is trusted
        var saved = _shell.World.CaptureSnapshot();

        // Reopen it: untrusted, so nothing runs, even when its inputs change.
        _shell.ReplaceWorld(WorldRuntime.Restore(saved, _shell.Dispatcher(), _environment.Catalog.CreateTypeRegistry()), trusted: false);
        _shell.World.Find("S").SetProperty("query", "changed");
        _time.Advance(TimeSpan.FromSeconds(2));
        AssertRuns(1);
        Assert.False(_scripting.Refresh!.Enabled);

        _scripting.TrustWorld();
        AssertRuns(2);

        _scripting.SafeMode = true;
        _shell.World.Find("S").SetProperty("query", "again");
        _time.Advance(TimeSpan.FromSeconds(2));
        AssertRuns(2);

        _scripting.SafeMode = false; // back on: loads again
        AssertRuns(3);
    }
}
