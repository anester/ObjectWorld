using System.Globalization;
using ObjectWorld.Extensions.Spreadsheet.Formulas;

namespace ObjectWorld.Extensions.Spreadsheet;

// Defined names and the formula editing aids (Spec 37 part 1 §6): a name for a cell or range, F4 to cycle a reference, pointing at cells.
public sealed partial class SheetGridControl
{
    /// <summary>Why a name can't be used (letters, digits, _ and .; not like a cell; 255 characters at most; unique), or null when it can.</summary>
    public static string? NameProblem(string name, Workbook book)
    {
        if (string.IsNullOrEmpty(name)) return "A name can't be empty.";
        if (name.Length > 255) return "A name is at most 255 characters.";
        if (!(char.IsLetter(name[0]) || name[0] == '_')) return "A name starts with a letter or _.";
        if (name.Any(c => !(char.IsLetterOrDigit(c) || c is '_' or '.'))) return "A name has letters, digits, _ and . only.";
        if (CellAddress.TryParse(name, out _) || name.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || name.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
            return "A name can't look like a cell.";
        if (book.Names.Keys.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase))) return $"There is already a name {name}.";
        return null;
    }

    /// <summary>The text a name stores for the selection: <c>Sheet1!$B$1</c> or <c>Sheet1!$A$1:$B$2</c>.</summary>
    public string SelectionTarget()
    {
        var r = Selection.Last;
        var from = $"${CellAddress.ColumnName(r.FirstColumn)}${r.FirstRow}";
        var to = $"${CellAddress.ColumnName(r.LastColumn)}${r.LastRow}";
        return FormulaReferences.QuoteSheet(_sheet.Name) + "!" + (r.IsSingleCell ? from : from + ":" + to);
    }

    /// <summary>Gives the selection a name (typed over its address in the name box). Refused with a reason in <see cref="Notice"/>.</summary>
    public bool DefineName(string name)
    {
        Notice = null;
        if (ReadOnly) { Notice = "This sheet is read-only."; return false; }
        if (Selection.Ranges.Count != 1 || Selection.Last.IsWholeColumns || Selection.Last.IsWholeRows) { Notice = "Select one block of cells to name."; return false; }
        if (NameProblem(name, Book) is { } problem) { Notice = problem; return false; }
        return NamesStep(() => Book.Names[name] = SelectionTarget());
    }

    public bool DeleteName(string name)
    {
        if (!Book.Names.ContainsKey(name)) return false;
        return NamesStep(() => Book.Names.Remove(name));
    }

    private bool NamesStep(Action change)
    {
        if (IsEditing && !Commit()) return false;
        var before = Book.Names.ToDictionary(n => n.Key, n => n.Value);
        Log.Run(() =>
        {
            change();
            var after = Book.Names.ToDictionary(n => n.Key, n => n.Value);
            void Set(Dictionary<string, string> names)
            {
                Book.Names.Clear();
                foreach (var (k, v) in names) Book.Names[k] = v;
            }
            Log.Record(() => Set(before), () => Set(after));
        });
        Engine.RecalculateAll();
        CellsChanged?.Invoke();
        InvalidateVisual();
        return true;
    }

    /// <summary>The place a name refers to, or null when it isn't a name or its sheet is gone.</summary>
    public (Sheet Sheet, CellRange Range)? NameTargetOf(string name)
    {
        if (!Book.Names.TryGetValue(name, out var text) && Book.Names.FirstOrDefault(n => n.Key.Equals(name, StringComparison.OrdinalIgnoreCase)) is { Key: not null } found) text = found.Value;
        else if (text is null) return null;
        if (!FormulaParser.TryParse(text, out var node, out _)) return null;
        switch (node)
        {
            case RefNode r when Book.FindSheet(r.Sheet ?? _sheet.Name) is { } s:
                return (s, new CellRange(new CellAddress(r.Row, r.Column), new CellAddress(r.Row, r.Column)));
            case RangeNode r when Book.FindSheet(r.Sheet ?? _sheet.Name) is { } s:
                return (s, new CellRange(new CellAddress(r.From.Row, r.From.Column), new CellAddress(r.To.Row, r.To.Column)));
            default: return null;
        }
    }

    // ---- F4 and pointing while a formula is edited ----

    /// <summary>F4: the reference at the caret goes A1, $A$1, A$1, $A1, A1…</summary>
    public bool CycleReference()
    {
        if (!IsEditing || !EditText.StartsWith('=')) return false;
        var text = EditText;
        var caret = EditCaret;
        // the reference that ends at, or contains, the caret
        var start = Math.Min(caret, text.Length);
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '$')) start--;
        var end = Math.Min(caret, text.Length);
        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '$')) end++;
        var token = text[start..end];
        if (!FormulaParser.TryParse(token, out var node, out _) || node is not RefNode r) return false;
        var next = (r.ColumnAbsolute, r.RowAbsolute) switch
        {
            (false, false) => r with { ColumnAbsolute = true, RowAbsolute = true },
            (true, true) => r with { ColumnAbsolute = false, RowAbsolute = true },
            (false, true) => r with { ColumnAbsolute = true, RowAbsolute = false },
            _ => r with { ColumnAbsolute = false, RowAbsolute = false },
        };
        var written = FormulaWriter.Write(next);
        EditText = text[..start] + written + text[end..];
        EditCaret = start + written.Length;
        _pointLength = 0;
        InvalidateVisual();
        EditChanged?.Invoke();
        return true;
    }

    private int _pointStart;
    private int _pointLength;
    private CellAddress _pointAnchor;
    private CellAddress _pointLast;

    /// <summary>True when a cell clicked now would be added to the formula: the caret is after an operator, an opening bracket, a comma or a cell just pointed at.</summary>
    public bool CanPoint
    {
        get
        {
            if (!IsEditing || !EditText.StartsWith('=')) return false;
            if (_pointLength > 0 && EditCaret == _pointStart + _pointLength) return true;
            var before = EditCaret == 0 ? '\0' : EditText[EditCaret - 1];
            return before is '=' or '+' or '-' or '*' or '/' or '^' or '&' or '<' or '>' or '(' or ',' or ' ' or ':' && before != '\0';
        }
    }

    /// <summary>Puts the cell (or range) into the formula at the caret, replacing the one pointed at a moment ago.</summary>
    public void PointAt(CellAddress cell, CellAddress? other = null)
    {
        if (!CanPoint) return;
        var range = other is { } o ? new CellRange(cell, o) : new CellRange(cell, cell);
        var sheetPrefix = ReferenceEquals(_pointSheet, _sheet) || _pointSheet is null ? "" : FormulaReferences.QuoteSheet(_sheet.Name) + "!";
        var text = sheetPrefix + (range.IsSingleCell ? new CellAddress(range.FirstRow, range.FirstColumn).ToString() : $"{new CellAddress(range.FirstRow, range.FirstColumn)}:{new CellAddress(range.LastRow, range.LastColumn)}");
        if (_pointLength > 0 && EditCaret == _pointStart + _pointLength) EditText = EditText.Remove(_pointStart, _pointLength);
        else _pointStart = EditCaret;
        EditText = EditText.Insert(_pointStart, text);
        _pointLength = text.Length;
        EditCaret = _pointStart + _pointLength;
        _pointAnchor = cell;
        _pointLast = other ?? cell;
        EditError = null;
        InvalidateVisual();
        EditChanged?.Invoke();
    }

    private Sheet? _pointSheet;

    /// <summary>Arrow keys while pointing: the pointed cell moves (starting from the cell being edited).</summary>
    private bool PointMove(int dRow, int dColumn, bool extend)
    {
        if (!CanPoint) return false;
        if (extend && _pointLength > 0)
        {
            // Shift+arrow grows the range from the cell first pointed at.
            PointAt(_pointAnchor, GridNavigator.Step(_pointLast, dRow, dColumn));
            return true;
        }
        var from = _pointLength > 0 ? _pointLast : Selection.Active;
        PointAt(GridNavigator.Step(from, dRow, dColumn));
        return true;
    }

    /// <summary>The references of the formula being edited, as the ranges to outline (each its own colour).</summary>
    public IReadOnlyList<CellRange> EditedReferences()
    {
        if (!IsEditing || !EditText.StartsWith('=')) return [];
        // a formula still being typed is usually missing its closing brackets
        FormulaNode? node = null;
        for (var close = 0; close <= 4 && node is null; close++)
            if (FormulaParser.TryParse(EditText[1..] + new string(')', close), out var parsed, out _)) node = parsed;
        if (node is null) return [];
        var result = new List<CellRange>();
        void Visit(FormulaNode n, int depth)
        {
            if (depth > FormulaParser.MaxDepth + 4) return;
            switch (n)
            {
                case RefNode r when r.Sheet is null || string.Equals(r.Sheet, _sheet.Name, StringComparison.OrdinalIgnoreCase): result.Add(new CellRange(new CellAddress(r.Row, r.Column), new CellAddress(r.Row, r.Column))); break;
                case RangeNode r when r.Sheet is null || string.Equals(r.Sheet, _sheet.Name, StringComparison.OrdinalIgnoreCase): result.Add(new CellRange(new CellAddress(r.From.Row, r.From.Column), new CellAddress(r.To.Row, r.To.Column))); break;
                case UnaryNode u: Visit(u.Operand, depth + 1); break;
                case BinaryNode b: Visit(b.Left, depth + 1); Visit(b.Right, depth + 1); break;
                case CallNode c: foreach (var a in c.Arguments) Visit(a, depth + 1); break;
            }
        }
        Visit(node, 0);
        return result;
    }
}
