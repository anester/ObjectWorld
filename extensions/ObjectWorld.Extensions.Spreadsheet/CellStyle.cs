using System.Text.Json.Nodes;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>
/// One entry of the workbook's shared style table. Known keys are typed; anything else (borders, keys from a later
/// version) is kept in <see cref="Extra"/> and written back unchanged.
/// </summary>
public sealed class CellStyle
{
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Underline { get; set; }
    public bool Strike { get; set; }
    public bool Wrap { get; set; }
    public double? Size { get; set; }
    public string? Color { get; set; }
    public string? Fill { get; set; }
    public string? NumFmt { get; set; }
    public string? Align { get; set; }
    public string? VAlign { get; set; }
    public int? Indent { get; set; }
    public SortedDictionary<string, JsonNode?> Extra { get; } = new(StringComparer.Ordinal);

    public CellStyle Clone()
    {
        var copy = new CellStyle
        {
            Bold = Bold, Italic = Italic, Underline = Underline, Strike = Strike, Wrap = Wrap, Size = Size, Color = Color,
            Fill = Fill, NumFmt = NumFmt, Align = Align, VAlign = VAlign, Indent = Indent,
        };
        foreach (var (key, value) in Extra) copy.Extra[key] = value?.DeepClone();
        return copy;
    }

    /// <summary>A canonical text, used to share equal styles.</summary>
    public string Key => WorkbookSerializer.StyleToJson(this);
}
