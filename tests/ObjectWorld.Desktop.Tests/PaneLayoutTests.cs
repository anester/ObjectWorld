using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 1 §3: resizable, collapsible, scrolling, remembered panes.</summary>
public sealed class PaneLayoutTests : IDisposable
{
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), "objectworld-tests", "panes", Guid.NewGuid().ToString("N"), "settings.json");

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(_settingsPath)!, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    /// <summary>A type with far more properties than fit in a short window.</summary>
    private sealed class TallExtension : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) =>
            builder.AddType(new ObjectTypeDefinition("demo.tall", "Tall", isVisual: false, isUserCreatable: true, ContainmentKind.None,
                [.. Enumerable.Range(1, 40).Select(i => new PropertyDefinition($"setting{i}", ValueKind.String, WorldValue.Of("")))]));
    }

    private sealed record Setup(ShellViewModel Shell, MainWindow Window, UserSettingsStore Settings);

    private Setup Create(double width = 1400, double height = 900)
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("demo", new TallExtension())]);
        var environment = new WorldEnvironment(new ManualDispatcher(), catalog);
        var shell = new ShellViewModel(() => environment.CreateWorld());
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        var document = new DocumentViewModel(shell, scripting, environment.CreateFileStore(), new FakeDialogs(),
            new DocumentOptions { RecoveryDirectory = Path.Combine(Path.GetTempPath(), "objectworld-tests", "recovery") }, environment: environment);
        var settings = new UserSettingsStore(_settingsPath, RibbonViewModel.DefaultFavorites);
        var window = new MainWindow(shell, scripting, environment.CreateRenderers(), document, environment, settings: settings) { Width = width, Height = height };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return new Setup(shell, window, settings);
    }

    [AvaloniaFact]
    public void Defaults_SidePanesOpen_DeveloperToolsHidden()
    {
        var s = Create();
        var frame = s.Window.Frame;

        Assert.True(frame.LeftPane.IsVisible);
        Assert.True(frame.InspectorPane.IsVisible);
        Assert.False(frame.DeveloperPane.IsVisible);
        Assert.Equal((280.0, 340.0, 0.0), frame.Sizes);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void EveryPane_Collapses_AndComesBack()
    {
        var s = Create();
        var frame = s.Window.Frame;
        var panes = s.Window.Panes;

        panes.ToggleLeft();
        panes.ToggleInspector();
        Assert.False(frame.LeftPane.IsVisible);
        Assert.True(frame.LeftStrip.IsVisible); // a thin strip reopens it
        Assert.False(frame.InspectorPane.IsVisible);
        Assert.Equal((PaneFrame.StripWidth, PaneFrame.StripWidth), (frame.Sizes.Left, frame.Sizes.Inspector));

        ((Button)frame.LeftStrip).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(frame.LeftPane.IsVisible);
        Assert.Equal(280, frame.Sizes.Left); // the width it had before

        panes.ToggleDeveloper();
        Assert.True(frame.DeveloperPane.IsVisible);
        Assert.Equal(240, frame.Sizes.Developer);
        panes.ToggleDeveloper();
        Assert.False(frame.DeveloperPane.IsVisible);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void DraggingBelowTheMinimum_Collapses_AndKeepsTheLastGoodSize()
    {
        var s = Create();
        var panes = s.Window.Panes;

        panes.ResizeInspector(420);
        Assert.Equal(420, s.Window.Frame.Sizes.Inspector);
        panes.ResizeInspector(60);
        Assert.True(panes.InspectorCollapsed);
        panes.ToggleInspector();
        Assert.Equal(420, s.Window.Frame.Sizes.Inspector);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Layout_IsRememberedAcrossRestarts()
    {
        var first = Create();
        first.Window.Panes.ResizeLeft(333);
        first.Window.Panes.ToggleInspector();
        first.Window.Panes.ShowDeveloper(DeveloperTab.Workspace);
        first.Window.CloseAndFlush();

        var reopened = new UserSettingsStore(_settingsPath, RibbonViewModel.DefaultFavorites).Layout;
        Assert.Equal(333, reopened.LeftWidth);
        Assert.True(reopened.InspectorCollapsed);
        Assert.False(reopened.DeveloperCollapsed);
        Assert.Equal(1400, reopened.WindowWidth);

        var second = Create();
        Assert.Equal(333, second.Window.Frame.Sizes.Left);
        Assert.False(second.Window.Frame.InspectorPane.IsVisible);
        Assert.True(second.Window.Frame.DeveloperPane.IsVisible);
        second.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void ASmallWindow_ShrinksSavedPanes_SoTheCanvasStillFits()
    {
        new UserSettingsStore(_settingsPath, []).SetLayout(new ShellLayout { LeftWidth = 600, InspectorWidth = 600 });
        var s = Create(width: 900);

        var (left, inspector, _) = s.Window.Frame.Sizes;
        Assert.True(left + inspector <= 900 - 240 + 1, $"{left} + {inspector}");
        Assert.True(left >= PaneLayoutViewModel.MinSideWidth && inspector >= PaneLayoutViewModel.MinSideWidth);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Inspector_Scrolls_WhenPropertiesRunPastTheBottom()
    {
        var s = Create(height: 500);
        var tall = s.Shell.World.Create("demo.tall", "Tall");
        s.Shell.SelectedId = tall.Id;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        s.Window.UpdateLayout();

        var inspector = s.Window.GetLogicalDescendants().OfType<InspectorView>().Single();
        // The inspector is bounded by its pane (inside the window), and its content is taller: it scrolls.
        var content = (Control)inspector.Content!;
        Assert.True(inspector.Bounds.Height > 0 && inspector.Bounds.Bottom <= s.Window.Frame.InspectorPane.Bounds.Height + 1, $"inspector {inspector.Bounds}");
        Assert.True(content.Bounds.Height > inspector.Bounds.Height, $"content {content.Bounds.Height}, inspector {inspector.Bounds.Height}");
        Assert.Equal(Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, inspector.VerticalScrollBarVisibility);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void NewProblems_ShowABadge_ThatOpensDiagnostics()
    {
        var s = Create();
        var panes = s.Window.Panes;

        s.Shell.World.Diagnostics.Log(DiagnosticSeverity.Info, "test", "fine");
        s.Shell.World.Diagnostics.Log(DiagnosticSeverity.Warning, "test", "careful");
        s.Shell.World.Diagnostics.Log(DiagnosticSeverity.Error, "test", "broken");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, panes.UnseenProblems); // warnings and errors only

        panes.ShowDeveloper(DeveloperTab.Diagnostics);
        Assert.Equal(0, panes.UnseenProblems);
        Assert.True(s.Window.Frame.DeveloperPane.IsVisible);
        var tabs = s.Window.Frame.DeveloperPane.GetLogicalDescendants().OfType<TabControl>().First();
        Assert.Equal("Diagnostics", ((TextBlock)((TabItem)tabs.SelectedItem!).Header!).Text);

        s.Shell.World.Diagnostics.Log(DiagnosticSeverity.Warning, "test", "seen right away");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, panes.UnseenProblems); // Diagnostics is showing
        s.Window.CloseAndFlush();
    }
}
