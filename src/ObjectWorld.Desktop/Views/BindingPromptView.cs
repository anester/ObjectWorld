using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// The text box of the Bind… prompt with its suggestion list (Spec 22 §1). The list opens on <c>{</c>,
/// on <c>.</c> and on Ctrl+Space, narrows as you type, and Tab or Enter takes the highlighted entry.
/// </summary>
public sealed class BindingPromptView : UserControl
{
    private readonly Func<string, int, BindingSuggestions?> _suggest;
    private BindingSuggestions? _shown;
    private string _text;
    private bool _posted;

    public BindingPromptView(string initial, Func<string, int, BindingSuggestions?> suggest)
    {
        _suggest = suggest;
        _text = initial;
        Box = new TextBox { Text = initial, MinWidth = 360 };
        AutomationProperties.SetName(Box, "Binding");
        List = new ListBox { MaxHeight = 160, IsVisible = false, Focusable = false };
        AutomationProperties.SetName(List, "Suggestions");
        List.ItemTemplate = new FuncDataTemplate<BindingSuggestion>((item, _) => Entry(item), supportsRecycling: false);

        // Tunnelled, so Enter and Escape reach the list before the box and the dialog's buttons.
        Box.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Box.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty || e.Property == TextBox.CaretIndexProperty)
                Post();
        };
        Content = new StackPanel { Spacing = 2, Children = { Box, List } };
    }

    public TextBox Box { get; }
    public ListBox List { get; }

    public bool IsOpen => _shown is not null;

    private Button Entry(BindingSuggestion? item)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        grid.Children.Add(new TextBlock { Text = item?.Text });
        var kind = new TextBlock { Text = item?.Kind, Opacity = 0.6 };
        Grid.SetColumn(kind, 1);
        grid.Children.Add(kind);
        var button = new Button
        {
            Content = grid,
            Focusable = false,
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(button, $"{item?.Text}, {item?.Kind}");
        button.Click += (_, _) =>
        {
            if (item is not null)
                Accept(item);
        };
        return button;
    }

    // The caret moves after the text changes, so look once both have.
    private void Post()
    {
        if (_posted)
            return;
        _posted = true;
        Dispatcher.UIThread.Post(() =>
        {
            _posted = false;
            var text = Box.Text ?? "";
            var caret = Math.Clamp(Box.CaretIndex, 0, text.Length);
            // Text set as a whole (UI Automation, a screen reader) leaves the caret at the start; put it
            // where typing would have. Deleting at the start leaves what was the end of the old text.
            if (text != _text && caret == 0 && !_text.EndsWith(text, StringComparison.Ordinal))
                Box.CaretIndex = caret = text.Length;
            var typed = text != _text && caret > 0 && text[caret - 1] is '{' or '.';
            _text = text;
            if (typed || IsOpen)
                Open();
        });
    }

    private void Open()
    {
        var highlighted = (List.SelectedItem as BindingSuggestion)?.Text;
        var text = Box.Text ?? "";
        _shown = _suggest(text, Math.Clamp(Box.CaretIndex, 0, text.Length));
        if (_shown is null)
        {
            Close();
            return;
        }
        List.ItemsSource = _shown.Items;
        List.SelectedIndex = Math.Max(0, _shown.Items.ToList().FindIndex(i => i.Text == highlighted));
        List.IsVisible = true;
    }

    private void Close()
    {
        _shown = null;
        List.IsVisible = false;
        List.ItemsSource = null;
    }

    private void Accept(BindingSuggestion item)
    {
        if (_shown is not { } shown)
            return;
        var text = Box.Text ?? "";
        var caret = Math.Clamp(Box.CaretIndex, shown.Start, text.Length);
        _text = text[..shown.Start] + item.Insert + text[caret..];
        Close();
        Box.Text = _text;
        Box.CaretIndex = shown.Start + item.Insert.Length - item.CaretBack;
        Box.SelectionStart = Box.SelectionEnd = Box.CaretIndex;
        Box.Focus();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Open();
            e.Handled = true;
            return;
        }
        if (!IsOpen)
            return;
        switch (e.Key)
        {
            case Key.Down or Key.Up:
                var count = _shown!.Items.Count;
                List.SelectedIndex = (List.SelectedIndex + (e.Key == Key.Down ? 1 : count - 1)) % count;
                List.ScrollIntoView(List.SelectedIndex);
                break;
            case Key.Enter or Key.Tab when List.SelectedItem is BindingSuggestion item:
                Accept(item);
                break;
            case Key.Escape:
                Close();
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
