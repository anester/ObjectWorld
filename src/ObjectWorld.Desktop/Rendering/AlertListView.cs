using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>The world's current alerts (Spec 17 §6); clicking one raises <c>AlertSelected</c>.</summary>
public sealed class AlertListView : ObjectView
{
    private readonly ListBox _list;
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, Margin = new(8, 4) };
    private readonly TextBlock _empty = new() { Text = "No alerts.", Foreground = Brushes.Gray, Margin = new(8, 4), IsHitTestVisible = false };
    private readonly DockPanel _content;
    private readonly AlertCenter _alerts;
    private int _pending;

    public AlertListView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _alerts = context.World.Alerts;
        _list = new ListBox { ItemTemplate = new FuncDataTemplate<Alert>((alert, _) => Row(alert)), Padding = new(0) };
        AutomationProperties.SetName(_list, "Alerts");
        // Tapped, so clicking the same alert again runs its behavior again; Enter for the keyboard.
        _list.Tapped += (_, _) => Select(_list.SelectedItem as Alert);
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
                Select(_list.SelectedItem as Alert);
        };
        DockPanel.SetDock(_title, Dock.Top);
        _content = new DockPanel { Children = { _title, new Grid { Children = { _list, _empty } } } };
        SetContent(new Border { Background = Brushes.White, BorderBrush = Brushes.Silver, BorderThickness = new(1), Child = _content });
        _alerts.Changed += OnAlertsChanged;
    }

    protected override Control InteractiveContent => _content;

    /// <summary>The alerts listed now.</summary>
    public IReadOnlyList<Alert> Shown => (IReadOnlyList<Alert>?)_list.ItemsSource ?? [];

    protected override void Update(ObjectSnapshot snapshot)
    {
        _title.Text = snapshot.GetProperty("title").AsString();
        _title.IsVisible = _title.Text.Length > 0;
        Refresh();
    }

    // Any thread; many changes at once make one refresh.
    private void OnAlertsChanged()
    {
        if (Interlocked.Exchange(ref _pending, 1) == 0)
            Dispatcher.UIThread.Post(() =>
            {
                Interlocked.Exchange(ref _pending, 0);
                if (!IsDisposed)
                    Refresh();
            });
    }

    private void Refresh()
    {
        var all = _alerts.All;
        var selected = (_list.SelectedItem as Alert)?.Key;
        _list.ItemsSource = all;
        _list.SelectedItem = all.FirstOrDefault(a => a.Key == selected);
        _empty.IsVisible = all.Count == 0;
    }

    public void Select(Alert? alert)
    {
        if (alert is null || Context.Mode != CanvasMode.Interact)
            return;
        Context.RaiseObjectEvent(Id, SlotNames.AlertSelected, WorldValue.Map(
        [
            new("key", WorldValue.Of(alert.Key)),
            new("severity", WorldValue.Of(alert.Severity.ToString())),
            new("title", WorldValue.Of(alert.Title)),
            new("detail", WorldValue.Of(alert.Detail)),
            new("data", alert.Data ?? WorldValue.Null),
        ]));
    }

    public static IBrush SeverityBrush(AlertSeverity severity) => severity switch
    {
        AlertSeverity.Critical => Critical,
        AlertSeverity.Warning => Warning,
        _ => Info,
    };

    private static readonly IBrush Critical = new SolidColorBrush(Color.FromRgb(0xB0, 0x00, 0x20));
    private static readonly IBrush Warning = new SolidColorBrush(Color.FromRgb(0x9A, 0x55, 0x00));
    private static readonly IBrush Info = new SolidColorBrush(Color.FromRgb(0x2F, 0x60, 0xC0));

    private static Control Row(Alert? alert)
    {
        if (alert is null)
            return new TextBlock();
        var text = new StackPanel
        {
            Children =
            {
                // The severity is written out, so it doesn't rest on colour alone.
                new TextBlock { Text = $"{alert.Severity}: {alert.Title}", Foreground = SeverityBrush(alert.Severity), TextWrapping = TextWrapping.Wrap },
                new TextBlock
                {
                    Text = $"{alert.RaisedAt.ToLocalTime():HH:mm:ss}  {alert.Detail}",
                    Foreground = Brushes.Gray,
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            },
        };
        ToolTip.SetTip(text, alert.Detail.Length > 0 ? alert.Detail : null);
        AutomationProperties.SetName(text, $"{alert.Severity}: {alert.Title}");
        return text;
    }

    public override void Dispose()
    {
        _alerts.Changed -= OnAlertsChanged;
        base.Dispose();
    }
}
