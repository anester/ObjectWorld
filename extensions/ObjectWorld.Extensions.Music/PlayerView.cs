using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;
using Keys = ObjectWorld.Extensions.Music.PlayerType.Keys;

namespace ObjectWorld.Extensions.Music;

/// <summary>Shows a Player of the world, and tells its runtime whether it may play: only in interact mode.</summary>
public sealed class PlayerView : ObjectView
{
    private readonly Border _frame;
    private readonly TextBlock _hidden = new()
    {
        Text = "Music player (its controls are off)",
        Opacity = 0.6,
        TextWrapping = TextWrapping.Wrap,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private PlayerRuntime? _runtime;
    private PlayerSettings _settings = new();
    private bool _showControls = true;

    public PlayerView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _frame = new Border { BorderBrush = Brushes.Silver, BorderThickness = new Thickness(1), Child = new Panel { Children = { Player, _hidden } } };
        Player.Changed += OnChanged;
        SetContent(_frame);
        Context.PropertyChanged += OnContextChanged;
        Connect();
        if (_runtime is null)
            Dispatcher.UIThread.Post(Connect); // a world that is just opening gets its runtimes after its views
    }

    protected override Control InteractiveContent => Player.Root;

    public PlayerControl Player { get; } = new();

    private void Connect()
    {
        if (IsDisposed || _runtime is not null || Context.World.IsClosed || !Context.World.Contains(Id) || Context.World.RuntimeProvider is null)
            return;
        try { _runtime = Context.World.GetRuntime<PlayerRuntime>(Id); }
        catch (WorldException) { return; } // it is in the diagnostics
        Player.Engine = _runtime.Engine;
        _runtime.Show(this, Context.Mode == CanvasMode.Interact);
    }

    private void OnContextChanged(object? sender, PropertyChangedEventArgs e)
    {
        Connect();
        if (e.PropertyName != nameof(IRenderContext.Mode))
            return;
        _runtime?.Show(this, Context.Mode == CanvasMode.Interact);
        ShowControls();
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        Connect();
        _settings = new PlayerSettings(snapshot.GetProperty(Keys.Volume).AsDouble(), snapshot.GetProperty(Keys.Muted).AsBool(), snapshot.GetProperty(Keys.Shuffle).AsBool(),
            snapshot.GetProperty(Keys.Repeat).AsString(), snapshot.GetProperty(Keys.ShowPlaylist).AsBool(), snapshot.GetProperty(Keys.Compact).AsBool());
        _showControls = snapshot.GetProperty(Keys.ShowControls).AsBool();
        Player.Apply(_settings, snapshot.GetProperty(Keys.LastError).AsString());
        ShowControls();
    }

    /// <summary>With the controls off there is only something to select in design mode.</summary>
    private void ShowControls()
    {
        Player.IsVisible = _showControls;
        _hidden.IsVisible = !_showControls;
        _frame.IsVisible = _showControls || Context.Mode == CanvasMode.Design;
    }

    private void OnChanged(PlayerSettings now)
    {
        var values = new Dictionary<string, WorldValue>();
        if (now.Volume != _settings.Volume)
            values[Keys.Volume] = WorldValue.Of(now.Volume);
        if (now.Muted != _settings.Muted)
            values[Keys.Muted] = WorldValue.Of(now.Muted);
        if (now.Shuffle != _settings.Shuffle)
            values[Keys.Shuffle] = WorldValue.Of(now.Shuffle);
        if (now.Repeat != _settings.Repeat)
            values[Keys.Repeat] = WorldValue.Of(now.Repeat);
        if (values.Count > 0)
            Context.Run(new SetPropertiesCommand(Id, values));
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;
        Context.PropertyChanged -= OnContextChanged;
        _runtime?.Hide(this);
        Player.Dispose();
        base.Dispose();
    }
}
