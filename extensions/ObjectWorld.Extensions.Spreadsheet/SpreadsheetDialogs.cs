using Avalonia.Input.Platform;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>Small modal dialogs of the spreadsheet view (Spec 40.8). Each keeps what was chosen in properties, so tests can read it without a screen.</summary>
public abstract class SheetDialog : Window
{
    /// <summary>True when the user pressed the main button.</summary>
    public bool Accepted { get; protected set; }

    protected Button Ok { get; }
    protected Button Cancel { get; }

    protected SheetDialog(string title, string okText)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Ok = new Button { Content = okText, IsDefault = true, MinWidth = 80 };
        Cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        Ok.Click += (_, _) => { if (Check()) { Accepted = true; Close(); } };
        Cancel.Click += (_, _) => Close();
    }

    /// <summary>Called when the main button is pressed; false keeps the dialog open.</summary>
    protected virtual bool Check() => true;

    protected Control Frame(Control body)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(Ok);
        buttons.Children.Add(Cancel);
        var layout = new StackPanel { Margin = new Thickness(14), MinWidth = 280 };
        layout.Children.Add(body);
        layout.Children.Add(buttons);
        return layout;
    }

    /// <summary>Shows the dialog over the window that holds <paramref name="anchor"/>; completes when it closes. Without a window nothing is shown and the answer is "cancelled".</summary>
    public static async Task<T?> AskAsync<T>(Control anchor, T dialog) where T : SheetDialog
    {
        if (TopLevel.GetTopLevel(anchor) is not Window owner) return null;
        await dialog.ShowDialog(owner);
        return dialog.Accepted ? dialog : null;
    }
}

/// <summary>"Delete sheet Plan? It has 40 filled cells…": a question with the main button named after the action.</summary>
public sealed class ConfirmDialog : SheetDialog
{
    public ConfirmDialog(string title, string message, string okText) : base(title, okText) =>
        Content = Frame(new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 380 });
}

/// <summary>Paste Special (Ctrl+Alt+V): what to paste, and whether to turn rows into columns.</summary>
public sealed class PasteSpecialDialog : SheetDialog
{
    private readonly RadioButton[] _modes;
    private readonly CheckBox _transpose = new() { Content = "Transpose (rows become columns)" };

    public PasteSpecialDialog() : base("Paste special", "Paste")
    {
        var panel = new StackPanel { Spacing = 4 };
        _modes = [.. new[] { ("All", PasteMode.All), ("Values only", PasteMode.Values), ("Formulas only", PasteMode.Formulas), ("Formats only", PasteMode.Formats) }
            .Select(m => new RadioButton { Content = m.Item1, GroupName = "mode", Tag = m.Item2, IsChecked = m.Item2 == PasteMode.All })];
        foreach (var mode in _modes) panel.Children.Add(mode);
        panel.Children.Add(_transpose);
        Content = Frame(panel);
    }

    public PasteMode Mode
    {
        get => (PasteMode)_modes.First(m => m.IsChecked == true).Tag!;
        set { foreach (var m in _modes) m.IsChecked = (PasteMode)m.Tag! == value; }
    }

    public bool Transpose { get => _transpose.IsChecked == true; set => _transpose.IsChecked = value; }
}

/// <summary>Column Width and Row Height: one number.</summary>
public sealed class LineSizeDialog : SheetDialog
{
    private readonly TextBox _size = new() { MinWidth = 100 };
    private readonly TextBlock _problem = new() { Foreground = Avalonia.Media.Brushes.Firebrick, IsVisible = false };
    private readonly double _min, _max;

    public LineSizeDialog(bool columns, double current) : base(columns ? "Column width" : "Row height", "OK")
    {
        (_min, _max) = (SpreadsheetLimits.MinLineSize, columns ? SpreadsheetLimits.MaxColumnWidth : SpreadsheetLimits.MaxRowHeight);
        _size.Text = current.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        AutomationProperties.SetName(_size, columns ? "Column width" : "Row height");
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new TextBlock { Text = $"{(columns ? "Width" : "Height")} in pixels ({_min:0.##} to {_max:0.##})" });
        panel.Children.Add(_size);
        panel.Children.Add(_problem);
        Content = Frame(panel);
    }

    /// <summary>What was typed, or null when it isn't a number in range.</summary>
    public double? Size
    {
        get => double.TryParse(_size.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= _min && n <= _max ? n : null;
        set => _size.Text = value?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    }

    protected override bool Check()
    {
        _problem.IsVisible = Size is null;
        _problem.Text = $"Type a number from {_min:0.##} to {_max:0.##}.";
        return Size is not null;
    }
}

/// <summary>Sort by up to three columns, each ascending or descending, with the first row optionally kept out of the sort.</summary>
public sealed class SortDialog : SheetDialog
{
    public const int KeyCount = 3;
    private readonly ComboBox[] _columns = new ComboBox[KeyCount];
    private readonly CheckBox[] _descending = new CheckBox[KeyCount];
    private readonly CheckBox _header = new() { Content = "First row is titles" };
    private readonly IReadOnlyList<int> _columnNumbers;

    /// <param name="range">The cells being sorted; its columns are the choices.</param>
    /// <param name="titles">The text of each column's first cell, shown beside the letter.</param>
    public SortDialog(CellRange range, IReadOnlyList<string> titles, bool hasHeader) : base("Sort", "Sort")
    {
        _columnNumbers = [.. Enumerable.Range(range.FirstColumn, Math.Min(range.LastColumn - range.FirstColumn + 1, 200))];
        _header.IsChecked = hasHeader;
        var panel = new StackPanel { Spacing = 4 };
        for (var i = 0; i < KeyCount; i++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock { Text = i == 0 ? "Sort by" : "Then by", Width = 56, VerticalAlignment = VerticalAlignment.Center });
            _columns[i] = new ComboBox { MinWidth = 170 };
            _columns[i].Items.Add("(none)");
            for (var c = 0; c < _columnNumbers.Count; c++)
                _columns[i].Items.Add(CellAddress.ColumnName(_columnNumbers[c]) + (c < titles.Count && titles[c].Length > 0 ? $"  {titles[c]}" : ""));
            _columns[i].SelectedIndex = i == 0 ? 1 : 0;
            AutomationProperties.SetName(_columns[i], i == 0 ? "Sort by column" : $"Then by column {i}");
            _descending[i] = new CheckBox { Content = "Z to A" };
            AutomationProperties.SetName(_descending[i], i == 0 ? "Descending" : $"Descending {i}");
            row.Children.Add(_columns[i]);
            row.Children.Add(_descending[i]);
            panel.Children.Add(row);
        }
        panel.Children.Add(_header);
        Content = Frame(panel);
    }

    public bool HasHeader { get => _header.IsChecked == true; set => _header.IsChecked = value; }

    /// <summary>Chooses the column (an absolute column number, or 0 for none) of key <paramref name="index"/>.</summary>
    public void SetKey(int index, int column, bool descending)
    {
        _columns[index].SelectedIndex = column == 0 ? 0 : _columnNumbers.ToList().IndexOf(column) + 1;
        _descending[index].IsChecked = descending;
    }

    /// <summary>The keys in order; a column used twice counts once.</summary>
    public IReadOnlyList<SortKey> Keys
    {
        get
        {
            var keys = new List<SortKey>();
            for (var i = 0; i < KeyCount; i++)
                if (_columns[i].SelectedIndex > 0 && !keys.Any(k => k.Column == _columnNumbers[_columns[i].SelectedIndex - 1]))
                    keys.Add(new SortKey(_columnNumbers[_columns[i].SelectedIndex - 1], _descending[i].IsChecked == true));
            return keys;
        }
    }

    protected override bool Check() => Keys.Count > 0;
}

/// <summary>Import: add the file's sheets to this workbook, or replace the workbook.</summary>
public sealed class ImportModeDialog : SheetDialog
{
    private readonly RadioButton _add = new() { Content = "Add its sheets to this workbook", IsChecked = true, GroupName = "mode" };
    private readonly RadioButton _replace = new() { Content = "Replace this workbook (undo brings it back)", GroupName = "mode" };

    public ImportModeDialog(string fileName) : base("Import " + fileName, "Import")
    {
        AutomationProperties.SetName(_add, "Add sheets");
        AutomationProperties.SetName(_replace, "Replace workbook");
        var body = new StackPanel { Spacing = 4 };
        body.Children.Add(new TextBlock { Text = "What should happen to the sheets already here?", Margin = new Thickness(0, 0, 0, 6) });
        body.Children.Add(_add);
        body.Children.Add(_replace);
        Content = Frame(body);
    }

    public bool Replace { get => _replace.IsChecked == true; set { _replace.IsChecked = value; _add.IsChecked = !value; } }
}

/// <summary>The import report: what came across, what was kept as values, what was skipped, with a Copy button.</summary>
public sealed class ImportReportDialog : SheetDialog
{
    public string Text { get; }

    public ImportReportDialog(string title, string text) : base(title, "Close")
    {
        Text = text;
        Cancel.IsVisible = false;
        var copy = new Button { Content = "Copy", MinWidth = 80 };
        AutomationProperties.SetName(copy, "Copy report");
        copy.Click += async (_, _) => { if (Clipboard is { } clipboard) await clipboard.SetTextAsync(Text); };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBox { Text = text, IsReadOnly = true, AcceptsReturn = true, MinWidth = 420, MinHeight = 120, MaxHeight = 320 });
        body.Children.Add(copy);
        Content = Frame(body);
    }
}
