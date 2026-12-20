using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>What the <c>Changed</c> event of a Spreadsheet tells (Spec 37.2.1): the sheet and the smallest range holding every cell that differs.</summary>
internal static class SheetChanges
{
    public static MapValue? Describe(ObjectSnapshot? previous, ObjectSnapshot current)
    {
        var after = current.GetProperty("workbook").AsString();
        var before = previous?.GetProperty("workbook").AsString();
        if (before == after) return null;
        Workbook? oldBook = null, newBook = null;
        try
        {
            newBook = after.Length == 0 ? Workbook.CreateEmpty() : WorkbookSerializer.Read(after);
            oldBook = before is null ? null : before.Length == 0 ? Workbook.CreateEmpty() : WorkbookSerializer.Read(before);
        }
        catch (Exception ex) when (ex is WorkbookFormatException or WorkbookException) { }
        string sheet = "", range = "";
        if (newBook is not null && oldBook is not null)
        {
            foreach (var s in newBook.Sheets)
            {
                var old = oldBook.FindSheet(s.Name);
                if (old is null) { (sheet, range) = (s.Name, ""); break; }
                var addresses = s.Cells.Select(c => c.Key).Concat(old.Cells.Select(c => c.Key)).Distinct()
                    .Where(a => !(s.Get(a)?.SameAs(old.Get(a)) ?? old.Get(a) is not { IsStored: true })).ToList();
                if (addresses.Count == 0) continue;
                if (sheet.Length > 0 && sheet != s.Name) { (sheet, range) = ("", ""); break; }
                var a1 = new CellAddress(addresses.Min(a => a.Row), addresses.Min(a => a.Column));
                var a2 = new CellAddress(addresses.Max(a => a.Row), addresses.Max(a => a.Column));
                sheet = s.Name;
                range = a1 == a2 ? a1.ToString() : $"{a1}:{a2}";
            }
        }
        return new MapValue(new Dictionary<string, WorldValue> { ["sheet"] = WorldValue.Of(sheet), ["range"] = WorldValue.Of(range) });
    }
}
