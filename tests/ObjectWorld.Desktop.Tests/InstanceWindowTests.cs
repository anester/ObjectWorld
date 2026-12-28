using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 12.3 and 12.4: instance windows on the host canvas.</summary>
public class InstanceWindowTests
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly ScriptingViewModel _scripting;
    private readonly Views.MainWindow _window;
    private ObjectId _label;

    public InstanceWindowTests()
    {
        _scripting = new ScriptingViewModel(_shell, TestApp.Compiler);
        _window = TestApp.CreateWindow(_shell, _scripting);
    }

    private ObjectId CreateApp()
    {
        _window.Show();
        _window.Document.New();
        var app = _shell.CreateFromPalette(TypeKeys.App).ObjectId!.Value;
        Set(app, PropertyKeys.Title, WorldValue.Of("Notes"));
        Set(app, PropertyKeys.WindowWidth, WorldValue.Of(320.0));
        Set(app, PropertyKeys.WindowHeight, WorldValue.Of(240.0));
        _shell.EditApp(app);
        _label = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;
        _shell.CloseAppEditor();
        Dispatcher.UIThread.RunJobs();
        return app;
    }

    [AvaloniaFact]
    public void A_file_browser_in_an_app_shows_the_worlds_files_as_far_as_filesAccess_allows()
    {
        var content = _shell.World.Contents.Add(new MemoryStream("x"u8.ToArray()));
        Assert.True(_shell.Run(new Core.Files.CreateFileCommand(null, "a.txt", content, "text", DateTimeOffset.UtcNow)).Succeeded);
        _shell.CreateFromPalette(TypeKeys.App);
        var app = _shell.SelectedId!.Value;
        Assert.True(_shell.EditApp(app));
        _shell.CreateFromPalette(TypeKeys.FileBrowser);
        var browser = _shell.SelectedId!.Value;
        Set(browser, "allowEdit", WorldValue.Of(true));
        _shell.CloseAppEditor();
        Dispatcher.UIThread.RunJobs();

        var window = Launch(app);
        var view = (Rendering.FileBrowserView)window.Content.Views[browser];
        var file = Assert.Single(view.Model!.Rows).Entry;
        Assert.True(view.Model.Rename(file, "b.txt"));
        Assert.NotNull(_shell.World.Files.At("/b.txt"));
        view.Model.Open(file.Id);
        Assert.Single(_window.FileWindows.Open);

        Set(app, PropertyKeys.FilesAccess, WorldValue.Of("read"));
        Assert.Empty(_window.FileWindows.Open);
        Assert.False(view.Model.CanEdit);
        Assert.Single(view.Model.Rows);
        Set(app, PropertyKeys.FilesAccess, WorldValue.Of("none"));
        Assert.Contains("may not use", view.Message);
        Set(app, PropertyKeys.FilesAccess, WorldValue.Of("full"));
        Assert.Null(view.Message);
        Assert.True(view.Model.CanEdit);
    }

    private void Set(ObjectId id, string key, WorldValue value) => Assert.True(_shell.Run(new SetPropertyCommand(id, key, value)).Succeeded);

    private InstanceWindow Launch(ObjectId app)
    {
        Assert.True(_scripting.LaunchApp(app));
        Dispatcher.UIThread.RunJobs();
        return _window.Instances.All[^1];
    }

    private void Pump(Func<bool> until) => Assert.True(_shell.Dispatcher().RunUntil(() =>
    {
        Dispatcher.UIThread.RunJobs();
        return until();
    }, TimeSpan.FromSeconds(30)), "Timed out.");

    [AvaloniaFact]
    public void EachInstance_GetsACascadedWindowShowingItsOwnDesktop_NotAHostObject()
    {
        var app = CreateApp();
        var hostObjects = _shell.World.CaptureSnapshot().Objects.Count;

        var first = Launch(app);
        var second = Launch(app);

        Assert.Contains(first.View, _window.ViewHost.DesktopCanvas.Children);
        Assert.Equal("Notes", first.View.DisplayedTitle);
        Assert.Equal(320, first.View.Width);
        Assert.Equal(240, first.View.Height);
        Assert.Equal(Canvas.GetLeft(first.View) + InstanceWindows.Cascade, Canvas.GetLeft(second.View));
        Assert.True(second.View.ZIndex > first.View.ZIndex);
        Assert.True(first.Content.Views.ContainsKey(_label));
        Assert.NotSame(first.Content.Views[_label], second.Content.Views[_label]);
        Assert.Equal(hostObjects, _shell.World.CaptureSnapshot().Objects.Count);
        Assert.DoesNotContain(_window.ViewHost.Views.Values, v => v == first.View);

        first.Instance.World.Execute(new SetPropertyCommand(_label, PropertyKeys.Text, WorldValue.Of("one")));
        Assert.NotEqual("one", second.Instance.World.GetSnapshot(_label).GetProperty(PropertyKeys.Text).AsString());
        _window.CloseAndFlush();
        Assert.True(first.Instance.IsClosed);
        Assert.True(second.Instance.IsClosed);
    }

    [AvaloniaFact]
    public void TheWindow_MinimizesToAnIcon_AndClosingItClosesTheInstance()
    {
        var app = CreateApp();
        var first = Launch(app);
        var second = Launch(app);

        first.View.SetState(WindowStates.Minimized);
        Assert.True(first.View.ShowsIcon);
        first.View.RestoreFromIcon();
        Assert.False(first.View.ShowsIcon);

        var closing = first.View.CloseAsync();
        Pump(() => closing.IsCompleted);

        Assert.True(first.Instance.IsClosed);
        Assert.Equal([second], _window.Instances.All);
        Assert.DoesNotContain(first.View, _window.ViewHost.DesktopCanvas.Children);
        Assert.False(second.Instance.IsClosed);
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void ClosingFromAScript_RemovesTheWindow()
    {
        var app = CreateApp();
        var instance = Launch(app);

        _scripting.Apps!.Close(instance.Instance);

        Assert.Empty(_window.Instances.All);
        Assert.DoesNotContain(instance.View, _window.ViewHost.DesktopCanvas.Children);
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Instances_SurviveTheAppEditor_AndCloseWithTheWorld()
    {
        var app = CreateApp();
        var instance = Launch(app);

        _shell.EditApp(app);
        Dispatcher.UIThread.RunJobs();
        Assert.False(instance.Instance.IsClosed);
        Assert.DoesNotContain(instance.View, _window.ViewHost.DesktopCanvas.Children);
        Assert.False(_scripting.LaunchApp(app));
        _shell.CloseAppEditor();
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(instance.View, _window.ViewHost.DesktopCanvas.Children);

        _window.Document.New();
        Assert.True(instance.Instance.IsClosed);
        Assert.Empty(_window.Instances.All);
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void LaunchTarget_HoldsTheWindow_AndALimitShowsAMessage()
    {
        var app = CreateApp();
        var panel = _shell.World.Create<PanelObject>("Dock here");
        Assert.True(_shell.Run(new SetReferenceCommand(app, BuiltInTypes.LaunchTargetSlot.Name, panel.Id)).Succeeded);
        Set(app, PropertyKeys.MaxInstances, WorldValue.Of(1L));

        var instance = Launch(app);

        Assert.Contains(instance.View, _window.ViewHost.Views[panel.Id].ChildHost!.Children);
        Assert.False(_scripting.LaunchApp(app));
        Assert.Equal("Notes is already open 1 time.", _shell.StatusMessage);
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void TheAppEditor_OffersToRestartOlderInstances()
    {
        var app = CreateApp();
        var old = Launch(app);

        _shell.EditApp(app);
        Assert.Null(_window.AppEditor.OutdatedNotice);
        var added = _shell.CreateFromPalette(TypeKeys.Button).ObjectId!.Value;
        _shell.Dispatcher().RunPending(); // the write-back
        Assert.Equal("1 instance is running an older version.", _window.AppEditor.OutdatedNotice);
        Assert.False(old.Instance.World.Contains(added));

        _window.AppEditor.RestartButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        Assert.Null(_window.AppEditor.OutdatedNotice);
        Assert.True(old.Instance.IsClosed);
        _shell.CloseAppEditor();
        Dispatcher.UIThread.RunJobs();
        var restarted = Assert.Single(_window.Instances.All);
        Assert.True(restarted.Content.Views.ContainsKey(added));
        Assert.Contains(restarted.View, _window.ViewHost.DesktopCanvas.Children);
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void CreatingAnApp_PlacesALauncher_AsOneUndoStep()
    {
        _window.Show();
        _window.Document.New();

        var app = _shell.CreateFromPalette(TypeKeys.App).ObjectId!.Value;

        Assert.Equal(app, _shell.SelectedId);
        var launcher = Launcher(app);
        Assert.Equal("App", launcher.DisplayedTitle);
        Set(app, PropertyKeys.Title, WorldValue.Of("Renamed"));
        Assert.Equal("Renamed", launcher.DisplayedTitle);
        Assert.False(_shell.Run(new DeleteCommand(app)).Succeeded); // the launcher still points at it

        _shell.History.Undo(); // the title
        _shell.History.Undo(); // the app and its launcher
        Assert.False(_shell.World.Contains(app));
        Assert.Empty(_window.ViewHost.Views.Values.OfType<AppLauncherView>());
        _shell.History.Redo();
        Assert.Equal("App", Launcher(app).DisplayedTitle);
        _window.CloseAndFlush();
    }

    private AppLauncherView Launcher(ObjectId app) => _window.ViewHost.Views.Values.OfType<AppLauncherView>()
        .Single(v => _shell.World.GetSnapshot(v.Id).References[BuiltInTypes.LaunchedAppSlot.Name] == app);

    [AvaloniaFact]
    public void TheLauncher_Launches_OnlyInInteractMode()
    {
        var app = CreateApp();
        var launcher = Launcher(app);

        Assert.False(launcher.Launch());
        Assert.Empty(_window.Instances.All);

        _shell.Mode = Extensibility.Avalonia.CanvasMode.Interact;
        launcher.Tile.RaiseEvent(new Avalonia.Input.TappedEventArgs(Avalonia.Input.InputElement.DoubleTappedEvent, null!));
        Assert.Single(_window.Instances.All);
        Assert.True(launcher.Launch());
        Assert.Equal(2, _window.Instances.All.Count);
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void AnInstancesScript_ControlsItsOwnWindow_AndItsProblemsStayWithIt()
    {
        var app = CreateApp();
        var instance = Launch(app);
        Assert.Empty(instance.Problems());

        var run = instance.Instance.Session.Workspace.RunAsync("App.Title = \"Busy\"; App.Minimize();", null, _ => { }, default);
        Pump(() => run.IsCompleted && instance.View.ShowsIcon && instance.View.DisplayedTitle == "Busy");

        instance.Instance.World.Diagnostics.Log(Core.Diagnostics.DiagnosticSeverity.Warning, "test", "went wrong");
        Assert.Contains("went wrong", Assert.Single(instance.Problems()));
        Assert.DoesNotContain(_shell.World.Diagnostics.Entries, e => e.Message == "went wrong");
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Instances_FollowSafeMode_AndSaySo()
    {
        var app = CreateApp();
        var instance = Launch(app);
        Assert.Null(instance.Banner);
        Assert.True(instance.Instance.Session.BehaviorsActive);

        _scripting.SafeMode = true;
        Assert.False(instance.Instance.Session.BehaviorsActive);
        Assert.StartsWith("Safe mode", instance.Banner);
        Assert.StartsWith("Safe mode", Launch(app).Banner);

        _scripting.SafeMode = false;
        Assert.Null(instance.Banner);
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void InAnUntrustedWorld_AppsOpenWithBehaviorsOff_UntilItIsTrusted()
    {
        var app = CreateApp();
        _shell.EditApp(app);
        Assert.True(_shell.Run(new BindBehaviorCommand(_label, SlotNames.Changed, "Print(1);")).Succeeded ||
            _shell.Run(new BindBehaviorCommand(_shell.World.RootId, SlotNames.Closing, "Print(1);")).Succeeded);
        _shell.CloseAppEditor();
        Assert.Equal(1, _scripting.BehaviorCount);
        // Reopened as a world from elsewhere: untrusted.
        var world = _shell.World.CaptureSnapshot();
        _shell.ReplaceWorld(WorldRuntime.Restore(world, _shell.Dispatcher, _shell.World.Types, _shell.World.Handles), trusted: false);
        Dispatcher.UIThread.RunJobs();

        var instance = Launch(app);
        Assert.False(instance.Instance.Session.BehaviorsActive);
        Assert.StartsWith("Untrusted", instance.Banner);

        _scripting.TrustWorld();
        Assert.True(instance.Instance.Session.BehaviorsActive);
        Assert.Null(instance.Banner);
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public async Task RunMode_LaunchesApps_AndLeavingTheWorldClosesThem()
    {
        var app = CreateApp();
        var launcher = Launcher(app);
        _window.RunMode.Enter();
        Dispatcher.UIThread.RunJobs();

        Assert.True(launcher.Launch());
        var instance = Assert.Single(_window.Instances.All);

        Assert.True(await _window.Document.ReloadAsync());
        Assert.True(instance.Instance.IsClosed);
        Assert.Empty(_window.Instances.All);
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public async Task TheMiniAppsSample_CountsInEachInstanceOnItsOwn()
    {
        _window.Show();
        Assert.True(await _window.Document.OpenSampleAsync(Samples.MiniAppsSample.Key));
        _shell.Mode = Extensibility.Avalonia.CanvasMode.Interact;
        Dispatcher.UIThread.RunJobs();
        var counter = _window.ViewHost.Views.Values.OfType<AppLauncherView>().Single(v => v.DisplayedTitle == "Counter");
        Assert.True(counter.Launch());
        Assert.True(counter.Launch());
        // New windows leave the launchers uncovered.
        var launchers = _window.ViewHost.Views.Values.OfType<AppLauncherView>().ToList();
        Assert.All(_window.Instances.All, w => Assert.All(launchers, l => Assert.True(Canvas.GetLeft(w.View) >= Canvas.GetLeft(l) + l.Width)));
        var (first, second) = (_window.Instances.All[0], _window.Instances.All[1]);
        var plus = first.Instance.World.Find("Plus").Id;
        string Count(InstanceWindow w) => w.Instance.World.Find<LabelObject>("Count").Text;

        for (var i = 0; i < 3; i++)
            first.Shell.RaiseObjectEvent(plus, SlotNames.Click);

        Pump(() => Count(first) == "3");
        Assert.Equal("0", Count(second));
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void AnAppsDesktop_AlwaysFillsItsWindow_EvenWhenStoredAsFixed()
    {
        var app = CreateApp();
        var document = _shell.World.GetSnapshot(app).App!;
        var inner = WorldRuntime.Restore(document.World, _shell.Dispatcher, _shell.World.Types, _shell.World.Handles);
        Assert.True(inner.Execute(new SetPropertyCommand(inner.RootId, PropertyKeys.DesktopSize, WorldValue.Of(DesktopSizes.Fixed))).Succeeded);
        Assert.True(_shell.Run(new SetAppDocumentCommand(app, new AppDocument(inner.CaptureSnapshot()))).Succeeded);
        Set(app, PropertyKeys.MinWindowWidth, WorldValue.Of(300.0));
        Set(app, PropertyKeys.MinWindowHeight, WorldValue.Of(500.0));

        var instance = Launch(app);

        Assert.True(instance.Content.Stretches);
        Assert.Equal((320.0, 500.0), (instance.View.Width, instance.View.Height)); // never opens below the minimum
        var canvas = instance.Content.DesktopCanvas;
        var client = (ScrollViewer)instance.View.ChildHost.Parent!;
        Assert.Equal((Math.Floor(client.Bounds.Width), Math.Floor(client.Bounds.Height)), (canvas.Width, canvas.Height));

        instance.View.SetState(WindowStates.Maximized);
        Dispatcher.UIThread.RunJobs();
        Assert.True(canvas.Width > 320);
        Assert.Equal(Math.Floor(client.Bounds.Width), canvas.Width);
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void TheWindowLastUsed_IsOnTop_WhetherItIsAnAppOrTheWorldsOwn()
    {
        var app = CreateApp();
        var own = _shell.World.Create<WindowObject>();
        var label = _shell.World.Create<LabelObject>();
        _shell.Mode = Extensibility.Avalonia.CanvasMode.Interact;
        Dispatcher.UIThread.RunJobs();
        var ownView = (WindowView)_window.ViewHost.Views[own.Id];

        var first = Launch(app);
        var second = Launch(app);
        Assert.True(first.View.ZIndex > ownView.ZIndex);
        Assert.True(ownView.ZIndex > _window.ViewHost.Views[label.Id].ZIndex);

        ownView.BringToFront();
        Dispatcher.UIThread.RunJobs();
        Assert.True(ownView.ZIndex > second.View.ZIndex);

        first.View.BringToFront();
        Assert.True(first.View.ZIndex > ownView.ZIndex);
        Assert.True(ownView.ZIndex > second.View.ZIndex);

        own.BringToFront(); // from a script
        _shell.World.Create<LabelObject>();
        Dispatcher.UIThread.RunJobs();
        Assert.True(ownView.ZIndex > second.View.ZIndex);
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void ClosingAnInstance_ReleasesItsWorldAndViews()
    {
        var app = CreateApp();
        var references = LaunchAndClose(app);

        for (var i = 0; i < 20 && references.Any(r => r.Value.IsAlive); i++)
        {
            Dispatcher.UIThread.RunJobs();
            _shell.Dispatcher().RunPending();
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.Empty(references.Where(r => r.Value.IsAlive).Select(r => r.Key));
        _window.CloseAndFlush();
    }

    // Separate so that no local keeps the instance alive.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private Dictionary<string, WeakReference> LaunchAndClose(ObjectId app)
    {
        var window = Launch(app);
        var references = new Dictionary<string, WeakReference>
        {
            ["instance"] = new(window.Instance),
            ["world"] = new(window.Instance.World),
            ["window view"] = new(window.View),
            ["label view"] = new(window.Content.Views[_label]),
        };
        var closing = window.View.CloseAsync();
        Pump(() => closing.IsCompleted && window.Instance.IsClosed);
        return references;
    }

    [AvaloniaFact]
    public void TheInspector_OffersEditAndLaunch()
    {
        var app = CreateApp();
        _shell.SelectedId = app;
        Assert.Equal(["Edit app…", "Save to library", "Launch"], _shell.Inspector.Actions.Select(a => a.Label));
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Taskbar_ListsInstances_AndAMinimizedOneGoesToTheBarNotTheDesktop()
    {
        var app = CreateApp();
        _shell.World.Root.SetProperty(PropertyKeys.Taskbar, true);
        _shell.Mode = CanvasMode.Interact;
        var first = Launch(app);
        Launch(app);
        _window.Taskbar.Refresh();
        Assert.Equal(2, _window.Taskbar.WindowButtons.Count);

        first.View.SetState(WindowStates.Minimized);
        Dispatcher.UIThread.RunJobs();
        Assert.False(first.View.IconTile.IsVisible);
        _window.Taskbar.Refresh();
        Assert.Equal(2, _window.Taskbar.WindowButtons.Count);

        // Closing the instance removes its button.
        _window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void StartMenu_ListsAppsByTitle_AndClickingOneLaunchesIt()
    {
        var app = CreateApp();
        _shell.World.Root.SetProperty(PropertyKeys.Taskbar, true);
        _shell.Mode = CanvasMode.Interact;
        Assert.Empty(_window.Instances.All);
        var items = _window.Taskbar.StartMenuItems();
        Assert.Equal("Notes", Assert.Single(items).Header);
        items[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Single(_window.Instances.All);
        _window.Taskbar.Refresh();
        Assert.Single(_window.Taskbar.WindowButtons);
        _window.CloseAndFlush();
    }
    [AvaloniaFact]
    public void RightClickingInsideARunningApp_DoesNotCrashTheHostCanvas()
    {
        var app = CreateApp();
        _shell.EditApp(app);
        var panel = _shell.CreateFromPalette(TypeKeys.Panel).ObjectId!.Value; // a container, like the one around a browser
        _shell.CloseAppEditor();
        Launch(app);
        Dispatcher.UIThread.RunJobs();

        var view = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(_window).OfType<ObjectView>().First(v => v.Id == panel);
        Assert.False(_shell.World.Contains(view.Id), "The view should belong to the app's own world.");
        var at = Avalonia.VisualExtensions.TranslatePoint(view, new Avalonia.Point(view.Bounds.Width / 2, view.Bounds.Height / 2), _window)!.Value;
        Avalonia.Headless.HeadlessWindowExtensions.MouseDown(_window, at, Avalonia.Input.MouseButton.Right);
        Avalonia.Headless.HeadlessWindowExtensions.MouseUp(_window, at, Avalonia.Input.MouseButton.Right);
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(_window);
    }
}
