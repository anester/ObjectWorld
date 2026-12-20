using System.Text;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>Spec 40.10: the file side of xlsx import and export, kept apart from the view so tests can call it.</summary>
public static class XlsxFiles
{
    /// <summary>Writes to a temporary name beside the target, then moves it over the target, so a failure never leaves a half-written file.</summary>
    public static void WriteAtomically(string path, byte[] bytes)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>The workbook, or just <paramref name="only"/> of it, as xlsx bytes. A one-sheet export keeps the styles and names it needs by copying the sheet into a fresh workbook.</summary>
    public static byte[] Export(Workbook book, Sheet? only = null)
    {
        if (only is null) return Xlsx.Write(book);
        var single = new Workbook();
        AddCopy(single, only, only.Name);
        foreach (var (name, text) in book.Names) single.Names[name] = text;
        return Xlsx.Write(single);
    }

    /// <summary>
    /// Copies the sheets of <paramref name="source"/> into <paramref name="target"/> after its own. A name already taken gets " (2)" and so on.
    /// Formulas that point at a renamed sheet keep the old name. Returns the names the sheets got.
    /// </summary>
    public static List<string> AddSheets(Workbook target, Workbook source)
    {
        var added = new List<string>();
        foreach (var sheet in source.Sheets)
        {
            var name = sheet.Name;
            for (var n = 2; target.FindSheet(name) is not null; n++)
            {
                var suffix = $" ({n})";
                name = sheet.Name[..Math.Min(sheet.Name.Length, SpreadsheetLimits.MaxSheetNameChars - suffix.Length)] + suffix;
            }
            AddCopy(target, sheet, name);
            added.Add(name);
        }
        foreach (var (name, text) in source.Names) target.Names.TryAdd(name, text);
        return added;
    }

    private static void AddCopy(Workbook target, Sheet from, string name)
    {
        var sheet = target.AddSheet(name);
        sheet.TabColor = from.TabColor;
        sheet.Hidden = from.Hidden;
        sheet.FrozenRows = from.FrozenRows;
        sheet.FrozenColumns = from.FrozenColumns;
        int Style(int index) => index == 0 ? 0 : target.InternStyle(from.Owner.Styles[index]);
        foreach (var (index, line) in from.Columns) sheet.Columns[index] = new LineInfo { Size = line.Size, Hidden = line.Hidden, Style = Style(line.Style) };
        foreach (var (index, line) in from.Rows) sheet.Rows[index] = new LineInfo { Size = line.Size, Hidden = line.Hidden, Style = Style(line.Style) };
        foreach (var (address, cell) in from.OrderedCells())
        {
            var copy = cell.Clone();
            copy.Style = Style(cell.Style);
            sheet.Set(address, copy);
        }
    }

    /// <summary>The text the report dialog shows and copies.</summary>
    public static string Describe(string fileName, XlsxReport report, string how)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{fileName}: {how}.");
        sb.AppendLine($"{report.Sheets} sheets, {report.Cells:N0} cells, {report.Formulas:N0} formulas.");
        sb.AppendLine(report.KeptAsValues.Count == 0 ? "Every formula was carried over." : "Kept as plain values (formulas this app can't calculate):");
        foreach (var kept in report.KeptAsValues.Take(20)) sb.AppendLine("  " + kept);
        if (report.KeptAsValues.Count > 20) sb.AppendLine($"  and {report.KeptAsValues.Count - 20} more");
        sb.AppendLine(report.Skipped.Count == 0 ? "Nothing was skipped." : "Skipped: " + string.Join("; ", report.Skipped.Distinct()) + ".");
        return sb.ToString().TrimEnd();
    }
}
