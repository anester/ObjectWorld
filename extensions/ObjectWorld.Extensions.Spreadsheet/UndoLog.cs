namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>
/// Undo and redo for one workbook (Spec 37 §6). Each user action runs inside <see cref="Run"/>, which remembers the cells it touches
/// (before and after). A refusal in the middle of an action puts everything back, so a paste is all or nothing.
/// At least <see cref="SpreadsheetLimits.MinUndoSteps"/> steps are kept; older ones go when the log is over <see cref="SpreadsheetLimits.MaxUndoBytes"/>.
/// </summary>
public sealed class UndoLog
{
    private sealed class Change(Sheet sheet, CellAddress address, Cell? before)
    {
        public Sheet Sheet { get; } = sheet;
        public CellAddress Address { get; } = address;
        public Cell? Before { get; } = before;
        public Cell? After { get; set; }
    }

    private sealed class Step(List<Change> changes)
    {
        public List<Change> Changes { get; } = changes;
        public long Bytes { get; } = changes.Sum(c => 96L + Size(c.Before) + Size(c.After));
        private static long Size(Cell? c) => c is null ? 0 : 2L * ((c.Value.Text?.Length ?? 0) + (c.Formula?.Length ?? 0));
    }

    private readonly List<Step> _undo = [];
    private readonly List<Step> _redo = [];
    private List<Change>? _open;
    private readonly HashSet<(Sheet, CellAddress)> _seen = [];

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;

    /// <summary>Called before a cell changes, so its old state is known.</summary>
    public void Capture(Sheet sheet, CellAddress address)
    {
        if (_open is null || !_seen.Add((sheet, address))) return;
        _open.Add(new Change(sheet, address, sheet.Get(address)?.Clone()));
    }

    /// <summary>Runs one user action as one undo step. Nested calls join the outer step.</summary>
    public void Run(Action action)
    {
        if (_open is not null)
        {
            action();
            return;
        }
        _open = [];
        _seen.Clear();
        try
        {
            action();
        }
        catch
        {
            var failed = _open;
            _open = null;
            for (var i = failed.Count - 1; i >= 0; i--) Restore(failed[i].Sheet, failed[i].Address, failed[i].Before);
            throw;
        }
        var changes = _open;
        _open = null;
        foreach (var c in changes) c.After = c.Sheet.Get(c.Address)?.Clone();
        changes.RemoveAll(c => c.Before is null ? c.After is null || !c.After.IsStored : c.Before.SameAs(c.After));
        if (changes.Count == 0) return;
        _undo.Add(new Step(changes));
        _redo.Clear();
        long total = _undo.Sum(s => s.Bytes);
        while (_undo.Count > SpreadsheetLimits.MinUndoSteps && total > SpreadsheetLimits.MaxUndoBytes)
        {
            total -= _undo[0].Bytes;
            _undo.RemoveAt(0);
        }
    }

    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        var step = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        for (var i = step.Changes.Count - 1; i >= 0; i--) Restore(step.Changes[i].Sheet, step.Changes[i].Address, step.Changes[i].Before);
        _redo.Add(step);
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        var step = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        foreach (var c in step.Changes) Restore(c.Sheet, c.Address, c.After);
        _undo.Add(step);
        return true;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    private static void Restore(Sheet sheet, CellAddress address, Cell? cell)
    {
        if (cell is null || !cell.IsStored) sheet.Clear(address);
        else sheet.Set(address, cell.Clone());
    }
}
