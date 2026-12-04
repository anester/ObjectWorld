using Microsoft.Extensions.Time.Testing;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Auto-refresh of data sources: when it runs, what triggers it, and what never does.</summary>
public sealed class DataRefreshSchedulerTests : IDisposable
{
    private sealed class Source(ObjectRuntimeContext context, DataRefreshSchedulerTests test) : DataSourceRuntime(context), IRefreshable
    {
        public async Task RefreshAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref test._runs);
            if (test._gate is { } gate)
                await gate.Task.WaitAsync(cancellationToken);
            if (test._fail)
                throw new InvalidOperationException("server down");
        }
    }

    private sealed class DelegateExtension(Action<IExtensionBuilder> register) : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) => register(builder);
    }

    private sealed class NullSink : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, WorldValue? data = null) { }
    }

    private readonly FakeTimeProvider _time = new();
    private readonly WorldRuntime _world;
    private readonly ObjectRuntimeManager _runtimes;
    private readonly DataRefreshScheduler _scheduler;
    private int _runs;
    private TaskCompletionSource? _gate;
    private bool _fail;

    public DataRefreshSchedulerTests()
    {
        ObjectTypeDefinition Type(string key, bool dataSource) =>
            new(key, key, isVisual: false, isUserCreatable: true, ContainmentKind.None,
            [
                new PropertyDefinition("query", ValueKind.String, WorldValue.Of("")),
                new PropertyDefinition("status", ValueKind.String, WorldValue.Of(""), persisted: false),
                .. DataSources.AutoRefreshProperties,
            ])
            {
                Capabilities = dataSource ? [DataSources.Capability] : [],
            };

        var catalog = ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source,
            new ExtensionSource("t", new DelegateExtension(b =>
            {
                b.AddType(Type("t.source", dataSource: true)).WithRuntime(ctx => new Source(ctx, this));
                b.AddType(Type("t.other", dataSource: false)).WithRuntime(ctx => new Source(ctx, this));
                b.AddType(new ObjectTypeDefinition("t.conn", "Conn", isVisual: false, isUserCreatable: true, ContainmentKind.None, []));
            })),
        ]);
        _world = WorldRuntime.CreateNew(new ManualDispatcher(), catalog.CreateTypeRegistry(), catalog.Handles);
        _runtimes = new ObjectRuntimeManager(_world, catalog, new NullSink(), new ExtensionServices(_world.Diagnostics, _time, new InMemorySecretStore()));
        _scheduler = new DataRefreshScheduler(_world, _time);
    }

    public void Dispose()
    {
        _gate?.TrySetResult();
        _scheduler.Dispose();
        _world.Close();
        _runtimes.ShutdownAsync().GetAwaiter().GetResult();
    }

    private void WaitForRuns(int expected)
    {
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _runs) >= expected, TimeSpan.FromSeconds(10)), $"Expected {expected} runs, saw {_runs}.");
        Thread.Sleep(50); // and no more than that
        Assert.Equal(expected, Volatile.Read(ref _runs));
    }

    private ObjectHandle AutoSource(bool autoRun = true, long refreshSec = 0)
    {
        var source = _world.Create("t.source", "S");
        source.SetProperty(DataSources.AutoRunProperty, autoRun);
        source.SetProperty(DataSources.RefreshSecProperty, refreshSec);
        return source;
    }

    [Fact]
    public void Disabled_RunsNothing_ThenEnabling_RunsAutoSourcesOnce()
    {
        var source = AutoSource();
        _world.Create("t.source", "Manual"); // autoRun off
        source.SetProperty("query", "changed");
        _time.Advance(TimeSpan.FromSeconds(5));
        WaitForRuns(0);

        _scheduler.Enabled = true;
        WaitForRuns(1);
    }

    [Fact]
    public void InputChanges_AreDebounced_IntoOneRun()
    {
        var source = AutoSource();
        _scheduler.Enabled = true;
        WaitForRuns(1);

        source.SetProperty("query", "a");
        source.SetProperty("query", "ab");
        _time.Advance(TimeSpan.FromMilliseconds(300));
        source.SetProperty("query", "abc");
        _time.Advance(TimeSpan.FromMilliseconds(300));
        WaitForRuns(1); // the last change restarted the wait
        _time.Advance(TimeSpan.FromMilliseconds(250));
        WaitForRuns(2);
    }

    [Fact]
    public void RuntimeOnlyStatus_NeverTriggersARun()
    {
        var source = AutoSource();
        _scheduler.Enabled = true;
        WaitForRuns(1);

        source.SetProperty("status", "ran"); // what a run itself writes
        _time.Advance(TimeSpan.FromSeconds(2));
        WaitForRuns(1);
    }

    [Fact]
    public void ReferenceChanges_TriggerARun()
    {
        var source = AutoSource();
        var conn = _world.Create("t.conn");
        _scheduler.Enabled = true;
        WaitForRuns(1);

        source.SetReference("connection", conn);
        _time.Advance(TimeSpan.FromSeconds(1));
        WaitForRuns(2);
    }

    [Fact]
    public void Interval_RunsRepeatedly_UntilTurnedOff()
    {
        var source = AutoSource(autoRun: false, refreshSec: 10);
        _scheduler.Enabled = true;
        WaitForRuns(1); // initial load
        Assert.Contains(source.Id, _scheduler.Scheduled);

        _time.Advance(TimeSpan.FromSeconds(10));
        WaitForRuns(2);
        _time.Advance(TimeSpan.FromSeconds(10));
        WaitForRuns(3);

        source.SetProperty(DataSources.RefreshSecProperty, 0L);
        _time.Advance(TimeSpan.FromSeconds(30));
        WaitForRuns(3);
        Assert.Empty(_scheduler.Scheduled);
    }

    [Fact]
    public void ChangesDuringARun_QueueExactlyOneMore()
    {
        _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = AutoSource(refreshSec: 5);
        _scheduler.Enabled = true;
        WaitForRuns(1);

        for (var i = 0; i < 3; i++)
        {
            source.SetProperty("query", $"q{i}");
            _time.Advance(TimeSpan.FromSeconds(5)); // debounce and interval both fire while the run is stuck
        }
        WaitForRuns(1);

        var gate = _gate;
        _gate = null;
        gate.SetResult();
        WaitForRuns(2);
    }

    [Fact]
    public void Disabling_StopsTimers_AndCancelsTheRunInFlight()
    {
        _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = AutoSource(refreshSec: 5);
        _scheduler.Enabled = true;
        WaitForRuns(1);

        _scheduler.Enabled = false; // e.g. safe mode turned on
        Assert.Empty(_scheduler.Scheduled);
        source.SetProperty("query", "x");
        _time.Advance(TimeSpan.FromSeconds(30));
        WaitForRuns(1);
    }

    [Fact]
    public void Failures_AreLogged_AndIntervalsContinue()
    {
        _fail = true;
        var failures = 0;
        _scheduler.Ran += (_, error) => { if (error is not null) Interlocked.Increment(ref failures); };
        AutoSource(autoRun: false, refreshSec: 5);
        _scheduler.Enabled = true;
        WaitForRuns(1);
        _time.Advance(TimeSpan.FromSeconds(5));
        WaitForRuns(2);

        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref failures) == 2, TimeSpan.FromSeconds(5)));
        Assert.Contains(_world.Diagnostics.Entries, e => e.Category == "refresh" && e.Message.Contains("server down"));
    }

    [Fact]
    public void TypesWithoutTheDataSourceCapability_AreIgnored()
    {
        var other = _world.Create("t.other");
        other.SetProperty(DataSources.AutoRunProperty, true);
        _scheduler.Enabled = true;
        other.SetProperty("query", "x");
        _time.Advance(TimeSpan.FromSeconds(2));
        WaitForRuns(0);
    }

    [Fact]
    public void RefreshInterval_HasAFloor()
    {
        var source = _world.Create("t.source");
        Assert.False(_world.Execute(new Core.Commands.SetPropertyCommand(source.Id, DataSources.RefreshSecProperty, WorldValue.Of(2L))).Succeeded);
        Assert.True(_world.Execute(new Core.Commands.SetPropertyCommand(source.Id, DataSources.RefreshSecProperty, WorldValue.Of(5L))).Succeeded);
        Assert.True(_world.Execute(new Core.Commands.SetPropertyCommand(source.Id, DataSources.RefreshSecProperty, WorldValue.Of(0L))).Succeeded);
    }
}
