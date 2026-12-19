using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>
/// Spec 37 §1: the workbook as one JSON document. Written in a fixed order with no run-time ids, so equal workbooks give equal
/// text. Read strictly: anything outside the grid or the limits fails the load with the reason instead of being guessed at.
/// </summary>
public static class WorkbookSerializer
{
    public const string FormatName = "objectworld-workbook";
    public const int Version = 1;

    private static readonly JsonWriterOptions WriterOptions = new() { Indented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // ---- writing ----

    public static string Write(Workbook workbook)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, WriterOptions))
        {
            w.WriteStartObject();
            w.WriteString("format", FormatName);
            w.WriteNumber("version", Version);
            if (workbook.Names.Count > 0)
            {
                w.WriteStartObject("names");
                foreach (var (name, target) in workbook.Names) w.WriteString(name, target);
                w.WriteEndObject();
            }
            w.WriteStartArray("styles");
            foreach (var style in workbook.Styles) WriteStyle(w, style);
            w.WriteEndArray();
            w.WriteStartArray("sheets");
            foreach (var sheet in workbook.Sheets) WriteSheet(w, sheet);
            w.WriteEndArray();
            WriteExtra(w, workbook.Extra);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    internal static string StyleToJson(CellStyle style)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, WriterOptions)) WriteStyle(w, style);
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    private static void WriteExtra(Utf8JsonWriter w, SortedDictionary<string, JsonNode?>? extra)
    {
        if (extra is null) return;
        foreach (var (key, node) in extra)
        {
            w.WritePropertyName(key);
            if (node is null) w.WriteNullValue(); else node.WriteTo(w);
        }
    }

    private static void WriteStyle(Utf8JsonWriter w, CellStyle s)
    {
        w.WriteStartObject();
        if (s.Bold) w.WriteBoolean("bold", true);
        if (s.Italic) w.WriteBoolean("italic", true);
        if (s.Underline) w.WriteBoolean("underline", true);
        if (s.Strike) w.WriteBoolean("strike", true);
        if (s.Wrap) w.WriteBoolean("wrap", true);
        if (s.Size is { } size) w.WriteNumber("size", size);
        if (s.Color is not null) w.WriteString("color", s.Color);
        if (s.Fill is not null) w.WriteString("fill", s.Fill);
        if (s.NumFmt is not null) w.WriteString("numFmt", s.NumFmt);
        if (s.Align is not null) w.WriteString("align", s.Align);
        if (s.VAlign is not null) w.WriteString("valign", s.VAlign);
        if (s.Indent is { } indent) w.WriteNumber("indent", indent);
        WriteExtra(w, s.Extra);
        w.WriteEndObject();
    }

    private static void WriteSheet(Utf8JsonWriter w, Sheet sheet)
    {
        w.WriteStartObject();
        w.WriteString("name", sheet.Name);
        if (sheet.TabColor is not null) w.WriteString("tab", sheet.TabColor);
        if (sheet.Hidden) w.WriteBoolean("hidden", true);
        if (sheet.FrozenRows > 0 || sheet.FrozenColumns > 0)
        {
            w.WriteStartObject("frozen");
            w.WriteNumber("rows", sheet.FrozenRows);
            w.WriteNumber("cols", sheet.FrozenColumns);
            w.WriteEndObject();
        }
        WriteLines(w, "cols", sheet.Columns, "w", CellAddress.ColumnName);
        WriteLines(w, "rows", sheet.Rows, "h", n => n.ToString(CultureInfo.InvariantCulture));
        w.WriteStartObject("cells");
        foreach (var (address, cell) in sheet.OrderedCells())
        {
            w.WritePropertyName(address.ToString());
            w.WriteStartObject();
            if (cell.Formula is not null) w.WriteString("f", cell.Formula);
            switch (cell.Value.Kind)
            {
                case CellValueKind.Number: w.WriteNumber("v", cell.Value.Number); break;
                case CellValueKind.Text: w.WriteString("v", cell.Value.Text); break;
                case CellValueKind.Boolean: w.WriteBoolean("v", cell.Value.Flag); break;
                case CellValueKind.Error:
                    w.WriteString("v", cell.Value.Text);
                    w.WriteBoolean("e", true);
                    break;
            }
            if (cell.Style != 0) w.WriteNumber("s", cell.Style);
            WriteExtra(w, cell.Extra);
            w.WriteEndObject();
        }
        w.WriteEndObject();
        WriteExtra(w, sheet.Extra);
        w.WriteEndObject();
    }

    private static void WriteLines(Utf8JsonWriter w, string property, SortedDictionary<int, LineInfo> lines, string sizeKey, Func<int, string> key)
    {
        if (lines.Count == 0) return;
        w.WriteStartObject(property);
        foreach (var (index, line) in lines)
        {
            w.WriteStartObject(key(index));
            if (line.Size is { } size) w.WriteNumber(sizeKey, size);
            if (line.Hidden) w.WriteBoolean("hidden", true);
            if (line.Style != 0) w.WriteNumber("s", line.Style);
            WriteExtra(w, line.Extra);
            w.WriteEndObject();
        }
        w.WriteEndObject();
    }

    // ---- reading ----

    /// <summary>An empty text is a new workbook with one empty sheet. Throws <see cref="WorkbookFormatException"/> with the reason.</summary>
    public static Workbook Read(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Workbook.CreateEmpty();
        if (text.Length > SpreadsheetLimits.MaxWorkbookChars)
            throw new WorkbookFormatException(SpreadsheetLimits.TooLong("The workbook", text.Length, SpreadsheetLimits.MaxWorkbookChars));
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 32 });
        }
        catch (JsonException e)
        {
            throw new WorkbookFormatException($"The workbook isn't valid JSON: {e.Message}");
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new WorkbookFormatException("The workbook must be a JSON object.");
            if (!root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String || format.GetString() != FormatName)
                throw new WorkbookFormatException($"This isn't a workbook (\"format\" must be \"{FormatName}\").");
            if (!root.TryGetProperty("version", out var version) || !version.TryGetInt32(out var v) || v < 1)
                throw new WorkbookFormatException("The workbook has no valid \"version\".");
            if (v > Version)
                throw new WorkbookFormatException($"This workbook is version {v}, but this build reads up to version {Version}. Update ObjectWorld to open it; it is left untouched.", isNewer: true);
            return ReadWorkbook(root);
        }
    }

    private static Workbook ReadWorkbook(JsonElement root)
    {
        var workbook = new Workbook();
        foreach (var p in root.EnumerateObject())
        {
            switch (p.Name)
            {
                case "format" or "version": break;
                case "names":
                    Require(p.Value, JsonValueKind.Object, "names");
                    foreach (var n in p.Value.EnumerateObject())
                    {
                        if (n.Name.Length is 0 or > 255) throw Fail($"The name \"{n.Name}\" must be 1 to 255 characters.");
                        if (n.Value.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(n.Value.GetString())) throw Fail($"The name {n.Name} must refer to a range as text.");
                        if (!workbook.Names.TryAdd(n.Name, n.Value.GetString()!)) throw Fail($"The name {n.Name} appears twice.");
                    }
                    break;
                case "styles":
                    Require(p.Value, JsonValueKind.Array, "styles");
                    workbook.Styles.Clear();
                    foreach (var s in p.Value.EnumerateArray()) workbook.Styles.Add(ReadStyle(s));
                    if (workbook.Styles.Count == 0) workbook.Styles.Add(new CellStyle());
                    break;
                case "sheets":
                    Require(p.Value, JsonValueKind.Array, "sheets");
                    var count = p.Value.GetArrayLength();
                    if (count > SpreadsheetLimits.MaxSheets) throw Fail(SpreadsheetLimits.TooMany("sheets", count, SpreadsheetLimits.MaxSheets));
                    foreach (var s in p.Value.EnumerateArray()) ReadSheet(workbook, s);
                    break;
                default:
                    workbook.Extra[p.Name] = ToNode(p.Value);
                    break;
            }
        }
        if (workbook.Sheets.Count == 0) throw Fail("The workbook has no sheets.");
        return workbook;
    }

    private static CellStyle ReadStyle(JsonElement element)
    {
        Require(element, JsonValueKind.Object, "a style");
        var style = new CellStyle();
        foreach (var p in element.EnumerateObject())
        {
            switch (p.Name)
            {
                case "bold": style.Bold = ReadBool(p); break;
                case "italic": style.Italic = ReadBool(p); break;
                case "underline": style.Underline = ReadBool(p); break;
                case "strike": style.Strike = ReadBool(p); break;
                case "wrap": style.Wrap = ReadBool(p); break;
                case "size": style.Size = ReadNumber(p, 1, 409); break;
                case "indent": style.Indent = (int)ReadNumber(p, 0, 250); break;
                case "color": style.Color = ReadString(p); break;
                case "fill": style.Fill = ReadString(p); break;
                case "numFmt": style.NumFmt = ReadString(p); break;
                case "align": style.Align = ReadString(p); break;
                case "valign": style.VAlign = ReadString(p); break;
                default: style.Extra[p.Name] = ToNode(p.Value); break;
            }
        }
        return style;
    }

    private static void ReadSheet(Workbook workbook, JsonElement element)
    {
        Require(element, JsonValueKind.Object, "a sheet");
        if (!element.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String) throw Fail("A sheet has no name.");
        Sheet sheet;
        try
        {
            sheet = workbook.AddSheet(nameElement.GetString()!);
        }
        catch (WorkbookException e)
        {
            throw Fail(e.Message);
        }
        foreach (var p in element.EnumerateObject())
        {
            switch (p.Name)
            {
                case "name": break;
                case "tab": sheet.TabColor = ReadString(p); break;
                case "hidden": sheet.Hidden = ReadBool(p); break;
                case "frozen":
                    Require(p.Value, JsonValueKind.Object, "frozen");
                    foreach (var f in p.Value.EnumerateObject())
                    {
                        if (f.Name == "rows") sheet.FrozenRows = (int)ReadNumber(f, 0, SpreadsheetLimits.MaxRows - 1);
                        else if (f.Name == "cols") sheet.FrozenColumns = (int)ReadNumber(f, 0, SpreadsheetLimits.MaxColumns - 1);
                        else throw Fail($"Sheet {sheet.Name}: unknown frozen key {f.Name}.");
                    }
                    break;
                case "cols": ReadLines(workbook, sheet, p.Value, sheet.Columns, "w", key => CellAddress.ParseColumn(key), "column"); break;
                case "rows": ReadLines(workbook, sheet, p.Value, sheet.Rows, "h", key => int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= SpreadsheetLimits.MaxRows ? n : 0, "row"); break;
                case "cells": ReadCells(workbook, sheet, p.Value); break;
                default: sheet.Extra[p.Name] = ToNode(p.Value); break;
            }
        }
    }

    private static void ReadLines(Workbook workbook, Sheet sheet, JsonElement element, SortedDictionary<int, LineInfo> into, string sizeKey, Func<string, int> parseKey, string what)
    {
        Require(element, JsonValueKind.Object, what + "s");
        foreach (var p in element.EnumerateObject())
        {
            var index = parseKey(p.Name);
            if (index == 0) throw Fail($"Sheet {sheet.Name}: \"{p.Name}\" is not a {what} inside the grid.");
            Require(p.Value, JsonValueKind.Object, what + " " + p.Name);
            var line = new LineInfo();
            foreach (var q in p.Value.EnumerateObject())
            {
                if (q.Name == sizeKey) line.Size = ReadNumber(q, 0, 10_000);
                else if (q.Name == "hidden") line.Hidden = ReadBool(q);
                else if (q.Name == "s") line.Style = ReadStyleNumber(workbook, q);
                else (line.Extra ??= new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal))[q.Name] = ToNode(q.Value);
            }
            if (!into.TryAdd(index, line)) throw Fail($"Sheet {sheet.Name}: {what} {p.Name} appears twice.");
        }
    }

    private static void ReadCells(Workbook workbook, Sheet sheet, JsonElement element)
    {
        Require(element, JsonValueKind.Object, "cells");
        foreach (var p in element.EnumerateObject())
        {
            if (!CellAddress.TryParse(p.Name, out var address) || p.Name.Contains('$') || p.Name != address.ToString())
                throw Fail($"Sheet {sheet.Name}: \"{p.Name}\" is not a cell inside the grid.");
            Require(p.Value, JsonValueKind.Object, "cell " + p.Name);
            var cell = new Cell();
            var isError = false;
            JsonElement? value = null;
            foreach (var q in p.Value.EnumerateObject())
            {
                switch (q.Name)
                {
                    case "v": value = q.Value; break;
                    case "f": cell.Formula = ReadString(q); break;
                    case "e": isError = ReadBool(q); break;
                    case "s": cell.Style = ReadStyleNumber(workbook, q); break;
                    default: (cell.Extra ??= new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal))[q.Name] = ToNode(q.Value); break;
                }
            }
            if (value is { } v)
            {
                cell.Value = v.ValueKind switch
                {
                    JsonValueKind.Number => CellValue.Of(v.GetDouble()),
                    JsonValueKind.String when isError => CellValue.Error(v.GetString()!),
                    JsonValueKind.String => CellValue.Of(v.GetString()!),
                    JsonValueKind.True => CellValue.Of(true),
                    JsonValueKind.False => CellValue.Of(false),
                    JsonValueKind.Null => CellValue.Empty,
                    _ => throw Fail($"Sheet {sheet.Name}, cell {p.Name}: \"v\" must be a number, text or true or false."),
                };
            }
            if (isError && cell.Value.Kind != CellValueKind.Error) throw Fail($"Sheet {sheet.Name}, cell {p.Name}: \"e\" needs an error text in \"v\".");
            try
            {
                if (sheet.Get(address) is not null) throw Fail($"Sheet {sheet.Name}: cell {p.Name} appears twice.");
                sheet.Set(address, cell);
            }
            catch (WorkbookException e)
            {
                throw Fail($"Sheet {sheet.Name}, cell {p.Name}: {e.Message}");
            }
        }
    }

    private static int ReadStyleNumber(Workbook workbook, JsonProperty p)
    {
        if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt32(out var n) || n < 0 || n >= workbook.Styles.Count)
            throw Fail($"Style number {p.Value} does not exist (there are {workbook.Styles.Count} styles). It must be written after \"styles\".");
        return n;
    }

    private static bool ReadBool(JsonProperty p) =>
        p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False ? p.Value.GetBoolean() : throw Fail($"\"{p.Name}\" must be true or false.");

    private static string ReadString(JsonProperty p) =>
        p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : throw Fail($"\"{p.Name}\" must be text.");

    private static double ReadNumber(JsonProperty p, double min, double max) =>
        p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetDouble(out var n) && n >= min && n <= max
            ? n : throw Fail($"\"{p.Name}\" must be a number from {min:0.##} to {max:0.##}.");

    private static void Require(JsonElement element, JsonValueKind kind, string what)
    {
        if (element.ValueKind != kind) throw Fail($"{what} must be a JSON {kind.ToString().ToLowerInvariant()}.");
    }

    private static JsonNode? ToNode(JsonElement element) => JsonNode.Parse(element.GetRawText());

    private static WorkbookFormatException Fail(string message) => new(message);
}
