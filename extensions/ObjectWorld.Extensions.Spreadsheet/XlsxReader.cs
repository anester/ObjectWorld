using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using ObjectWorld.Extensions.Spreadsheet.Formulas;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>What an xlsx import did, so the person can be told (Spec 37 part 3 §5).</summary>
public sealed class XlsxReport
{
    public int Sheets { get; internal set; }
    public int Cells { get; internal set; }
    public int Formulas { get; internal set; }
    public List<string> KeptAsValues { get; } = [];
    public List<string> Skipped { get; } = [];

    public override string ToString() =>
        $"{Sheets} sheets, {Cells} cells, {Formulas} formulas." +
        (KeptAsValues.Count > 0 ? $" Kept as plain values: {string.Join("; ", KeptAsValues.Take(10))}{(KeptAsValues.Count > 10 ? $" and {KeptAsValues.Count - 10} more" : "")}." : "") +
        (Skipped.Count > 0 ? $" Skipped: {string.Join("; ", Skipped.Distinct().Take(10))}." : " Nothing was skipped.");
}

public sealed class XlsxException(string message) : Exception(message);

/// <summary>xlsx in and out with System.IO.Compression and System.Xml only (Spec 37 part 3). Reads defensively; writes the minimal valid package.</summary>
public static partial class Xlsx
{
    public const int MaxEntries = 200;
    public const long MaxEntryBytes = 100L * 1024 * 1024;
    public const long MaxTotalBytes = 500L * 1024 * 1024;
    public const int MaxRatio = 100;
    public const int MaxStyleOnlyLines = 10_000;

    internal const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    internal const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static readonly Dictionary<int, string> BuiltIn = new()
    {
        [1] = "0", [2] = "0.00", [3] = "#,##0", [4] = "#,##0.00", [9] = "0%", [10] = "0.00%", [11] = "0.00E+00",
        [14] = "yyyy-mm-dd", [15] = "d-mmm-yy", [16] = "d-mmm", [17] = "mmm-yy", [18] = "h:mm AM/PM", [19] = "h:mm:ss AM/PM",
        [20] = "h:mm", [21] = "h:mm:ss", [22] = "yyyy-mm-dd h:mm", [49] = "@",
    };

    public static Workbook Read(byte[] bytes, out XlsxReport report)
    {
        report = new XlsxReport();
        ZipArchive zip;
        try { zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read); }
        catch (InvalidDataException) { throw new XlsxException("This isn't an xlsx file: it is not a valid zip (it may be truncated)."); }
        using (zip)
        {
            if (zip.Entries.Count > MaxEntries) throw new XlsxException($"The file has {zip.Entries.Count} parts; at most {MaxEntries} are read.");
            long total = 0;
            var parts = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (name.StartsWith('/') || name.Contains("..") || (name.Length > 1 && name[1] == ':')) { report.Skipped.Add("parts with unsafe names"); continue; }
                if (name.EndsWith('/')) continue;
                if (entry.CompressedLength > 0 && entry.Length / Math.Max(1, entry.CompressedLength) > MaxRatio && entry.Length > 1024 * 1024)
                    throw new XlsxException($"The part {name} is compressed more than {MaxRatio}:1 and is refused.");
                if (name.Contains("vbaProject", StringComparison.OrdinalIgnoreCase))
                    throw new XlsxException("This workbook contains macros (vbaProject). Macros are never loaded; save it without macros as .xlsx.");
                var wanted = name == "[Content_Types].xml" || name == "xl/workbook.xml" || name.StartsWith("xl/_rels/", StringComparison.Ordinal)
                    || name.StartsWith("xl/sharedStrings", StringComparison.Ordinal) || name.StartsWith("xl/styles", StringComparison.Ordinal)
                    || name.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal);
                if (!wanted)
                {
                    if (name.StartsWith("xl/charts", StringComparison.Ordinal) || name.StartsWith("xl/drawings", StringComparison.Ordinal)) report.Skipped.Add("charts and drawings");
                    else if (name.StartsWith("xl/media", StringComparison.Ordinal)) report.Skipped.Add("images");
                    continue;
                }
                parts[name] = ReadBounded(entry, ref total, name);
            }
            if (parts.TryGetValue("[Content_Types].xml", out var contentTypes) && Encoding.UTF8.GetString(contentTypes).Contains("macroEnabled", StringComparison.OrdinalIgnoreCase))
                throw new XlsxException("This is a macro-enabled workbook (.xlsm). Macros are never loaded; save it as .xlsx.");
            if (!parts.TryGetValue("xl/workbook.xml", out var workbookXml)) throw new XlsxException("This isn't an xlsx file: the part xl/workbook.xml is missing.");
            return ReadWorkbook(parts, workbookXml, report);
        }
    }

    private static byte[] ReadBounded(ZipArchiveEntry entry, ref long total, string name)
    {
        using var stream = entry.Open();
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        long size = 0;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            size += read;
            total += read;
            if (size > MaxEntryBytes) throw new XlsxException($"The part {name} is larger than {MaxEntryBytes / 1024 / 1024} MB unzipped.");
            if (total > MaxTotalBytes) throw new XlsxException($"The file is larger than {MaxTotalBytes / 1024 / 1024} MB unzipped.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static XmlReader Open(byte[] data) =>
        XmlReader.Create(new MemoryStream(data), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true, MaxCharactersFromEntities = 0 });

    private static T Guard<T>(string part, Func<T> read)
    {
        try { return read(); }
        catch (XmlException ex) { throw new XlsxException($"The part {part} can't be read: {ex.Message}"); }
    }

    private static Workbook ReadWorkbook(Dictionary<string, byte[]> parts, byte[] workbookXml, XlsxReport report)
    {
        var rels = ReadRelationships(parts, "xl/_rels/workbook.xml.rels");
        var sheets = new List<(string Name, string Rid, bool Hidden)>();
        var names = new List<(string Name, string Text)>();
        var date1904 = false;
        Guard("xl/workbook.xml", () =>
        {
            using var r = Open(workbookXml);
            while (r.Read())
            {
                if (r.NodeType != XmlNodeType.Element) continue;
                if (r.LocalName == "workbookPr") date1904 = r.GetAttribute("date1904") is "1" or "true";
                else if (r.LocalName == "sheet") sheets.Add((r.GetAttribute("name") ?? "", r.GetAttribute("id", RelNs) ?? "", r.GetAttribute("state") is "hidden" or "veryHidden"));
                else if (r.LocalName == "definedName")
                {
                    var name = r.GetAttribute("name") ?? "";
                    var local = r.GetAttribute("localSheetId") is not null;
                    var text = Content(r);
                    if (local || text.Contains('[') || name.StartsWith("_xlnm", StringComparison.Ordinal)) report.Skipped.Add($"name {name}");
                    else names.Add((name, text));
                }
            }
            return 0;
        });
        if (sheets.Count == 0) throw new XlsxException("The workbook has no sheets.");
        var shared = parts.TryGetValue("xl/sharedStrings.xml", out var sst) ? ReadSharedStrings(sst) : [];
        var book = new Workbook();
        var styles = parts.TryGetValue("xl/styles.xml", out var stylesXml) ? ReadStyles(book, stylesXml) : [];
        foreach (var (name, rid, hidden) in sheets)
        {
            if (book.Sheets.Count >= SpreadsheetLimits.MaxSheets) { report.Skipped.Add($"sheets after the first {SpreadsheetLimits.MaxSheets}"); break; }
            if (!rels.TryGetValue(rid, out var target)) throw new XlsxException($"The sheet {name} points at a part that isn't there.");
            var path = target.StartsWith('/') ? target[1..] : "xl/" + target;
            if (!parts.TryGetValue(path, out var sheetXml)) throw new XlsxException($"The part {path} (sheet {name}) is missing.");
            var sheet = book.AddSheet(name.Length > SpreadsheetLimits.MaxSheetNameChars ? name[..SpreadsheetLimits.MaxSheetNameChars] : name);
            sheet.Hidden = hidden;
            ReadSheet(sheet, sheetXml, path, shared, styles, date1904, report);
            report.Sheets++;
        }
        foreach (var (name, text) in names)
            if (FormulaParser.TryParse(text, out _, out _)) book.Names[name] = text; else report.Skipped.Add($"name {name}");
        return book;
    }

    private static Dictionary<string, string> ReadRelationships(Dictionary<string, byte[]> parts, string path)
    {
        var map = new Dictionary<string, string>();
        if (!parts.TryGetValue(path, out var data)) throw new XlsxException($"The part {path} is missing.");
        Guard(path, () =>
        {
            using var r = Open(data);
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "Relationship" && r.GetAttribute("Id") is { } id && r.GetAttribute("Target") is { } target && r.GetAttribute("TargetMode") != "External")
                    map[id] = target;
            return 0;
        });
        return map;
    }

    private static List<string> ReadSharedStrings(byte[] data) => Guard("xl/sharedStrings.xml", () =>
    {
        var result = new List<string>();
        using var r = Open(data);
        while (r.Read())
            if (r.NodeType == XmlNodeType.Element && r.LocalName == "si") result.Add(ReadText(r));
        return result;
    });

    /// <summary>The plain text of an si or is element: rich text runs are joined, phonetic runs ignored.</summary>
    private static string ReadText(XmlReader r)
    {
        var sb = new StringBuilder();
        if (r.IsEmptyElement) return "";
        var depth = r.Depth;
        var inPhonetic = false;
        while (r.Read() && r.Depth > depth)
        {
            if (r.NodeType == XmlNodeType.Element && r.LocalName == "rPh") inPhonetic = true;
            else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "rPh") inPhonetic = false;
            else if (r.NodeType == XmlNodeType.Element && r.LocalName == "t" && !inPhonetic) sb.Append(Content(r));
        }
        return sb.ToString();
    }

    /// <summary>The text of the current element, leaving the reader on its end so that the next Read moves on correctly.</summary>
    private static string Content(XmlReader r)
    {
        using var sub = r.ReadSubtree();
        sub.Read();
        return sub.ReadElementContentAsString();
    }

    private static int Int(XmlReader r, string name) => int.TryParse(r.GetAttribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static List<int> ReadStyles(Workbook book, byte[] data) => Guard("xl/styles.xml", () =>
    {
        var numFmts = new Dictionary<int, string>();
        var fonts = new List<CellStyle>();
        var fills = new List<string?>();
        var borders = new List<Dictionary<string, string>>();
        var xfs = new List<(int NumFmt, int Font, int Fill, string? Align, bool Wrap, int Indent, int Border)>();
        using var r = Open(data);
        var section = "";
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element) continue;
            switch (r.LocalName)
            {
                case "numFmts" or "fonts" or "fills" or "borders" or "cellXfs" or "cellStyleXfs": section = r.LocalName; break;
                case "numFmt": numFmts[Int(r, "numFmtId")] = r.GetAttribute("formatCode") ?? ""; break;
                case "font" when section == "fonts": fonts.Add(ReadFont(r)); break;
                case "fill" when section == "fills": fills.Add(ReadFill(r)); break;
                case "border" when section == "borders": borders.Add(ReadBorder(r)); break;
                case "xf" when section == "cellXfs":
                    string? align = null;
                    var wrap = false;
                    var indent = 0;
                    var numFmt = Int(r, "numFmtId");
                    var font = Int(r, "fontId");
                    var fill = Int(r, "fillId");
                    var border = Int(r, "borderId");
                    if (!r.IsEmptyElement)
                    {
                        var depth = r.Depth;
                        while (r.Read() && r.Depth > depth)
                            if (r.NodeType == XmlNodeType.Element && r.LocalName == "alignment")
                            {
                                align = r.GetAttribute("horizontal");
                                wrap = r.GetAttribute("wrapText") is "1" or "true";
                                indent = Int(r, "indent");
                            }
                    }
                    xfs.Add((numFmt, font, fill, align, wrap, indent, border));
                    break;
            }
        }
        var map = new List<int>();
        foreach (var xf in xfs)
        {
            var s = new CellStyle();
            if (xf.Font < fonts.Count) s.CopyFrom(fonts[xf.Font]);
            if (xf.Fill < fills.Count) s.Fill = fills[xf.Fill];
            if (xf.Border < borders.Count)
                foreach (var (side, weight) in borders[xf.Border]) s.SetBorder(side, weight);
            s.NumFmt = xf.NumFmt == 0 ? null : numFmts.TryGetValue(xf.NumFmt, out var code) ? code : BuiltIn.GetValueOrDefault(xf.NumFmt);
            s.Align = xf.Align is "left" or "center" or "right" ? xf.Align : null;
            s.Wrap = xf.Wrap;
            s.Indent = xf.Indent > 0 ? xf.Indent : null;
            map.Add(book.InternStyle(s));
        }
        return map;
    });

    private static CellStyle ReadFont(XmlReader r)
    {
        var s = new CellStyle();
        if (r.IsEmptyElement) return s;
        var depth = r.Depth;
        while (r.Read() && r.Depth > depth)
        {
            if (r.NodeType != XmlNodeType.Element) continue;
            switch (r.LocalName)
            {
                case "b": s.Bold = r.GetAttribute("val") is not ("0" or "false"); break;
                case "i": s.Italic = r.GetAttribute("val") is not ("0" or "false"); break;
                case "u": s.Underline = r.GetAttribute("val") is not "none"; break;
                case "strike": s.Strike = r.GetAttribute("val") is not ("0" or "false"); break;
                case "sz" when double.TryParse(r.GetAttribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out var size): s.Size = size; break;
                case "color" when r.GetAttribute("rgb") is { Length: 8 } rgb: s.Color = "#" + rgb[2..]; break;
            }
        }
        return s;
    }

    /// <summary>The sides with a line: thick lines stay thick, every other kind of line becomes thin.</summary>
    private static Dictionary<string, string> ReadBorder(XmlReader r)
    {
        var sides = new Dictionary<string, string>();
        if (r.IsEmptyElement) return sides;
        var depth = r.Depth;
        while (r.Read() && r.Depth > depth)
            if (r.NodeType == XmlNodeType.Element && r.LocalName is "left" or "start" or "right" or "end" or "top" or "bottom"
                && r.GetAttribute("style") is { Length: > 0 } style && style != "none")
            {
                var side = r.LocalName switch { "start" => "left", "end" => "right", var other => other };
                sides[side] = style is "thick" or "medium" ? "thick" : "thin";
            }
        return sides;
    }

    private static string? ReadFill(XmlReader r)
    {
        string? color = null;
        if (r.IsEmptyElement) return null;
        var depth = r.Depth;
        while (r.Read() && r.Depth > depth)
            if (r.NodeType == XmlNodeType.Element && r.LocalName == "fgColor" && r.GetAttribute("rgb") is { Length: 8 } rgb) color = "#" + rgb[2..];
        return color;
    }

    private static void ReadSheet(Sheet sheet, byte[] data, string path, List<string> shared, List<int> styles, bool date1904, XlsxReport report) => Guard(path, () =>
    {
        using var r = Open(data);
        var sharedFormulas = new Dictionary<string, (string Text, CellAddress Origin)>();
        var lines = 0;
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element) continue;
            switch (r.LocalName)
            {
                case "tabColor" when r.GetAttribute("rgb") is { Length: 8 } rgb: sheet.TabColor = "#" + rgb[2..]; break;
                case "pane":
                    sheet.FrozenRows = Math.Clamp((int)double.Parse(r.GetAttribute("ySplit") ?? "0", CultureInfo.InvariantCulture), 0, 1000);
                    sheet.FrozenColumns = Math.Clamp((int)double.Parse(r.GetAttribute("xSplit") ?? "0", CultureInfo.InvariantCulture), 0, 1000);
                    break;
                case "col" when lines++ < MaxStyleOnlyLines:
                    for (var c = Math.Max(1, Int(r, "min")); c <= Math.Min(Int(r, "max"), Math.Max(1, Int(r, "min")) + 255) && c <= SpreadsheetLimits.MaxColumns; c++)
                    {
                        var info = new LineInfo { Hidden = r.GetAttribute("hidden") is "1" or "true" };
                        if (double.TryParse(r.GetAttribute("width"), NumberStyles.Float, CultureInfo.InvariantCulture, out var w)) info.Size = Math.Round(w * 7, 1);
                        sheet.Columns[c] = info;
                    }
                    break;
                case "row":
                    var rowNumber = Int(r, "r");
                    if (rowNumber > SpreadsheetLimits.MaxRows) throw new XlsxException($"The sheet {sheet.Name} has a row past the grid; it isn't a valid sheet.");
                    if (rowNumber > 0 && lines++ < MaxStyleOnlyLines && (r.GetAttribute("hidden") is "1" or "true" || r.GetAttribute("customHeight") is "1" or "true"))
                    {
                        var info = new LineInfo { Hidden = r.GetAttribute("hidden") is "1" or "true" };
                        if (double.TryParse(r.GetAttribute("ht"), NumberStyles.Float, CultureInfo.InvariantCulture, out var h)) info.Size = Math.Round(h * 4 / 3, 1);
                        sheet.Rows[rowNumber] = info;
                    }
                    break;
                case "mergeCell": report.Skipped.Add("merged cells"); break;
                case "conditionalFormatting": report.Skipped.Add("conditional formatting"); break;
                case "dataValidations": report.Skipped.Add("data validation"); break;
                case "autoFilter": report.Skipped.Add("filters"); break;
                case "drawing" or "legacyDrawing": report.Skipped.Add("charts and drawings"); break;
                case "hyperlink": report.Skipped.Add("hyperlink targets"); break;
                case "c": ReadCell(sheet, r, shared, styles, date1904, sharedFormulas, report); break;
            }
        }
        return 0;
    });

    private static void ReadCell(Sheet sheet, XmlReader r, List<string> shared, List<int> styles, bool date1904, Dictionary<string, (string Text, CellAddress Origin)> sharedFormulas, XlsxReport report)
    {
        if (!CellAddress.TryParse(r.GetAttribute("r"), out var address)) throw new XlsxException($"The sheet {sheet.Name} has a cell without a valid address; it isn't a valid sheet.");
        var type = r.GetAttribute("t") ?? "n";
        var styleIndex = Int(r, "s");
        var style = styleIndex < styles.Count ? styles[styleIndex] : 0;
        string? raw = null, formula = null, inline = null, formulaType = null, formulaIndex = null;
        if (!r.IsEmptyElement)
        {
            var depth = r.Depth;
            while (r.Read() && r.Depth > depth)
            {
                if (r.NodeType != XmlNodeType.Element) continue;
                if (r.LocalName == "v") raw = Content(r);
                else if (r.LocalName == "is") inline = ReadText(r);
                else if (r.LocalName == "f")
                {
                    formulaType = r.GetAttribute("t");
                    formulaIndex = r.GetAttribute("si");
                    formula = Content(r);
                }
            }
        }
        var cell = new Cell { Style = style };
        switch (type)
        {
            case "s" when int.TryParse(raw, out var index) && index >= 0 && index < shared.Count: cell.Value = CellValue.Of(shared[index]); break;
            case "inlineStr": cell.Value = CellValue.Of(inline ?? ""); break;
            case "str": cell.Value = CellValue.Of(raw ?? ""); break;
            case "b": cell.Value = CellValue.Of(raw is "1" or "true"); break;
            case "e": cell.Value = CellValue.Error(raw ?? "#VALUE!"); break;
            default:
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) cell.Value = CellValue.Of(date1904 ? number + 1462 : number);
                break;
        }
        if (formulaType == "array")
        {
            report.KeptAsValues.Add($"array formula in {sheet.Name}!{address}");
            formula = null;
        }
        else if (formulaType == "shared" && formulaIndex is not null)
        {
            if (!string.IsNullOrEmpty(formula)) sharedFormulas[formulaIndex] = (formula, address);
            else if (sharedFormulas.TryGetValue(formulaIndex, out var origin))
                formula = FormulaReferences.Shift(origin.Text, address.Row - origin.Origin.Row, address.Column - origin.Origin.Column);
        }
        if (!string.IsNullOrEmpty(formula))
        {
            if (!formula.Contains('[') && FormulaParser.TryParse(formula, out var node, out _) && Unknown(node) is null)
            {
                cell.Formula = FormulaWriter.Write(node);
                report.Formulas++;
            }
            else
            {
                report.KeptAsValues.Add($"{sheet.Name}!{address} (={(formula.Length > 40 ? formula[..40] + "…" : formula)})");
                cell.Extra = new SortedDictionary<string, System.Text.Json.Nodes.JsonNode?> { ["x"] = formula };
            }
        }
        if (cell.IsStored)
        {
            sheet.Set(address, cell);
            report.Cells++;
        }
    }

    private static string? Unknown(FormulaNode node) => node switch
    {
        CallNode c => FunctionTable.TryGet(c.Name, out _) ? c.Arguments.Select(Unknown).FirstOrDefault(x => x is not null) : c.Name,
        UnaryNode u => Unknown(u.Operand),
        BinaryNode b => Unknown(b.Left) ?? Unknown(b.Right),
        _ => null,
    };
}
