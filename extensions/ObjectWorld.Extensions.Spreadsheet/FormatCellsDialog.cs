using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>Format cells (Ctrl+1): number, font, fill, border and alignment in one place. The toolbar stays for quick changes.</summary>
public sealed class FormatCellsDialog : SheetDialog
{
    private readonly ComboBox _preset = new() { MinWidth = 220 };
    private readonly TextBox _custom = new() { MinWidth = 220, PlaceholderText = "Custom pattern, e.g. #,##0.0;[Red]-#,##0.0" };
    private readonly CheckBox _bold = new() { Content = "Bold" }, _italic = new() { Content = "Italic" }, _underline = new() { Content = "Underline" }, _strike = new() { Content = "Strikethrough" };
    private readonly TextBox _size = new() { Width = 70, PlaceholderText = "Default" };
    private readonly ComboBox _color = new() { MinWidth = 160 }, _fill = new() { MinWidth = 160 };
    private readonly ComboBox _align = new() { MinWidth = 120 }, _valign = new() { MinWidth = 120 };
    private readonly TextBox _indent = new() { Width = 60, Text = "0" };
    private readonly CheckBox _wrap = new() { Content = "Wrap text" };
    private readonly ComboBox _borderKind = new() { MinWidth = 160 }, _borderWeight = new() { MinWidth = 100 };

    private static readonly (string Label, string? Value)[] Aligns = [("Default", null), ("Left", "left"), ("Centre", "center"), ("Right", "right")];
    private static readonly (string Label, string? Value)[] VAligns = [("Default", null), ("Top", "top"), ("Middle", "middle"), ("Bottom", "bottom")];
    private static readonly (string Label, string? Value)[] Borders = [("Leave as they are", null), ("None", "none"), ("Outline", "outline"), ("All", "all"), ("Top", "top"), ("Bottom", "bottom"), ("Left", "left"), ("Right", "right")];

    public FormatCellsDialog(FormatCellsSettings start) : base("Format cells", "OK")
    {
        foreach (var (name, _) in NumberFormat.Presets) _preset.Items.Add(name);
        foreach (var (name, _) in SpreadsheetToolbar.Palette) { _color.Items.Add(name); _fill.Items.Add(name); }
        foreach (var (label, _) in Aligns) _align.Items.Add(label);
        foreach (var (label, _) in VAligns) _valign.Items.Add(label);
        foreach (var (label, _) in Borders) _borderKind.Items.Add(label);
        _borderWeight.Items.Add("Thin");
        _borderWeight.Items.Add("Thick");
        foreach (var (control, name) in new (Control, string)[]
        {
            (_preset, "Number format"), (_custom, "Custom number format"), (_size, "Font size"), (_color, "Text colour"), (_fill, "Fill colour"),
            (_align, "Horizontal alignment"), (_valign, "Vertical alignment"), (_indent, "Indent"), (_borderKind, "Borders"), (_borderWeight, "Border weight"),
        })
            AutomationProperties.SetName(control, name);

        var tabs = new TabControl();
        tabs.Items.Add(Tab("Number", Stack(Label("Category"), _preset, Label("Or a pattern of your own"), _custom)));
        tabs.Items.Add(Tab("Font", Stack(_bold, _italic, _underline, _strike, Row("Size", _size), Row("Colour", _color))));
        tabs.Items.Add(Tab("Fill", Stack(Row("Colour", _fill))));
        tabs.Items.Add(Tab("Border", Stack(Row("Borders", _borderKind), Row("Weight", _borderWeight))));
        tabs.Items.Add(Tab("Alignment", Stack(Row("Horizontal", _align), Row("Vertical", _valign), Row("Indent", _indent), _wrap)));
        Content = Frame(tabs);
        Settings = start;
    }

    private static Control Label(string text) => new TextBlock { Text = text };

    private static StackPanel Stack(params Control[] children)
    {
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(8) };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    private static Control Row(string label, Control control) =>
        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = label, Width = 70, VerticalAlignment = VerticalAlignment.Center }, control } };

    private static TabItem Tab(string header, Control content) => new() { Header = header, Content = content };

    private static int IndexOf((string Label, string? Value)[] items, string? value) => Math.Max(0, Array.FindIndex(items, i => i.Value == value));

    private static int ColorIndex(string? color) => Math.Max(0, Array.FindIndex(SpreadsheetToolbar.Palette, p => string.Equals(p.Color, color, StringComparison.OrdinalIgnoreCase)));

    /// <summary>What the controls say; setting it fills the controls. A colour that isn't in the palette shows as None.</summary>
    public FormatCellsSettings Settings
    {
        get => new()
        {
            NumFmt = _custom.Text is { Length: > 0 } custom ? custom.Trim() : _preset.SelectedIndex >= 0 ? NumberFormat.Presets[_preset.SelectedIndex].Format : null,
            Bold = _bold.IsChecked == true, Italic = _italic.IsChecked == true, Underline = _underline.IsChecked == true, Strike = _strike.IsChecked == true,
            Size = double.TryParse(_size.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var size) ? size : null,
            Color = SpreadsheetToolbar.Palette[Math.Max(0, _color.SelectedIndex)].Color,
            Fill = SpreadsheetToolbar.Palette[Math.Max(0, _fill.SelectedIndex)].Color,
            Align = Aligns[Math.Max(0, _align.SelectedIndex)].Value,
            VAlign = VAligns[Math.Max(0, _valign.SelectedIndex)].Value,
            Indent = int.TryParse(_indent.Text, out var indent) && indent > 0 ? indent : 0,
            Wrap = _wrap.IsChecked == true,
            BorderKind = Borders[Math.Max(0, _borderKind.SelectedIndex)].Value,
            BorderWeight = _borderWeight.SelectedIndex == 1 ? "thick" : "thin",
        };
        set
        {
            var preset = NumberFormat.Presets.ToList().FindIndex(p => p.Format == value.NumFmt);
            _preset.SelectedIndex = preset;
            _custom.Text = preset < 0 ? value.NumFmt ?? "" : "";
            if (preset < 0 && value.NumFmt is null) _preset.SelectedIndex = 0;
            _bold.IsChecked = value.Bold; _italic.IsChecked = value.Italic; _underline.IsChecked = value.Underline; _strike.IsChecked = value.Strike;
            _size.Text = value.Size?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "";
            _color.SelectedIndex = ColorIndex(value.Color);
            _fill.SelectedIndex = ColorIndex(value.Fill);
            _align.SelectedIndex = IndexOf(Aligns, value.Align);
            _valign.SelectedIndex = IndexOf(VAligns, value.VAlign);
            _indent.Text = value.Indent.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _wrap.IsChecked = value.Wrap;
            _borderKind.SelectedIndex = IndexOf(Borders, value.BorderKind);
            _borderWeight.SelectedIndex = value.BorderWeight == "thick" ? 1 : 0;
        }
    }
}
