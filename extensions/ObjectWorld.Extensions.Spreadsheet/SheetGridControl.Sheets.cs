using ObjectWorld.Extensions.Spreadsheet.Formulas;

namespace ObjectWorld.Extensions.Spreadsheet;

// Sheets of the workbook (Spec 37 §7): add, rename, delete, move, tab colour, hide. Each is one undo step, and formulas that name a sheet follow.
public sealed partial class SheetGridControl
{
    /// <summary>Raised when the list, names, order or visibility of the sheets changed (so the tabs are drawn again).</summary>
    public event Action? SheetsChanged;

    /// <summary>Raised by Ctrl+Page Up and Ctrl+Page Down: -1 or +1.</summary>
    public event Action<int>? SheetSwitchRequested;

    public Workbook Book => _sheet.Owner;

    private bool SheetStep(Action change)
    {
        Notice = null;
        if (ReadOnly) { Notice = "This sheet is read-only."; return false; }
        if (IsEditing && !Commit()) return false;
        try
        {
            Log.Run(change);
        }
        catch (WorkbookException ex)
        {
            Notice = ex.Message;
            return false;
        }
        CopyOutline = null;
        Engine.RecalculateAll();
        SheetsChanged?.Invoke();
        CellsChanged?.Invoke();
        InvalidateVisual();
        return true;
    }

    /// <summary>The first free name of the form Sheet2, Sheet3…</summary>
    public string NewSheetName()
    {
        for (var n = Book.Sheets.Count + 1; ; n++)
            if (Book.FindSheet("Sheet" + n) is null) return "Sheet" + n;
    }

    /// <summary>Adds a sheet (named <c>Sheet2</c> and so on when no name is given) at the end or before <paramref name="index"/>. Returns it, or null when refused.</summary>
    public Sheet? AddSheet(string? name = null, int? index = null)
    {
        Sheet? added = null;
        if (!SheetStep(() =>
        {
            var at = Math.Clamp(index ?? Book.Sheets.Count, 0, Book.Sheets.Count);
            var sheet = Book.AddSheet(name ?? NewSheetName(), at);
            added = sheet;
            Log.Record(() => Book.Sheets.Remove(sheet), () => Book.Sheets.Insert(Math.Min(at, Book.Sheets.Count), sheet));
        })) return null;
        return added;
    }

    public bool RenameSheet(Sheet sheet, string name)
    {
        var old = sheet.Name;
        if (name == old) return true;
        return SheetStep(() =>
        {
            Book.RenameSheet(sheet, name);
            Log.Record(() => sheet.Name = old, () => sheet.Name = name);
            FollowSheetName(old, name);
        });
    }

    /// <summary>
    /// Deletes a sheet. A sheet with filled cells is only deleted when <paramref name="confirmed"/> is true; otherwise it is refused with a
    /// <see cref="Notice"/> that says what would be lost, so the caller can ask. Formulas that pointed into it become #REF!.
    /// </summary>
    public bool DeleteSheet(Sheet sheet, bool confirmed = false)
    {
        if (Book.Sheets.Count == 1) { Notice = "A workbook needs at least one sheet."; return false; }
        if (sheet.CellCount > 0 && !confirmed)
        {
            Notice = $"Sheet {sheet.Name} has {sheet.CellCount:N0} filled cells. Delete it again to confirm.";
            return false;
        }
        return SheetStep(() =>
        {
            var at = Book.Sheets.IndexOf(sheet);
            Book.RemoveSheet(sheet);
            Log.Record(() => Book.Sheets.Insert(Math.Min(at, Book.Sheets.Count), sheet), () => Book.Sheets.Remove(sheet));
            FollowSheetName(sheet.Name, null);
        });
    }

    public bool MoveSheet(Sheet sheet, int newIndex)
    {
        var from = Book.Sheets.IndexOf(sheet);
        newIndex = Math.Clamp(newIndex, 0, Book.Sheets.Count - 1);
        if (from < 0 || from == newIndex) return false;
        return SheetStep(() =>
        {
            Book.Sheets.RemoveAt(from);
            Book.Sheets.Insert(newIndex, sheet);
            Log.Record(() => { Book.Sheets.Remove(sheet); Book.Sheets.Insert(from, sheet); }, () => { Book.Sheets.Remove(sheet); Book.Sheets.Insert(newIndex, sheet); });
        });
    }

    public bool SetTabColor(Sheet sheet, string? color)
    {
        var old = sheet.TabColor;
        if (old == color) return true;
        return SheetStep(() =>
        {
            sheet.TabColor = color;
            Log.Record(() => sheet.TabColor = old, () => sheet.TabColor = color);
        });
    }

    /// <summary>Hides or shows a sheet. The last visible sheet can't be hidden.</summary>
    public bool SetSheetHidden(Sheet sheet, bool hidden)
    {
        if (sheet.Hidden == hidden) return true;
        if (hidden && Book.Sheets.Count(s => !s.Hidden) <= 1) { Notice = "A workbook needs at least one visible sheet."; return false; }
        return SheetStep(() =>
        {
            sheet.Hidden = hidden;
            Log.Record(() => sheet.Hidden = !hidden, () => sheet.Hidden = hidden);
        });
    }

    /// <summary>Rewrites formulas and defined names for a sheet that was renamed (<paramref name="newName"/>) or deleted (null).</summary>
    private void FollowSheetName(string oldName, string? newName)
    {
        (FormulaReference, FormulaReference?)? Move(FormulaReference first, FormulaReference? second, string ownSheet)
        {
            if (!string.Equals(first.Sheet ?? ownSheet, oldName, StringComparison.OrdinalIgnoreCase)) return (first, second);
            if (newName is null) return null;
            // a reference without a sheet name belongs to the sheet it is written on, so it stays as it is when that sheet is the renamed one
            if (first.Sheet is null) return (first, second);
            return (first with { Sheet = newName }, second is { } s ? s with { Sheet = newName } : null);
        }
        foreach (var sheet in Book.Sheets)
            foreach (var (address, cell) in sheet.Cells.ToList())
            {
                if (cell.Formula is not { } formula) continue;
                var rewritten = FormulaReferences.Rewrite(formula, (first, second) => Move(first, second, sheet.Name));
                if (rewritten == formula) continue;
                var copy = cell.Clone();
                copy.Formula = rewritten;
                Put(sheet, address, copy);
            }
        var before = Book.Names.ToDictionary(n => n.Key, n => n.Value);
        var changed = false;
        foreach (var (name, target) in before)
        {
            var rewritten = FormulaReferences.Rewrite(target, (first, second) => Move(first, second, ""));
            if (rewritten == target) continue;
            Book.Names[name] = rewritten;
            changed = true;
        }
        if (!changed) return;
        var after = Book.Names.ToDictionary(n => n.Key, n => n.Value);
        void Set(Dictionary<string, string> names)
        {
            Book.Names.Clear();
            foreach (var (k, v) in names) Book.Names[k] = v;
        }
        Log.Record(() => Set(before), () => Set(after));
    }
}
