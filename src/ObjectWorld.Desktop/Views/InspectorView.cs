using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// Renders <see cref="InspectorViewModel"/>. Editors commit on Enter or focus loss and revert on Escape;
/// rejected values show an inline error while the runtime keeps its old value.
/// </summary>
public sealed class InspectorView : ScrollViewer
{
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));

    private readonly InspectorViewModel _inspector;
    private readonly StackPanel _root = new() { Spacing = 4 };
    private readonly TextBlock _identity = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _links = new() { Spacing = 2 };
    private readonly StackPanel _behaviors = new() { Spacing = 2 };

    public InspectorView(InspectorViewModel inspector)
    {
        _inspector = inspector;
        Content = _root;
        inspector.RowsReplaced += (_, _) => Build();
        inspector.PropertyChanged += (_, _) => RefreshDynamic();
        Build();
    }

    private void Build()
    {
        _root.Children.Clear();
        _root.Children.Add(Heading("Inspector"));
        if (!_inspector.HasSelection)
        {
            _root.Children.Add(new TextBlock { Text = "Nothing selected.", Foreground = Brushes.Gray });
            return;
        }

        _root.Children.Add(_identity);
        _root.Children.Add(Editor(_inspector.NameRow!));
        _root.Children.Add(Heading("Properties"));
        foreach (var row in _inspector.Properties)
            _root.Children.Add(Editor(row));
        _root.Children.Add(Heading("Links"));
        _root.Children.Add(_links);
        _root.Children.Add(Heading("Behaviors"));
        _root.Children.Add(_behaviors);
        RefreshDynamic();
    }

    private void RefreshDynamic()
    {
        if (!_inspector.HasSelection)
            return;

        _identity.Text = $"Type: {_inspector.TypeKey}\nID: {_inspector.Id}\nRevision: {_inspector.Revision}";

        _links.Children.Clear();
        if (_inspector.Parent is { } parent)
            _links.Children.Add(Link(parent));
        foreach (var reference in _inspector.References)
            _links.Children.Add(Link(reference));
        if (_links.Children.Count == 0)
            _links.Children.Add(new TextBlock { Text = "none", Foreground = Brushes.Gray });

        _behaviors.Children.Clear();
        foreach (var behavior in _inspector.Behaviors)
            _behaviors.Children.Add(new TextBlock { Text = $"{behavior.Slot}: {behavior.Summary}", TextWrapping = TextWrapping.Wrap });
        if (_behaviors.Children.Count == 0)
            _behaviors.Children.Add(new TextBlock { Text = "none", Foreground = Brushes.Gray });
    }

    private static TextBlock Heading(string text) =>
        new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 2) };

    private static Control Link(LinkRow link)
    {
        var button = new Button
        {
            Content = $"{link.Label} → {link.Display}",
            Padding = new Thickness(4, 1),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        button.Click += (_, _) => link.Navigate();
        return button;
    }

    private static Control Editor(PropertyRow row)
    {
        var error = new TextBlock { Foreground = ErrorBrush, TextWrapping = TextWrapping.Wrap, FontSize = 12, IsVisible = false };
        Control input;

        if (row.Kind == ValueKind.Bool)
        {
            var check = new CheckBox { IsChecked = row.Value is BoolValue { Value: true } };
            check.IsCheckedChanged += (_, _) =>
            {
                row.Text = check.IsChecked == true ? "true" : "false";
                row.Commit();
            };
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PropertyRow.Value))
                    check.IsChecked = row.Value is BoolValue { Value: true };
            };
            input = check;
        }
        else
        {
            var text = new TextBox { Text = row.Text, IsReadOnly = !row.IsEditable };
            text.TextChanged += (_, _) => row.Text = text.Text ?? "";
            text.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    row.Commit();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    row.Revert();
                    e.Handled = true;
                }
            };
            text.LostFocus += (_, _) => row.Commit();
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PropertyRow.Text) && text.Text != row.Text)
                    text.Text = row.Text;
            };
            input = text;
        }

        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PropertyRow.Error))
            {
                error.Text = row.Error;
                error.IsVisible = row.Error is not null;
            }
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("90,*") };
        var label = new TextBlock { Text = row.Key, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(input, 1);
        grid.Children.Add(label);
        grid.Children.Add(input);
        return new StackPanel { Children = { grid, error } };
    }
}
