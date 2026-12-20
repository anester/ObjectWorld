using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace ObjectWorld.Extensions.Spreadsheet;

public static partial class Xlsx
{
    /// <summary>The minimal valid package: content types, relationships, workbook, styles, shared strings and a part per sheet. Cached values are written with formulas.</summary>
    public static byte[] Write(Workbook book)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            var strings = new List<string>();
            var stringIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            var formats = new List<string>();
            var xfs = new List<(int Style, int Format)>();
            var styleXf = new Dictionary<int, int>();
            int Xf(int style)
            {
                if (styleXf.TryGetValue(style, out var known)) return known;
                var fmt = book.Styles[style].NumFmt;
                var format = 0;
                if (fmt is not null and not "General")
                {
                    var i = formats.IndexOf(fmt);
                    if (i < 0) { formats.Add(fmt); i = formats.Count - 1; }
                    format = 164 + i;
                }
                xfs.Add((style, format));
                return styleXf[style] = xfs.Count - 1;
            }
            Xf(0);
            var sheetXml = book.Sheets.Select(s => WriteSheet(s, strings, stringIndex, Xf)).ToList();

            Add(zip, "[Content_Types].xml", w =>
            {
                w.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
                Default(w, "rels", "application/vnd.openxmlformats-package.relationships+xml");
                Default(w, "xml", "application/xml");
                Override(w, "/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
                for (var i = 0; i < book.Sheets.Count; i++) Override(w, $"/xl/worksheets/sheet{i + 1}.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
                Override(w, "/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
                Override(w, "/xl/sharedStrings.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml");
                Override(w, "/docProps/app.xml", "application/vnd.openxmlformats-officedocument.extended-properties+xml");
                w.WriteEndElement();
            });
            Add(zip, "_rels/.rels", w =>
            {
                w.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
                Rel(w, "rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument", "xl/workbook.xml");
                Rel(w, "rId2", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties", "docProps/app.xml");
                w.WriteEndElement();
            });
            Add(zip, "docProps/app.xml", w =>
            {
                w.WriteStartElement("Properties", "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties");
                w.WriteElementString("Application", "ObjectWorld");
                w.WriteEndElement();
            });
            Add(zip, "xl/workbook.xml", w =>
            {
                w.WriteStartElement("workbook", Main);
                w.WriteAttributeString("xmlns", "r", null, RelNs);
                w.WriteStartElement("sheets");
                for (var i = 0; i < book.Sheets.Count; i++)
                {
                    w.WriteStartElement("sheet");
                    w.WriteAttributeString("name", book.Sheets[i].Name);
                    w.WriteAttributeString("sheetId", (i + 1).ToString(CultureInfo.InvariantCulture));
                    if (book.Sheets[i].Hidden) w.WriteAttributeString("state", "hidden");
                    w.WriteAttributeString("id", RelNs, $"rId{i + 1}");
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                if (book.Names.Count > 0)
                {
                    w.WriteStartElement("definedNames");
                    foreach (var (name, text) in book.Names)
                    {
                        w.WriteStartElement("definedName");
                        w.WriteAttributeString("name", name);
                        w.WriteString(text);
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            });
            Add(zip, "xl/_rels/workbook.xml.rels", w =>
            {
                w.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
                for (var i = 0; i < book.Sheets.Count; i++) Rel(w, $"rId{i + 1}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet", $"worksheets/sheet{i + 1}.xml");
                Rel(w, $"rId{book.Sheets.Count + 1}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles", "styles.xml");
                Rel(w, $"rId{book.Sheets.Count + 2}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings", "sharedStrings.xml");
                w.WriteEndElement();
            });
            for (var i = 0; i < sheetXml.Count; i++)
            {
                using var s = zip.CreateEntry($"xl/worksheets/sheet{i + 1}.xml").Open();
                s.Write(sheetXml[i]);
            }
            Add(zip, "xl/sharedStrings.xml", w =>
            {
                w.WriteStartElement("sst", Main);
                w.WriteAttributeString("count", strings.Count.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("uniqueCount", strings.Count.ToString(CultureInfo.InvariantCulture));
                foreach (var text in strings)
                {
                    w.WriteStartElement("si");
                    w.WriteStartElement("t");
                    if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]) || text.Contains('\n'))) w.WriteAttributeString("xml", "space", null, "preserve");
                    w.WriteString(Clean(text));
                    w.WriteEndElement();
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            });
            Add(zip, "xl/styles.xml", w => WriteStyles(w, book, formats, xfs));
        }
        return output.ToArray();
    }

    /// <summary>Drops characters XML 1.0 can't hold.</summary>
    private static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { sb.Append(c).Append(text[++i]); continue; }
            if (c is '\t' or '\n' or '\r' || (c >= ' ' && c < '\uD800') || (c > '\uDFFF' && c < '￾')) sb.Append(c);
        }
        return sb.ToString();
    }

    private static void Add(ZipArchive zip, string name, Action<XmlWriter> write)
    {
        using var stream = zip.CreateEntry(name).Open();
        using var w = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false });
        w.WriteStartDocument(true);
        write(w);
    }

    private static void Default(XmlWriter w, string extension, string type)
    {
        w.WriteStartElement("Default");
        w.WriteAttributeString("Extension", extension);
        w.WriteAttributeString("ContentType", type);
        w.WriteEndElement();
    }

    private static void Override(XmlWriter w, string part, string type)
    {
        w.WriteStartElement("Override");
        w.WriteAttributeString("PartName", part);
        w.WriteAttributeString("ContentType", type);
        w.WriteEndElement();
    }

    private static void Rel(XmlWriter w, string id, string type, string target)
    {
        w.WriteStartElement("Relationship");
        w.WriteAttributeString("Id", id);
        w.WriteAttributeString("Type", type);
        w.WriteAttributeString("Target", target);
        w.WriteEndElement();
    }

    private static string Argb(string? color) => "FF" + (color is { Length: 7 } && color[0] == '#' ? color[1..] : "000000");

    private static void Element(XmlWriter w, string name, params (string Key, string Value)[] attributes)
    {
        w.WriteStartElement(name);
        foreach (var (key, value) in attributes) w.WriteAttributeString(key, value);
        w.WriteEndElement();
    }

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void WriteStyles(XmlWriter w, Workbook book, List<string> formats, List<(int Style, int Format)> xfs)
    {
        w.WriteStartElement("styleSheet", Main);
        if (formats.Count > 0)
        {
            w.WriteStartElement("numFmts");
            w.WriteAttributeString("count", N(formats.Count));
            for (var i = 0; i < formats.Count; i++) Element(w, "numFmt", ("numFmtId", N(164 + i)), ("formatCode", formats[i]));
            w.WriteEndElement();
        }
        w.WriteStartElement("fonts");
        w.WriteAttributeString("count", N(xfs.Count));
        foreach (var (style, _) in xfs)
        {
            var s = book.Styles[style];
            w.WriteStartElement("font");
            if (s.Bold) Element(w, "b");
            if (s.Italic) Element(w, "i");
            if (s.Strike) Element(w, "strike");
            if (s.Underline) Element(w, "u");
            Element(w, "sz", ("val", (s.Size ?? 11).ToString(CultureInfo.InvariantCulture)));
            if (s.Color is not null) Element(w, "color", ("rgb", Argb(s.Color)));
            Element(w, "name", ("val", "Calibri"));
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteStartElement("fills");
        w.WriteAttributeString("count", N(xfs.Count + 2));
        foreach (var kind in new[] { "none", "gray125" })
        {
            w.WriteStartElement("fill");
            Element(w, "patternFill", ("patternType", kind));
            w.WriteEndElement();
        }
        foreach (var (style, _) in xfs)
        {
            w.WriteStartElement("fill");
            w.WriteStartElement("patternFill");
            if (book.Styles[style].Fill is { } fill)
            {
                w.WriteAttributeString("patternType", "solid");
                Element(w, "fgColor", ("rgb", Argb(fill)));
            }
            else w.WriteAttributeString("patternType", "none");
            w.WriteEndElement();
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteStartElement("borders");
        w.WriteAttributeString("count", N(xfs.Count));
        foreach (var (style, _) in xfs)
        {
            var s = book.Styles[style];
            w.WriteStartElement("border");
            foreach (var side in new[] { "left", "right", "top", "bottom" })
            {
                w.WriteStartElement(side);
                if (s.GetBorder(side) is { } weight)
                {
                    w.WriteAttributeString("style", weight == "thick" ? "thick" : "thin");
                    Element(w, "color", ("rgb", "FF000000"));
                }
                w.WriteEndElement();
            }
            Element(w, "diagonal");
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteStartElement("cellStyleXfs");
        w.WriteAttributeString("count", "1");
        Element(w, "xf", ("numFmtId", "0"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0"));
        w.WriteEndElement();
        w.WriteStartElement("cellXfs");
        w.WriteAttributeString("count", N(xfs.Count));
        for (var i = 0; i < xfs.Count; i++)
        {
            var s = book.Styles[xfs[i].Style];
            w.WriteStartElement("xf");
            w.WriteAttributeString("numFmtId", N(xfs[i].Format));
            w.WriteAttributeString("fontId", N(i));
            w.WriteAttributeString("fillId", N(i + 2));
            w.WriteAttributeString("borderId", N(i));
            w.WriteAttributeString("xfId", "0");
            if (new[] { "left", "right", "top", "bottom" }.Any(side => s.GetBorder(side) is not null)) w.WriteAttributeString("applyBorder", "1");
            if (xfs[i].Format != 0) w.WriteAttributeString("applyNumberFormat", "1");
            if (s.Align is not null || s.Wrap || s.Indent is > 0)
            {
                w.WriteAttributeString("applyAlignment", "1");
                w.WriteStartElement("alignment");
                if (s.Align is not null) w.WriteAttributeString("horizontal", s.Align);
                if (s.Wrap) w.WriteAttributeString("wrapText", "1");
                if (s.Indent is > 0) w.WriteAttributeString("indent", N(s.Indent.Value));
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteEndElement();
    }

    private static byte[] WriteSheet(Sheet sheet, List<string> strings, Dictionary<string, int> stringIndex, Func<int, int> xf)
    {
        using var ms = new MemoryStream();
        using (var w = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false }))
        {
            w.WriteStartDocument(true);
            w.WriteStartElement("worksheet", Main);
            if (sheet.TabColor is not null)
            {
                w.WriteStartElement("sheetPr");
                Element(w, "tabColor", ("rgb", Argb(sheet.TabColor)));
                w.WriteEndElement();
            }
            if (sheet.FrozenRows > 0 || sheet.FrozenColumns > 0)
            {
                w.WriteStartElement("sheetViews");
                w.WriteStartElement("sheetView");
                w.WriteAttributeString("workbookViewId", "0");
                w.WriteStartElement("pane");
                if (sheet.FrozenColumns > 0) w.WriteAttributeString("xSplit", N(sheet.FrozenColumns));
                if (sheet.FrozenRows > 0) w.WriteAttributeString("ySplit", N(sheet.FrozenRows));
                w.WriteAttributeString("topLeftCell", new CellAddress(sheet.FrozenRows + 1, sheet.FrozenColumns + 1).ToString());
                w.WriteAttributeString("state", "frozen");
                w.WriteEndElement();
                w.WriteEndElement();
                w.WriteEndElement();
            }
            var sized = sheet.Columns.Where(c => c.Value.Size is not null || c.Value.Hidden).ToList();
            if (sized.Count > 0)
            {
                w.WriteStartElement("cols");
                foreach (var (index, info) in sized)
                {
                    w.WriteStartElement("col");
                    w.WriteAttributeString("min", N(index));
                    w.WriteAttributeString("max", N(index));
                    w.WriteAttributeString("width", ((info.Size ?? 64) / 7).ToString("0.##", CultureInfo.InvariantCulture));
                    w.WriteAttributeString("customWidth", "1");
                    if (info.Hidden) w.WriteAttributeString("hidden", "1");
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }
            w.WriteStartElement("sheetData");
            foreach (var rowGroup in sheet.OrderedCells().GroupBy(c => c.Key.Row))
            {
                w.WriteStartElement("row");
                w.WriteAttributeString("r", N(rowGroup.Key));
                if (sheet.Rows.TryGetValue(rowGroup.Key, out var line))
                {
                    if (line.Size is { } h)
                    {
                        w.WriteAttributeString("ht", (h * 3 / 4).ToString("0.##", CultureInfo.InvariantCulture));
                        w.WriteAttributeString("customHeight", "1");
                    }
                    if (line.Hidden) w.WriteAttributeString("hidden", "1");
                }
                foreach (var (address, cell) in rowGroup) WriteCell(w, address, cell, strings, stringIndex, xf);
                w.WriteEndElement();
            }
            w.WriteEndElement();
            w.WriteEndElement();
        }
        return ms.ToArray();
    }

    private static void WriteCell(XmlWriter w, CellAddress address, Cell cell, List<string> strings, Dictionary<string, int> stringIndex, Func<int, int> xf)
    {
        w.WriteStartElement("c");
        w.WriteAttributeString("r", address.ToString());
        var xfIndex = xf(cell.Style);
        if (xfIndex != 0) w.WriteAttributeString("s", N(xfIndex));
        var v = cell.Value;
        var unsupported = cell.Extra?.TryGetValue("x", out var x) == true ? x?.GetValue<string>() : null;
        var formula = cell.Formula ?? unsupported;
        switch (v.Kind)
        {
            case CellValueKind.Boolean: w.WriteAttributeString("t", "b"); break;
            case CellValueKind.Error: w.WriteAttributeString("t", "e"); break;
            case CellValueKind.Text: w.WriteAttributeString("t", formula is not null ? "str" : "s"); break;
        }
        // A text cell is always written as a string, never as a formula, even when it starts with = + - or @.
        if (formula is not null) w.WriteElementString("f", Clean(formula));
        switch (v.Kind)
        {
            case CellValueKind.Number: w.WriteElementString("v", v.Number.ToString("R", CultureInfo.InvariantCulture)); break;
            case CellValueKind.Boolean: w.WriteElementString("v", v.Flag ? "1" : "0"); break;
            case CellValueKind.Error: w.WriteElementString("v", v.Text); break;
            case CellValueKind.Text when formula is not null: w.WriteElementString("v", Clean(v.Text)); break;
            case CellValueKind.Text:
                if (!stringIndex.TryGetValue(v.Text, out var i))
                {
                    i = strings.Count;
                    strings.Add(v.Text);
                    stringIndex[v.Text] = i;
                }
                w.WriteElementString("v", N(i));
                break;
        }
        w.WriteEndElement();
    }
}
