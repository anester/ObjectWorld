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

    private sealed class Effect(Action undo, Action redo, long bytes)
    {
        public Action Undo { get; } = undo;
        public Action Redo { get; } = redo;
        public long Bytes { get; } = bytes;
    }

    private sealed class Step(List<Change> changes, List<Effect> effects)
    {
        public List<Change> Changes { get; } = changes;
        public List<Effect> Effects { get; } = effects;
        public long Bytes { get; } = changes.Sum(c => 96L + Size(c.Before) + Size(c.After)) + effects.Sum(e => e.Bytes);
        private static long Size(Cell? c) => c is null ? 0 : 2L * ((c.Value.Text?.Length ?? 0) + (c.Formula?.Length ?? 0));
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Workbook, UndoLog> Logs = [];

    /// <summary>The log of a workbook (made on first use), shared by every view of it.</summary>
    public static UndoLog For(Workbook book) => Logs.GetValue(book, _ => new UndoLog());

    /// <summary>Raised after cells changed (an action, an undo or a redo), with the cells, so the formulas that read them can be worked out again.</summary>
    public event Action<IReadOnlyList<(Sheet Sheet, CellAddress Address)>>? Changed;

    /// <summary>True when the last undo or redo also changed something that isn't a cell (sheets, sizes, frozen panes).</summary>
    public bool LastStepHadEffects { get; private set; }

    private readonly List<Step> _undo = [];
    private readonly List<Step> _redo = [];
    private List<Change>? _open;
    private List<Effect> _effects = [];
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

    /// <summary>
    /// Records something that isn't a cell (row sizes, hidden lines, frozen panes) as part of the open step: how to take it back and how to do it again.
    /// Outside a step it is ignored (nothing to undo).
    /// </summary>
    public void Record(Action undo, Action redo, long bytes = 256)
    {
        if (_open is null) return;
        _effects.Add(new Effect(undo, redo, bytes));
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
        _effects = [];
        _seen.Clear();
        try
        {
            action();
        }
        catch
        {
            var failed = _open;
            var failedEffects = _effects;
            _open = null;
            for (var i = failedEffects.Count - 1; i >= 0; i--) failedEffects[i].Undo();
            for (var i = failed.Count - 1; i >= 0; i--) Restore(failed[i].Sheet, failed[i].Address, failed[i].Before);
            throw;
        }
        var changes = _open;
        var effects = _effects;
        _open = null;
        foreach (var c in changes) c.After = c.Sheet.Get(c.Address)?.Clone();
        changes.RemoveAll(c => c.Before is null ? c.After is null || !c.After.IsStored : c.Before.SameAs(c.After));
        if (changes.Count == 0 && effects.Count == 0) return;
        _undo.Add(new Step(changes, effects));
        _redo.Clear();
        Changed?.Invoke([.. changes.Select(c => (c.Sheet, c.Address))]);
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
        for (var i = step.Effects.Count - 1; i >= 0; i--) step.Effects[i].Undo();
        for (var i = step.Changes.Count - 1; i >= 0; i--) Restore(step.Changes[i].Sheet, step.Changes[i].Address, step.Changes[i].Before);
        _redo.Add(step);
        LastStepHadEffects = step.Effects.Count > 0;
        Changed?.Invoke([.. step.Changes.Select(c => (c.Sheet, c.Address))]);
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        var step = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        foreach (var c in step.Changes) Restore(c.Sheet, c.Address, c.After);
        foreach (var e in step.Effects) e.Redo();
        _undo.Add(step);
        LastStepHadEffects = step.Effects.Count > 0;
        Changed?.Invoke([.. step.Changes.Select(c => (c.Sheet, c.Address))]);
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
