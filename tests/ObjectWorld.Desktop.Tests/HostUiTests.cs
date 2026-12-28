using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Extension panels and Tools-menu commands (SDK 1.2).</summary>
public class HostUiTests
{
    private sealed class ProbePanel(IToolContext context) : TextBlock, IDisposable
    {
        public IToolContext Context { get; } = context;
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private sealed class DemoExtension : IObjectWorldExtension
    {
        public List<ProbePanel> Created { get; } = [];

        public void Register(IExtensionBuilder builder) => builder
            .AddPanel(new PanelDefinition("probe", "Probe", context =>
            {
                var panel = new ProbePanel(context);
                Created.Add(panel);
                return panel;
            }) { Description = "Shows the context." })
            .AddPanel(new PanelDefinition("broken", "Broken", _ => throw new InvalidOperationException("panel bug")))
            .AddMenuCommand(new MenuCommandDefinition("say", "Say hello", (context, _) =>
            {
                context.ShowStatus("hello");
                return Task.CompletedTask;
            }))
            .AddMenuCommand(new MenuCommandDefinition("fail", "Fail", async (_, _) =>
            {
                await Task.Yield();
                throw new InvalidOperationException("command bug");
            }));
    }

    private sealed class BadIdExtension : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) =>
            builder.AddPanel(new PanelDefinition("Has Spaces", "Bad", _ => new TextBlock()));
    }

    private static (ShellViewModel Shell, HostToolsViewModel Tools, DemoExtension Demo, ExtensionCatalog Catalog) Create()
    {
        var demo = new DemoExtension();
        var catalog = ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("demo.ui", demo), new ExtensionSource("demo.bad", new BadIdExtension())]);
        var environment = new WorldEnvironment(new ManualDispatcher(), catalog);
        var shell = new ShellViewModel(() => environment.CreateWorld());
        return (shell, HostToolsViewModel.FromCatalog(shell, catalog), demo, catalog);
    }

    [AvaloniaFact]
    public void AUserEdit_IsOneUndoStep_AndOtherCommandsOfAPanelAreNone()
    {
        var (shell, tools, _, _) = Create();
        using var _ = tools;
        var before = shell.World.CaptureSnapshot().Objects.Count;

        tools.Context.Run(new CreateObjectCommand("label", "Unrecorded"));
        Assert.False(shell.History.CanUndo);
        using (tools.Context.BeginUserEdit("Make two"))
        {
            tools.Context.Run(new CreateObjectCommand("label", "One"));
            tools.Context.Run(new CreateObjectCommand("label", "Two"));
        }
        Assert.Equal("Make two", shell.History.UndoDescription);
        Assert.Equal(1, shell.History.Count);
        shell.History.Undo();
        Assert.Equal(before + 1, shell.World.CaptureSnapshot().Objects.Count);

        tools.Context.Run(new CreateObjectCommand("label", "Unrecorded too"));
        Assert.False(shell.History.CanUndo);
    }

    [AvaloniaFact]
    public void Registrations_AreQualifiedByExtension_AndInvalidOnesFailTheExtension()
    {
        var (_, tools, _, catalog) = Create();
        using var _ = tools;

        Assert.Equal(["demo.ui/probe", "demo.ui/broken"], tools.Panels.Select(p => p.Id));
        Assert.Equal(["demo.ui/say", "demo.ui/fail"], tools.Commands.Select(c => c.Id));
        var bad = catalog.Extensions.Single(e => e.Id == "demo.bad");
        Assert.Equal(ExtensionStatus.Failed, bad.Status);
        Assert.Contains("lower case", bad.Error);
    }

    [AvaloniaFact]
    public void Panel_SeesTheWorldAndSelection_AndIsRecreatedForANewWorld()
    {
        var (shell, tools, demo, _) = Create();
        using var _ = tools;

        var open = tools.Open("demo.ui/probe");
        var first = Assert.IsType<ProbePanel>(open.Content);
        Assert.Same(shell.World, first.Context.World);
        Assert.Same(open, tools.Open("demo.ui/probe")); // opening again activates, does not duplicate
        Assert.Single(demo.Created);

        var notified = 0;
        first.Context.PropertyChanged += (_, e) => notified += e.PropertyName == nameof(IToolContext.SelectedId) ? 1 : 0;
        var label = shell.World.Create("label", "L");
        shell.SelectedId = label.Id;
        Assert.Equal(label.Id, first.Context.SelectedId);
        Assert.Equal(1, notified);

        var oldWorld = shell.World;
        shell.NewWorld();

        Assert.True(first.Disposed);
        Assert.True(first.Context.WorldClosing.IsCancellationRequested);
        Assert.Null(first.Context.SelectedId); // the old context no longer reaches the shell
        Assert.False(first.Context.Run(new CreateObjectCommand("label")).Succeeded);
        var second = Assert.IsType<ProbePanel>(open.Content);
        Assert.NotSame(first, second);
        Assert.Same(shell.World, second.Context.World);
        Assert.NotSame(oldWorld, second.Context.World);

        tools.Close("demo.ui/probe");
        Assert.True(second.Disposed);
        Assert.Empty(tools.OpenPanels);
    }

    [AvaloniaFact]
    public void ThrowingPanelFactory_ShowsTheErrorInsteadOfThePanel()
    {
        var (shell, tools, _, _) = Create();
        using var _ = tools;

        var open = tools.Open("demo.ui/broken");

        Assert.Contains("panel bug", Assert.IsType<TextBlock>(open.Content).Text);
        Assert.Contains("panel bug", shell.StatusMessage);
        Assert.True(shell.StatusIsError);
    }

    [AvaloniaFact]
    public async Task MenuCommands_ShowInformation_AndReportFailures()
    {
        var (shell, tools, _, _) = Create();
        using var _ = tools;

        await tools.RunAsync(tools.Commands.Single(c => c.Definition.Id == "say"));
        Assert.Equal("hello", shell.StatusMessage);
        Assert.False(shell.StatusIsError);
        Assert.Contains(shell.World.Diagnostics.Entries, e => e.Message == "hello");

        await tools.RunAsync(tools.Commands.Single(c => c.Definition.Id == "fail"));
        Assert.Equal("Fail failed: command bug", shell.StatusMessage);
        Assert.True(shell.StatusIsError);
    }

    [AvaloniaFact]
    public void MainWindow_ShowsOpenPanelsAsTabs()
    {
        var (shell, _, _, catalog) = Create();
        var environment = new WorldEnvironment(shell.Dispatcher, catalog);
        using var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        var document = TestApp.CreateDocument(shell, scripting, environment);
        var window = new MainWindow(shell, scripting, environment.CreateRenderers(), document, environment);
        window.Show();
        var tabs = window.Frame.LeftPane.GetLogicalDescendants().OfType<TabControl>().Single();
        Assert.Equal(3, tabs.ItemCount); // the explorer, the Tools panel and the files

        window.Tools.Open("demo.ui/probe");
        Assert.Equal(4, tabs.ItemCount);
        Assert.IsType<ProbePanel>(((TabItem)tabs.SelectedItem!).Content);

        window.Tools.Close("demo.ui/probe");
        Assert.Equal(3, tabs.ItemCount);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public async Task SqlToolsExtension_LoadsFromItsFolder_WithItsPanelAndCommand()
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "sqltools", Guid.NewGuid().ToString("N"));
        ExtensionSource Load(string project, string id)
        {
            var folder = TestApp.InstallExtension(Path.Combine("extensions", project), root, id);
            var manifest = ExtensionManifest.Load(folder);
            var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
            return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
        }
        var catalog = ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source,
            Load("ObjectWorld.Extensions.Postgres", "objectworld.postgres"),
            Load("ObjectWorld.Extensions.SqlTools", "objectworld.sqltools"),
        ]);
        Assert.All(catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        var environment = new WorldEnvironment(new ManualDispatcher(), catalog);
        var shell = new ShellViewModel(() => environment.CreateWorld());
        using var tools = HostToolsViewModel.FromCatalog(shell, catalog);
        Assert.Equal(RibbonGroups.Connections, RibbonGroups.For(shell.World.Types.Get("pg.connection")));
        Assert.Equal(RibbonGroups.Queries, RibbonGroups.For(shell.World.Types.Get("pg.query")));

        Assert.Equal(["objectworld.sqltools/test-connections", "objectworld.sqltools/new-data-page"], tools.Commands.Select(c => c.Id));
        Assert.True(tools.Commands[1].Definition.IsWorldCommand); // with the world's commands, not under Tools
        var test = tools.Commands[0];
        await tools.RunAsync(test);
        Assert.Equal("This world has no SQL connections.", shell.StatusMessage);

        var panel = tools.Open(Assert.Single(tools.Panels).Id);
        Assert.Equal("SchemaBrowserView", panel.Content.GetType().Name);
        var connection = shell.World.Create("pg.connection", "Orders DB");
        shell.SelectedId = connection.Id;
        var combo = panel.Content.GetLogicalDescendants().OfType<ComboBox>().Single();
        Assert.Equal("Orders DB", combo.SelectedItem?.ToString());
    }
}
