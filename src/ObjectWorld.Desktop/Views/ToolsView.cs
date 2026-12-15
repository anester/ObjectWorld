using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// The Tools panel (Spec 28 §1): a search box over a tree of every creatable type by category.
/// Double click or Enter creates the object, like the ribbon's commands. Rows are compact, as in the explorer.
/// </summary>
public sealed class ToolsView : DockPanel
{
    private readonly ToolsTreeViewModel _model;
    private readonly TreeView _tree;
    private readonly HashSet<string> _collapsed = new(StringComparer.Ordinal);

    public ToolsView(ToolsTreeViewModel model)
    {
        _model = model;
        var search = new TextBox { PlaceholderText = "Search tools", Margin = new Thickness(0, 0, 0, 6) };
        Avalonia.Automation.AutomationProperties.SetName(search, "Search tools");
        search.TextChanged += (_, _) => _model.SearchText = search.Text ?? "";
        search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Down)
            {
                _tree!.Focus();
                e.Handled = true;
            }
        };
        SetDock(search, Dock.Top);

        _tree = new TreeView();
        _tree.Styles.Add(new Style(x => x.OfType<TreeViewItem>())
        {
            Setters =
            {
                new Setter(MinHeightProperty, 20.0),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(2, 0)),
            },
        });
        _tree.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && SelectedCommand() is { } command)
            {
                _ = _model.Create(command);
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _tree.DoubleTapped += (_, _) =>
        {
            if (SelectedCommand() is { } command)
                _ = _model.Create(command);
        };
        _model.Categories.CollectionChanged += (_, _) => Build();
        Build();

        Children.Add(search);
        Children.Add(_tree);
    }

    public TreeView Tree => _tree;

    private ShellCommand? SelectedCommand() => (_tree.SelectedItem as TreeViewItem)?.Tag as ShellCommand;

    private void Build()
    {
        foreach (var old in _tree.Items.OfType<TreeViewItem>().Where(i => i.Tag is string))
        {
            if (old.IsExpanded)
                _collapsed.Remove((string)old.Tag!);
            else
                _collapsed.Add((string)old.Tag!);
        }
        _tree.Items.Clear();
        foreach (var category in _model.Categories)
        {
            var item = new TreeViewItem
            {
                Header = Row(category),
                IsExpanded = _model.IsSearching || !_collapsed.Contains(category.Label),
                Tag = category.Label,
            };
            foreach (var tool in _model.ToolsOf(category.Label))
            {
                var child = new TreeViewItem { Header = Row(tool), Tag = tool.Command };
                Avalonia.Automation.AutomationProperties.SetName(child, tool.Label);
                if (tool.Description is { } description)
                    ToolTip.SetTip(child, description);
                item.Items.Add(child);
            }
            Avalonia.Automation.AutomationProperties.SetName(item, category.Label);
            _tree.Items.Add(item);
        }
    }

    private static Control Row(ToolNode node)
    {
        var text = new TextBlock
        {
            Text = node.Label,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = node.IsCategory ? FontWeight.SemiBold : FontWeight.Normal,
        };
        Avalonia.Automation.AutomationProperties.SetName(text, node.Label);
        if (node.Icon is not { } icon)
            return text;
        var image = Icons.Create(icon, 14);
        image.Margin = new Thickness(0, 0, 4, 0);
        image.Foreground = Brushes.DimGray;
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { image, text } };
    }
}
