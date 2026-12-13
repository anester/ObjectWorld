using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Hosting;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>E3 "done when": a fake data source drives a test grid view through a persisted source reference.</summary>
public class DataSourceBindingTests
{
    /// <summary>A data source whose results the test publishes directly, from any thread.</summary>
    public sealed class FakeSourceRuntime(ObjectRuntimeContext context) : DataSourceRuntime(context)
    {
        public void PublishResult(DataResult result) => Publish(result);

        public void PublishRows(params string[] values)
        {
            var builder = new DataResultBuilder([new DataColumn("value", ValueKind.String)]);
            foreach (var v in values)
                builder.AddRow(WorldValue.Of(v));
            Publish(builder.Build(DateTimeOffset.UtcNow));
        }
    }

    /// <summary>The minimal "grid": shows row count and values of whatever its source publishes.</summary>
    private sealed class TableView : ObjectView
    {
        private readonly TextBlock _text = new();
        private readonly DataSourceBinding _binding;

        public TableView(IRenderContext context, ObjectId id) : base(context, id)
        {
            SetContent(_text);
            _binding = new DataSourceBinding(context, result =>
                _text.Text = result is null ? "no data" : $"{result.RowCount}: {string.Join(",", Enumerable.Range(0, result.RowCount).Select(r => result.GetValue(r, 0)))}");
        }

        public string Shown => _text.Text ?? "";

        protected override void Update(ObjectSnapshot snapshot) => _binding.Update(snapshot);

        public override void Dispose()
        {
            _binding.Dispose();
            base.Dispose();
        }
    }

    private sealed class DataExtension : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder)
        {
            builder.AddType(new ObjectTypeDefinition("fake.source", "Fake source", isVisual: false, isUserCreatable: true, ContainmentKind.None, []))
                .WithRuntime(ctx => new FakeSourceRuntime(ctx));
            builder.AddType(new ObjectTypeDefinition("fake.table", "Table", isVisual: true, isUserCreatable: true, ContainmentKind.None,
                BuiltInTypes.GeometryProperties(200, 100)));
            builder.AddRenderer("fake.table", (c, id) => new TableView(c, id));
        }
    }

    private sealed record Setup(ShellViewModel Shell, ScriptingViewModel Scripting, WorldViewHost Host) : IDisposable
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
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("fake", new DataExtension())]));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        var scripting = new ScriptingViewModel(shell, environment.CreateCompiler(), catalog: environment.Catalog);
        return new Setup(shell, scripting, new WorldViewHost(shell, environment.CreateRenderers()));
    }

    private static void Flush(ShellViewModel shell)
    {
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void TableShowsPublishedResults_IncludingFromBackgroundThreads()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.source", "Orders");
        var table = world.Create("fake.table");
        var view = Assert.IsType<TableView>(s.Host.Views[table.Id]);
        Assert.Equal("no data", view.Shown);

        table.SetReference("source", source);
        Assert.Equal("no data", view.Shown); // bound, nothing published yet

        var runtime = world.GetRuntime<FakeSourceRuntime>(source.Id);
        var revision = world.Revision;
        Task.Run(() => runtime.PublishRows("a", "b", "c")).Wait();
        Flush(s.Shell);

        Assert.Equal("3: a,b,c", view.Shown);
        Assert.Equal(revision, world.Revision); // publishing is runtime state, not a world change
    }

    [AvaloniaFact]
    public void NewViews_ShowTheCurrentResultImmediately()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.source");
        world.GetRuntime<FakeSourceRuntime>(source.Id).PublishRows("x");

        var table = world.Create("fake.table");
        table.SetReference("source", source);

        Assert.Equal("1: x", Assert.IsType<TableView>(s.Host.Views[table.Id]).Shown);
    }

    [AvaloniaFact]
    public void ChangingTheReference_Rebinds_AndReleasesTheOldSource()
    {
        using var s = Create();
        var world = s.Shell.World;
        var first = world.Create("fake.source");
        var second = world.Create("fake.source");
        var table = world.Create("fake.table");
        var view = Assert.IsType<TableView>(s.Host.Views[table.Id]);
        var firstRuntime = world.GetRuntime<FakeSourceRuntime>(first.Id);
        var secondRuntime = world.GetRuntime<FakeSourceRuntime>(second.Id);

        table.SetReference("source", first);
        Assert.Equal(1, firstRuntime.SubscriberCount);

        table.SetReference("source", second);
        Assert.Equal(0, firstRuntime.SubscriberCount);
        Assert.Equal(1, secondRuntime.SubscriberCount);

        firstRuntime.PublishRows("stale");
        secondRuntime.PublishRows("fresh");
        Flush(s.Shell);
        Assert.Equal("1: fresh", view.Shown);

        table.ClearReference("source");
        Assert.Equal(0, secondRuntime.SubscriberCount);
        Assert.Equal("no data", view.Shown);
    }

    [AvaloniaFact]
    public void DeletingTheView_Unsubscribes()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.source");
        var table = world.Create("fake.table");
        table.SetReference("source", source);
        var runtime = world.GetRuntime<FakeSourceRuntime>(source.Id);
        Assert.Equal(1, runtime.SubscriberCount);

        world.Delete(table.Id);

        Assert.Equal(0, runtime.SubscriberCount);
    }

    [AvaloniaFact]
    public void ReferencedSource_CannotBeDeleted_WhileATableUsesIt()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.source");
        world.Create("fake.table").SetReference("source", source);
        s.Shell.SelectedId = source.Id;

        Assert.False(s.Shell.DeleteSelected()!.Succeeded);
        Assert.True(source.Exists);
    }

    [Fact]
    public async Task Scripts_ReadDataSources_ThroughTheWorld()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.source", "Orders");
        world.GetRuntime<FakeSourceRuntime>(source.Id).PublishRows("a", "b");

        s.Scripting.WorkspaceText = """
            var result = World.GetRuntime<IDataSource>(World.Find("Orders").Id).Current!;
            $"{result} first={result.GetValue(0, "value")}"
            """;
        var run = s.Scripting.RunAsync();
        s.Shell.PumpUntil(() => run.IsCompleted);

        Assert.Equal(WorkspaceOutcome.Completed, (await run).Outcome);
        Assert.Contains("=> 2 rows × 1 column first=a", s.Scripting.Output);
    }
}
