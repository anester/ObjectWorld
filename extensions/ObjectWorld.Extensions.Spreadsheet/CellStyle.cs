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

    /// <summary>"thin", "thick" or null for the top, bottom, left or right side. Borders are kept in the style's <c>border</c> object.</summary>
    public string? GetBorder(string side) =>
        Extra.TryGetValue("border", out var node) && node is JsonObject o && o.TryGetPropertyValue(side, out var v) && v is JsonValue value && value.TryGetValue<string>(out var weight) ? weight : null;

    public void SetBorder(string side, string? weight)
    {
        var border = Extra.TryGetValue("border", out var node) && node is JsonObject existing ? existing : new JsonObject();
        if (weight is null) border.Remove(side);
        else border[side] = weight;
        if (border.Count == 0) Extra.Remove("border");
        else Extra["border"] = border;
    }

    /// <summary>Makes this style the same as <paramref name="other"/> (the format painter).</summary>
    public void CopyFrom(CellStyle other)
    {
        Bold = other.Bold; Italic = other.Italic; Underline = other.Underline; Strike = other.Strike; Wrap = other.Wrap; Size = other.Size;
        Color = other.Color; Fill = other.Fill; NumFmt = other.NumFmt; Align = other.Align; VAlign = other.VAlign; Indent = other.Indent;
        Extra.Clear();
        foreach (var (key, value) in other.Extra) Extra[key] = value?.DeepClone();
    }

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
