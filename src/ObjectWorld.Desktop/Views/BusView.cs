using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Desktop.Views;

/// <summary>The Bus tab (Spec 14 §5): queues on the left, the selected one's code, live subscribers, messages and Failed list on the right.</summary>
public sealed class BusView : Grid
{
    private readonly BusViewModel _bus;
    private readonly ListBox _queues = new() { MinWidth = 180 };
    private readonly StackPanel _unknown = new() { Spacing = 2 };
    private readonly StackPanel _details = new() { Spacing = 4, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBox _testMessage = new() { PlaceholderText = "Message: text, or JSON such as {\"id\": 1}", MinWidth = 220 };
    private readonly Button _send = new() { Content = "Send test message" };
    private readonly Button _purge = new() { Content = "Purge" };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private bool _syncing;

    public BusView(BusViewModel bus, IDialogService dialogs)
    {
        _bus = bus;
        ColumnDefinitions = new ColumnDefinitions("Auto,*");
        AutomationProperties.SetName(_queues, "Queues");
        AutomationProperties.SetName(_testMessage, "Test message");
        AutomationProperties.SetName(_send, "Send test message");
        AutomationProperties.SetName(_purge, "Purge queue");

        var refresh = new Button { Content = "Refresh" };
        AutomationProperties.SetName(refresh, "Refresh queues");
        refresh.Click += (_, _) => bus.Refresh();
        _queues.SelectionChanged += (_, _) =>
        {
            if (!_syncing && _queues.SelectedIndex is var i and >= 0 && i < bus.Queues.Count)
                bus.Selected = bus.Queues[i].Name;
        };
        _send.Click += (_, _) => bus.SendTest(_testMessage.Text ?? "");
        _purge.Click += async (_, _) =>
        {
            if (bus.SelectedRow is { } row && await dialogs.ConfirmAsync("Purge queue", $"Delete every stored message of '{row.Name}'?", "Purge"))
                bus.Purge();
        };

        var left = new DockPanel { Margin = new Thickness(0, 4) };
        DockPanel.SetDock(refresh, Dock.Top);
        DockPanel.SetDock(_unknown, Dock.Bottom);
        left.Children.Add(refresh);
        left.Children.Add(_unknown);
        left.Children.Add(_queues);
        SetColumn(left, 0);
        var scroll = new ScrollViewer { Content = _details, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        SetColumn(scroll, 1);
        Children.Add(left);
        Children.Add(scroll);

        bus.Changed += (_, _) => Rebuild();
        Rebuild();
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) };

    private ListBox UseList(string name, IReadOnlyList<BusCodeUse> uses)
    {
        var list = new ListBox { ItemsSource = uses.Select(u => u.Text).ToList(), MaxHeight = 110 };
        AutomationProperties.SetName(list, name);
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedIndex is var i and >= 0 && i < uses.Count)
                _bus.Open(uses[i]);
        };
        return list;
    }

    private void Rebuild()
    {
        _syncing = true;
        _queues.ItemsSource = _bus.Queues.Select(q => q.Text).ToList();
        _queues.SelectedIndex = _bus.SelectedRow is { } sel ? _bus.Queues.ToList().IndexOf(sel) : -1;
        _syncing = false;

        _unknown.Children.Clear();
        foreach (var name in _bus.UnknownNames)
        {
            var create = new Button { Content = $"Create queue '{name}'" };
            AutomationProperties.SetName(create, $"Create queue {name}");
            ToolTip.SetTip(create, "Code uses this queue name, but no Queue object has it.");
            create.Click += (_, _) => _bus.CreateQueue(name);
            _unknown.Children.Add(create);
        }

        _details.Children.Clear();
        if (_bus.SelectedRow is not { } row)
        {
            _details.Children.Add(new TextBlock { Text = _bus.Queues.Count == 0 ? "No queues yet. Add a Queue object to the world." : "Select a queue.", Margin = new Thickness(0, 8) });
            AddDynamic();
            return;
        }
        _details.Children.Add(new TextBlock { Text = $"{row.Name}: {row.Type} queue", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        _details.Children.Add(Heading("Publishers in code"));
        _details.Children.Add(UseList("Publishers", _bus.Publishers));
        _details.Children.Add(Heading("Subscribers in code"));
        _details.Children.Add(UseList("Subscribers", _bus.Subscribers));
        _details.Children.Add(Heading($"Live subscribers ({_bus.Live.Count})"));
        _details.Children.Add(new ListBox { ItemsSource = _bus.Live.ToList(), MaxHeight = 80 });
        if (_bus.LastSent.Length > 0)
            _details.Children.Add(new TextBlock { Text = "Last sent by " + _bus.LastSent });
        _details.Children.Add(Heading(row.Type == QueueTypes.Standard ? "Waiting messages" : "Recent messages"));
        var recent = new ListBox { ItemsSource = _bus.Recent.Select(m => $"#{m.Id} {m.Time.ToLocalTime():T} {Shorten(m.Data)}").ToList(), MaxHeight = 110 };
        AutomationProperties.SetName(recent, "Recent messages");
        _details.Children.Add(recent);
        if (row.Type == QueueTypes.Standard)
        {
            _details.Children.Add(Heading($"Failed ({_bus.Failed.Count})"));
            foreach (var message in _bus.Failed)
            {
                var retry = new Button { Content = "Retry" };
                var delete = new Button { Content = "Delete" };
                AutomationProperties.SetName(retry, $"Retry message {message.Id}");
                AutomationProperties.SetName(delete, $"Delete message {message.Id}");
                var captured = message;
                retry.Click += (_, _) => _bus.Retry(captured);
                delete.Click += (_, _) => _bus.DeleteFailed(captured);
                _details.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    Children = { retry, delete, new TextBlock { Text = $"#{message.Id} {Shorten(message.Data)}: {message.Error}", VerticalAlignment = VerticalAlignment.Center } },
                });
            }
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 6) };
        DetachFromParent(_testMessage);
        DetachFromParent(_send);
        DetachFromParent(_purge);
        actions.Children.Add(_testMessage);
        actions.Children.Add(_send);
        actions.Children.Add(_purge);
        _details.Children.Add(actions);
        _status.Text = _bus.Status;
        DetachFromParent(_status);
        _details.Children.Add(_status);
        AddDynamic();
    }

    private void AddDynamic()
    {
        if (_bus.Dynamic.Count == 0)
            return;
        _details.Children.Add(Heading("Queue decided at run time"));
        _details.Children.Add(UseList("Dynamic bus calls", _bus.Dynamic));
    }

    private static void DetachFromParent(Control control)
    {
        if (control.Parent is Panel panel)
            panel.Children.Remove(control);
    }

    private static string Shorten(string text) => text.Length <= 80 ? text : text[..80] + "…";
}
