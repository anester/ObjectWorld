using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>The find and replace panel (Spec 37 §8). It doesn't block the grid; Ctrl+F and Ctrl+H show it, Escape in its text boxes hides it.</summary>
public sealed class SpreadsheetFindPanel : Border
{
    private readonly SheetGridControl _grid;
    private readonly Action<FoundCell> _jump;
    private readonly TextBox _find = new() { MinWidth = 180, PlaceholderText = "Find" };
    private readonly TextBox _replace = new() { MinWidth = 180, PlaceholderText = "Replace with" };
    private readonly CheckBox _case = new() { Content = "Match case" };
    private readonly CheckBox _whole = new() { Content = "Whole cell" };
    private readonly CheckBox _formulas = new() { Content = "In formulas" };
    private readonly CheckBox _workbook = new() { Content = "Whole workbook" };
    private readonly TextBlock _result = new() { Margin = new Thickness(8, 0) };
    private readonly ListBox _list = new() { MaxHeight = 120, IsVisible = false };
    private readonly StackPanel _replaceRow = new() { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4, IsVisible = false };
    private List<FoundCell> _found = [];

    public SpreadsheetFindPanel(SheetGridControl grid, Action<FoundCell> jump)
    {
        _grid = grid;
        _jump = jump;
        IsVisible = false;
        Padding = new Thickness(4);
        BorderThickness = new Thickness(0, 0, 0, 1);
        BorderBrush = Avalonia.Media.Brushes.LightGray;
        AutomationProperties.SetName(_find, "Find");
        AutomationProperties.SetName(_replace, "Replace with");

        var row1 = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4 };
        row1.Children.Add(_find);
        row1.Children.Add(Button("Find next", () => Next(false)));
        row1.Children.Add(Button("Previous", () => Next(true)));
        row1.Children.Add(Button("Find all", FindAll));
        row1.Children.Add(_case);
        row1.Children.Add(_whole);
        row1.Children.Add(_formulas);
        row1.Children.Add(_workbook);
        row1.Children.Add(Button("Close", Hide));
        _replaceRow.Children.Add(_replace);
        _replaceRow.Children.Add(Button("Replace", () => ReplaceOne()));
        _replaceRow.Children.Add(Button("Replace all", ReplaceEvery));
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(row1);
        stack.Children.Add(_replaceRow);
        stack.Children.Add(_result);
        stack.Children.Add(_list);
        Child = stack;

        _find.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Next(e.KeyModifiers.HasFlag(KeyModifiers.Shift)); e.Handled = true; }
            else if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
        };
        _replace.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { ReplaceOne(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
        };
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedIndex >= 0 && _list.SelectedIndex < _found.Count) _jump(_found[_list.SelectedIndex]);
        };
    }

    public bool IsReplaceVisible => _replaceRow.IsVisible;
    public string ResultText => _result.Text ?? "";
    public string FindText { get => _find.Text ?? ""; set => _find.Text = value; }
    public string ReplaceWith { get => _replace.Text ?? ""; set => _replace.Text = value; }
    public IReadOnlyList<FoundCell> Found => _found;

    private static Button Button(string text, Action action)
    {
        var button = new Button { Content = text, MinHeight = 26, Padding = new Thickness(8, 2) };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => action();
        return button;
    }

    public FindOptions Options => new(FindText, _case.IsChecked == true, _whole.IsChecked == true, _formulas.IsChecked == true, _workbook.IsChecked == true);

    public void Show(bool withReplace)
    {
        IsVisible = true;
        _replaceRow.IsVisible = withReplace;
        _find.Focus();
        _find.SelectAll();
    }

    public void Hide()
    {
        IsVisible = false;
        _grid.Focus();
    }

    public void Next(bool backwards)
    {
        if (FindText.Length == 0) { _result.Text = "Type what to find."; return; }
        var found = _grid.SelectNext(Options, backwards);
        if (found is null) { _result.Text = "Not found."; return; }
        _result.Text = "";
        if (!ReferenceEquals(found.Value.Sheet, _grid.Sheet)) _jump(found.Value);
    }

    public void FindAll()
    {
        _found = FindText.Length == 0 ? [] : _grid.FindAll(Options);
        _result.Text = _found.Count == 0 ? "Not found." : $"{_found.Count:N0} found.";
        _list.ItemsSource = _found.Take(500).Select(f => $"{f.Sheet.Name}!{f.Address}: {Preview(f)}").ToList();
        _list.IsVisible = _found.Count > 0;
    }

    private string Preview(FoundCell f)
    {
        var text = f.Sheet.Get(f.Address) is { } cell ? (cell.Formula is { } formula ? "=" + formula : SheetGridControl.DisplayText(cell.Value)) : "";
        return text.Length > 60 ? text[..60] + "…" : text;
    }

    public void ReplaceOne()
    {
        if (FindText.Length == 0) return;
        _result.Text = _grid.ReplaceCurrent(Options, ReplaceWith) ? "Replaced." : _grid.Notice ?? "Nothing to replace here; moved to the next match.";
    }

    public void ReplaceEvery()
    {
        if (FindText.Length == 0) return;
        var count = _grid.ReplaceAll(Options, ReplaceWith);
        _result.Text = count == 0 ? _grid.Notice ?? "Not found." : $"Replaced {count:N0}.";
    }
}
