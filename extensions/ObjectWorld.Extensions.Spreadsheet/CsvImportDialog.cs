using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>
/// The CSV and tab import dialog (Spec 40.5): separator, quote, header row, text columns and encoding, with a preview of the first 50 rows
/// that follows every change. <see cref="Settings"/> and <see cref="PreviewRows"/> are what the controls say, so tests read them without a screen.
/// </summary>
public sealed class CsvImportDialog : Window
{
    private static readonly (string Label, char? Separator)[] Separators = [("Detect", null), ("Comma", ','), ("Semicolon", ';'), ("Tab", '\t'), ("Bar", '|')];
    private static readonly (string Label, char Quote)[] Quotes = [("Double quote \"", '"'), ("Single quote '", '\''), ("None", '\0')];

    private readonly byte[] _bytes;
    private readonly ComboBox _encoding = new() { MinWidth = 220 };
    private readonly ComboBox _separator = new() { MinWidth = 120 };
    private readonly ComboBox _quote = new() { MinWidth = 140 };
    private readonly CheckBox _header = new() { Content = "First row is titles", IsChecked = true };
    private readonly TextBox _textColumns = new() { MinWidth = 120, PlaceholderText = "e.g. 1, C" };
    private readonly ScrollViewer _preview = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, MinHeight = 200 };
    private readonly TextBlock _summary = new() { Margin = new Thickness(0, 4) };
    private string _text = "";

    public CsvImportDialog(byte[] bytes, string fileName)
    {
        _bytes = bytes;
        Title = $"Import {fileName}";
        Width = 760;
        Height = 560;
        foreach (var (name, label) in CsvImport.Encodings) _encoding.Items.Add(label);
        foreach (var (label, _) in Separators) _separator.Items.Add(label);
        foreach (var (label, _) in Quotes) _quote.Items.Add(label);
        _encoding.SelectedIndex = 0;
        _separator.SelectedIndex = 0;
        _quote.SelectedIndex = 0;
        AutomationProperties.SetName(_encoding, "Encoding");
        AutomationProperties.SetName(_separator, "Separator");
        AutomationProperties.SetName(_quote, "Quote");
        AutomationProperties.SetName(_textColumns, "Columns kept as text");

        var ok = new Button { Content = "Import", IsDefault = true, MinWidth = 80 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        ok.Click += (_, _) => { Accepted = true; Close(); };
        cancel.Click += (_, _) => Close();
        var options = new WrapPanel { Orientation = Orientation.Horizontal };
        void Add(string label, Control control)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 2, 12, 2) };
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(control);
            options.Children.Add(row);
        }
        Add("Encoding", _encoding);
        Add("Separator", _separator);
        Add("Quote", _quote);
        Add("Keep as text", _textColumns);
        options.Children.Add(_header);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var layout = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(options, Dock.Top);
        DockPanel.SetDock(_summary, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        layout.Children.Add(options);
        layout.Children.Add(_summary);
        layout.Children.Add(buttons);
        layout.Children.Add(_preview);
        Content = layout;

        _encoding.SelectionChanged += (_, _) => Reload();
        _separator.SelectionChanged += (_, _) => Refresh();
        _quote.SelectionChanged += (_, _) => Refresh();
        _header.IsCheckedChanged += (_, _) => Refresh();
        _textColumns.TextChanged += (_, _) => Refresh();
        Reload();
    }

    /// <summary>True when the user pressed Import.</summary>
    public bool Accepted { get; private set; }

    /// <summary>The decoded text of the file, in the chosen encoding.</summary>
    public string Text => _text;

    public CsvImportSettings Settings => new()
    {
        Separator = Separators[Math.Max(0, _separator.SelectedIndex)].Separator ?? CsvImport.DetectSeparator(_text),
        Quote = Quotes[Math.Max(0, _quote.SelectedIndex)].Quote,
        HasHeader = _header.IsChecked == true,
        TextColumns = CsvImport.ParseColumns(_textColumns.Text),
        Encoding = CsvImport.Encodings[Math.Max(0, _encoding.SelectedIndex)].Name,
    };

    /// <summary>The first 50 rows as the preview shows them.</summary>
    public IReadOnlyList<IReadOnlyList<string>> PreviewRows { get; private set; } = [];

    public int EncodingIndex { get => _encoding.SelectedIndex; set => _encoding.SelectedIndex = value; }
    public int SeparatorIndex { get => _separator.SelectedIndex; set => _separator.SelectedIndex = value; }
    public bool HasHeader { get => _header.IsChecked == true; set => _header.IsChecked = value; }
    public string TextColumnsText { get => _textColumns.Text ?? ""; set => _textColumns.Text = value; }

    private void Reload()
    {
        _text = CsvImport.Decode(_bytes, CsvImport.Encodings[Math.Max(0, _encoding.SelectedIndex)].Name);
        Refresh();
    }

    private void Refresh()
    {
        var settings = Settings;
        var rows = CsvImport.Preview(_text, settings);
        PreviewRows = rows;
        var grid = new Grid { Margin = new Thickness(0, 4) };
        var width = rows.Count == 0 ? 0 : Math.Min(30, rows.Max(r => r.Count));
        for (var c = 0; c < width; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (var r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var c = 0; c < Math.Min(width, rows[r].Count); c++)
            {
                var cell = new TextBlock
                {
                    Text = rows[r][c].Length > 40 ? rows[r][c][..40] + "…" : rows[r][c],
                    Margin = new Thickness(0, 0, 14, 0),
                    FontWeight = r == 0 && settings.HasHeader ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal,
                };
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        _preview.Content = grid;
        _summary.Text = rows.Count == 0 ? "Nothing to import." : $"Showing the first {rows.Count} rows, {width} columns.";
    }
}
