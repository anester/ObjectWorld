using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>
/// An app's launcher (Spec 12 §5): the app's icon and title, like a minimized window's desktop icon.
/// A double-click (or Enter) in interact mode launches an instance.
/// </summary>
public sealed class AppLauncherView : ObjectView
{
    private const string NoApp = "No app";

    private readonly ContentControl _icon = new() { Width = 48, Height = 48, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _title = new()
    {
        TextWrapping = TextWrapping.Wrap,
        MaxLines = 2,
        TextAlignment = TextAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        FontSize = 12,
        Foreground = Brushes.Black,
    };
    private ObjectId? _app;

    public AppLauncherView(IRenderContext context, ObjectId id) : base(context, id)
    {
        Tile = new AppLauncherTile(this)
        {
            Spacing = 4,
            Background = Brushes.Transparent,
            Focusable = true,
            Children = { _icon, _title },
        };
        Tile.DoubleTapped += (_, e) =>
        {
            Launch();
            e.Handled = true;
        };
        Tile.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Launch())
                e.Handled = true;
        };
        SetContent(Tile);
        // The icon and title are the app's, so changes to the app show here.
        if (context is ShellViewModel shell)
            shell.WorldChanged += OnWorldChanged;
    }

    public AppLauncherTile Tile { get; }

    public string DisplayedTitle => _title.Text ?? "";

    protected override Control InteractiveContent => Tile;

    /// <summary>Launches the app. False in design mode, without an app, or when the launch is refused.</summary>
    public bool Launch() =>
        Context.Mode == CanvasMode.Interact && _app is { } app && Context is ShellViewModel { AppLauncher: { } launch } && launch(app);

    protected override void Update(ObjectSnapshot snapshot)
    {
        _app = snapshot.References.TryGetValue(BuiltInTypes.LaunchedAppSlot.Name, out var id) ? id : null;
        var app = _app is { } target ? Context.World.TryGetSnapshot(target) : null;
        var title = app is { TypeKey: TypeKeys.App } ? app.GetProperty(PropertyKeys.Title).AsString() : NoApp;
        var icon = app is { TypeKey: TypeKeys.App } ? app.GetProperty(PropertyKeys.Icon).AsString() : "";
        _title.Text = title;
        _icon.Content = Icons.Create(Icons.Has(icon) ? icon : "Apps", 48);
        AutomationProperties.SetName(Tile, title);
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.ObjectId == _app && change.Kind == WorldChangeKind.PropertiesChanged && !IsDisposed &&
            Context.World.TryGetSnapshot(Id) is { } snapshot)
            Apply(snapshot);
    }

    public override void Dispose()
    {
        if (Context is ShellViewModel shell)
            shell.WorldChanged -= OnWorldChanged;
        base.Dispose();
    }
}

/// <summary>The launcher's icon and title; an invokable button for UI Automation.</summary>
public sealed class AppLauncherTile(AppLauncherView launcher) : StackPanel
{
    public AppLauncherView Launcher { get; } = launcher;

    protected override AutomationPeer OnCreateAutomationPeer() => new AppLauncherAutomationPeer(this);
}

public sealed class AppLauncherAutomationPeer(AppLauncherTile owner) : ControlAutomationPeer(owner), IInvokeProvider
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

    protected override string? GetNameCore() => ((AppLauncherTile)Owner).Launcher.DisplayedTitle;

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;

    public void Invoke() => ((AppLauncherTile)Owner).Launcher.Launch();
}
