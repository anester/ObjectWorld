using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>The formatting toolbar above the grid (Spec 37 §7). Each button calls one of the grid's format methods, so tests call those directly.</summary>
public sealed class SpreadsheetToolbar : WrapPanel
{
    private static readonly (string Name, string? Color)[] Palette =
    [
        ("None", null), ("Black", "#000000"), ("White", "#FFFFFF"), ("Grey", "#D9D9D9"), ("Red", "#D93025"), ("Orange", "#F29900"),
        ("Yellow", "#FFF2CC"), ("Green", "#1E8E3E"), ("Blue", "#1A73E8"), ("Light blue", "#CFE2F3"), ("Purple", "#9334E6"),
    ];

    private readonly SheetGridControl _grid;
    private readonly ComboBox _format = new() { Width = 150, MinHeight = 26 };
    private readonly TextBox _custom = new() { Width = 110, MinHeight = 26, PlaceholderText = "Custom format" };
    private readonly ComboBox _size = new() { Width = 64, MinHeight = 26 };
    private bool _syncing;

    public SpreadsheetToolbar(SheetGridControl grid)
    {
        _grid = grid;
        Orientation = Avalonia.Layout.Orientation.Horizontal;
        Margin = new Thickness(4, 2);

        Add(Button("B", "Bold (Ctrl+B)", () => _grid.ToggleStyle('B'), FontWeight.Bold));
        Add(Button("I", "Italic (Ctrl+I)", () => _grid.ToggleStyle('I'), style: FontStyle.Italic));
        Add(Button("U", "Underline (Ctrl+U)", () => _grid.ToggleStyle('U')));
        Add(Button("S", "Strikethrough (Ctrl+5)", () => _grid.ToggleStyle('S')));
        foreach (var size in new[] { 8, 9, 10, 11, 12, 14, 16, 18, 24, 36 }) _size.Items.Add(size);
        AutomationProperties.SetName(_size, "Font size");
        _size.SelectionChanged += (_, _) =>
        {
            if (!_syncing && _size.SelectedItem is int n) _grid.SetFontSize(n);
        };
        Add(_size);
        Add(ColorButton("Text colour", c => _grid.SetFontColor(c)));
        Add(ColorButton("Fill colour", c => _grid.SetFill(c)));
        Add(BordersButton());
        Add(Button("Left", "Align left", () => _grid.SetAlign("left")));
        Add(Button("Centre", "Align centre", () => _grid.SetAlign("center")));
        Add(Button("Right", "Align right", () => _grid.SetAlign("right")));
        Add(Button("Top", "Align top", () => _grid.SetVAlign("top")));
        Add(Button("Middle", "Align middle", () => _grid.SetVAlign("middle")));
        Add(Button("Bottom", "Align bottom", () => _grid.SetVAlign("bottom")));
        Add(Button("Indent+", "More indent", () => _grid.SetIndent((_grid.Sheet.Owner.Styles[_grid.Sheet.Get(_grid.Selection.Active)?.Style ?? 0].Indent ?? 0) + 1)));
        Add(Button("Indent-", "Less indent", () => _grid.SetIndent((_grid.Sheet.Owner.Styles[_grid.Sheet.Get(_grid.Selection.Active)?.Style ?? 0].Indent ?? 0) - 1)));
        Add(Button("Wrap", "Wrap text", () => _grid.SetWrap(!_grid.Sheet.Owner.Styles[_grid.Sheet.Get(_grid.Selection.Active)?.Style ?? 0].Wrap)));

        foreach (var (name, _) in NumberFormat.Presets) _format.Items.Add(name);
        AutomationProperties.SetName(_format, "Number format");
        _format.SelectionChanged += (_, _) =>
        {
            if (_syncing || _format.SelectedIndex < 0) return;
            _grid.SetNumberFormat(NumberFormat.Presets[_format.SelectedIndex].Format);
        };
        Add(_format);
        AutomationProperties.SetName(_custom, "Custom number format");
        _custom.KeyDown += (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter) return;
            _grid.SetNumberFormat(_custom.Text);
            e.Handled = true;
        };
        Add(_custom);
        Add(Button("Sort A-Z", "Sort A to Z by the active cell's column", () => _grid.SortByActiveColumn(false)));
        Add(Button("Sort Z-A", "Sort Z to A by the active cell's column", () => _grid.SortByActiveColumn(true)));
        Add(SortButton());
        Add(DataButton());
        Add(Button("Painter", "Format painter: copy this cell's format to the next range you select", () => _grid.BeginFormatPainter()));
        Add(Button("Clear format", "Clear formats", () => _grid.ClearFormats()));
    }

    private void Add(Control control)
    {
        control.Margin = new Thickness(0, 0, 4, 2);
        Children.Add(control);
    }

    private static Button Button(string text, string tip, Action action, FontWeight weight = FontWeight.Normal, FontStyle style = FontStyle.Normal)
    {
        var button = new Button { Content = text, FontWeight = weight, FontStyle = style, MinHeight = 26, Padding = new Thickness(8, 2) };
        ToolTip.SetTip(button, tip);
        AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => action();
        return button;
    }

    private static Button ColorButton(string name, Action<string?> apply)
    {
        var flyout = new MenuFlyout();
        foreach (var (colorName, color) in Palette)
        {
            var item = new MenuItem { Header = colorName };
            item.Click += (_, _) => apply(color);
            flyout.Items.Add(item);
        }
        var button = new Button { Content = name, MinHeight = 26, Padding = new Thickness(8, 2), Flyout = flyout };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private Button SortButton()
    {
        var spec = new TextBox { Width = 160, PlaceholderText = "B, C desc" };
        AutomationProperties.SetName(spec, "Sort by columns");
        var header = new CheckBox { Content = "First row is titles", IsChecked = null, IsThreeState = true };
        var go = new Button { Content = "Sort" };
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(6) };
        panel.Children.Add(new TextBlock { Text = "Columns, in order; add desc for Z to A" });
        panel.Children.Add(spec);
        panel.Children.Add(header);
        panel.Children.Add(go);
        var flyout = new Flyout { Content = panel };
        go.Click += (_, _) =>
        {
            if (SheetGridControl.ParseSortSpec(spec.Text) is { } keys) _grid.Sort(keys, header.IsChecked);
            flyout.Hide();
        };
        var button = new Button { Content = "Sort…", MinHeight = 26, Padding = new Thickness(8, 2), Flyout = flyout };
        AutomationProperties.SetName(button, "Sort by several columns");
        return button;
    }

    /// <summary>Set by the view: opens the CSV import dialog (Spec 40.5).</summary>
    public Action? ImportCsvRequested { get; set; }

    /// <summary>Set by the view: makes a table document from the selected cells.</summary>
    public Action? MakeTableRequested { get; set; }

    /// <summary>Set by the view: the names of the world's table documents, asked each time the menu opens.</summary>
    public Func<IReadOnlyList<string>>? TableNames { get; set; }

    /// <summary>Set by the view: puts a table document's rows on the sheet at the active cell.</summary>
    public Action<string>? FillFromTableRequested { get; set; }

    private Button DataButton()
    {
        var flyout = new MenuFlyout();
        var import = new MenuItem { Header = "Import CSV…" };
        import.Click += (_, _) => ImportCsvRequested?.Invoke();
        var make = new MenuItem { Header = "Make table document from selection" };
        make.Click += (_, _) => MakeTableRequested?.Invoke();
        var fill = new MenuItem { Header = "Fill from table document" };
        flyout.Items.Add(import);
        flyout.Items.Add(make);
        flyout.Items.Add(fill);
        flyout.Opening += (_, _) =>
        {
            fill.Items.Clear();
            var names = TableNames?.Invoke() ?? [];
            fill.IsEnabled = names.Count > 0;
            foreach (var name in names)
            {
                var item = new MenuItem { Header = name };
                item.Click += (_, _) => FillFromTableRequested?.Invoke(name);
                fill.Items.Add(item);
            }
        };
        var button = new Button { Content = "Data", MinHeight = 26, Padding = new Thickness(8, 2), Flyout = flyout };
        AutomationProperties.SetName(button, "Data");
        return button;
    }

    private Button BordersButton()
    {
        var flyout = new MenuFlyout();
        foreach (var (label, kind, weight) in new[]
        {
            ("Outline", "outline", "thin"), ("Thick outline", "outline", "thick"), ("All borders", "all", "thin"), ("No borders", "none", "thin"),
            ("Top", "top", "thin"), ("Bottom", "bottom", "thin"), ("Left", "left", "thin"), ("Right", "right", "thin"), ("Thick bottom", "bottom", "thick"),
        })
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => _grid.SetBorders(kind, weight);
            flyout.Items.Add(item);
        }
        var button = new Button { Content = "Borders", MinHeight = 26, Padding = new Thickness(8, 2), Flyout = flyout };
        AutomationProperties.SetName(button, "Borders");
        return button;
    }

    /// <summary>Shows the active cell's number format and size in the two lists.</summary>
    public void SyncToActiveCell()
    {
        var style = _grid.Sheet.Owner.Styles[_grid.Sheet.Get(_grid.Selection.Active)?.Style ?? 0];
        _syncing = true;
        var index = -1;
        for (var i = 0; i < NumberFormat.Presets.Count; i++)
            if (NumberFormat.Presets[i].Format == style.NumFmt) index = i;
        _format.SelectedIndex = index;
        _custom.Text = index < 0 ? style.NumFmt ?? "" : "";
        _size.SelectedItem = style.Size is { } s && s == Math.Floor(s) ? (int)s : null;
        _syncing = false;
    }
}
