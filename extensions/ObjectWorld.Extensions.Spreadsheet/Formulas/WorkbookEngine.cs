namespace ObjectWorld.Extensions.Spreadsheet.Formulas;

/// <summary>A cell of a workbook, told apart from the same address on another sheet.</summary>
public readonly record struct CellKey(Sheet Sheet, CellAddress Address);

/// <summary>
/// Keeps the values of a workbook's formulas up to date (Spec 37 part 1 §3). It remembers which cells and ranges every formula reads, so when a cell
/// changes only the cells that depend on it are worked out again, each after the cells it reads. A formula that depends on itself
/// shows <c>#CIRCULAR!</c>, and so does every cell in the loop. The cells are walked from a work list, never by recursion, so a chain of
/// any length can't overflow the stack.
/// </summary>
public sealed class WorkbookEngine : ICellSource
{
    public const int MaxChainDepth = 10_000;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Workbook, WorkbookEngine> Engines = [];

    private sealed class Info
    {
        public required string Text { get; init; }
        public FormulaNode? Node { get; init; }
        public string? Problem { get; init; }
        public List<CellKey> Cells { get; } = [];
        public List<RangeArea> Ranges { get; } = [];
        public bool Volatile { get; set; }
    }

    private readonly Workbook _book;
    private readonly Dictionary<CellKey, Info> _formulas = [];
    private readonly Dictionary<CellKey, HashSet<CellKey>> _readers = [];       // cell -> formulas that read exactly that cell
    private readonly Dictionary<Sheet, List<(RangeArea Area, CellKey Reader)>> _rangeReaders = [];
    private readonly Dictionary<CellKey, string> _messages = [];
    private readonly Random _random = new();

    private WorkbookEngine(Workbook book)
    {
        _book = book;
        UndoLog.For(book).Changed += OnChanged;
    }

    /// <summary>The engine of a workbook (made on first use). Call <see cref="RecalculateAll"/> once after loading.</summary>
    public static WorkbookEngine For(Workbook book) => Engines.GetValue(book, b => new WorkbookEngine(b));

    /// <summary>Replaceable so tests can pin the date and time.</summary>
    public Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    /// <summary>Raised after values were worked out again (the owner redraws and saves).</summary>
    public event Action? Recalculated;

    public int FormulaCount => _formulas.Count;

    /// <summary>What is wrong with the formula in a cell that shows an error, or null.</summary>
    public string? MessageFor(Sheet sheet, CellAddress address) => _messages.GetValueOrDefault(new CellKey(sheet, address));

    // ---- ICellSource ----

    public CellValue ValueAt(Sheet sheet, CellAddress address) => sheet.Get(address)?.Value ?? CellValue.Empty;
    public IEnumerable<KeyValuePair<CellAddress, Cell>> StoredCells(Sheet sheet) => sheet.Cells;
    public Sheet? FindSheet(string name) => _book.FindSheet(name);
    public string? NameTarget(string name) => _book.Names.TryGetValue(name, out var target) ? target : null;

    // ---- keeping up with changes ----

    private void OnChanged(IReadOnlyList<(Sheet Sheet, CellAddress Address)> changed)
    {
        var seeds = new HashSet<CellKey>();
        foreach (var (sheet, address) in changed)
        {
            var key = new CellKey(sheet, address);
            Forget(key);
            if (sheet.Get(address)?.Formula is { } text) Register(key, text);
            seeds.Add(key);
        }
        Calculate(seeds);
    }

    /// <summary>Works every formula out again (after loading, or when sheets or names changed).</summary>
    public void RecalculateAll()
    {
        _formulas.Clear();
        _readers.Clear();
        _rangeReaders.Clear();
        _messages.Clear();
        var seeds = new HashSet<CellKey>();
        foreach (var sheet in _book.Sheets)
            foreach (var (address, cell) in sheet.Cells)
                if (cell.Formula is { } text)
                {
                    var key = new CellKey(sheet, address);
                    Register(key, text);
                    seeds.Add(key);
                }
        Calculate(seeds);
    }

    private void Forget(CellKey key)
    {
        if (!_formulas.Remove(key, out var info)) return;
        foreach (var read in info.Cells)
            if (_readers.TryGetValue(read, out var set) && set.Remove(key) && set.Count == 0) _readers.Remove(read);
        foreach (var area in info.Ranges)
            if (_rangeReaders.TryGetValue(area.Sheet, out var list)) list.RemoveAll(e => e.Reader == key && ReferenceEquals(e.Area, area));
        _messages.Remove(key);
    }

    private void Register(CellKey key, string text)
    {
        Info info;
        if (FormulaParser.TryParse(text, out var node, out var problem)) info = new Info { Text = text, Node = node };
        else info = new Info { Text = text, Problem = problem };
        if (info.Node is not null) Collect(info.Node, key.Sheet, info, 0);
        _formulas[key] = info;
        foreach (var read in info.Cells)
        {
            if (!_readers.TryGetValue(read, out var set)) _readers[read] = set = [];
            set.Add(key);
        }
        foreach (var area in info.Ranges)
        {
            if (!_rangeReaders.TryGetValue(area.Sheet, out var list)) _rangeReaders[area.Sheet] = list = [];
            list.Add((area, key));
        }
    }

    private void Collect(FormulaNode node, Sheet own, Info info, int depth)
    {
        if (depth > FormulaParser.MaxDepth + 8) return;
        switch (node)
        {
            case RefNode r:
                if (SheetOf(r.Sheet, own) is { } sheet) info.Cells.Add(new CellKey(sheet, new CellAddress(r.Row, r.Column)));
                break;
            case RangeNode r:
                if (SheetOf(r.Sheet, own) is { } rangeSheet)
                    info.Ranges.Add(new RangeArea(rangeSheet, Math.Min(r.From.Row, r.To.Row), Math.Min(r.From.Column, r.To.Column), Math.Max(r.From.Row, r.To.Row), Math.Max(r.From.Column, r.To.Column)));
                break;
            case NameNode n:
                if (NameTarget(n.Name) is { } target && FormulaParser.TryParse(target, out var named, out _) && named is RefNode or RangeNode) Collect(named, own, info, depth + 1);
                break;
            case UnaryNode u: Collect(u.Operand, own, info, depth + 1); break;
            case BinaryNode b: Collect(b.Left, own, info, depth + 1); Collect(b.Right, own, info, depth + 1); break;
            case CallNode c:
                if (FunctionTable.IsVolatile(c.Name)) info.Volatile = true;
                foreach (var a in c.Arguments) Collect(a, own, info, depth + 1);
                break;
        }
    }

    private Sheet? SheetOf(string? name, Sheet own) => name is null ? own : _book.FindSheet(name);

    // ---- working values out ----

    private void Calculate(HashSet<CellKey> seeds)
    {
        // every formula that reads a seed, and so on; plus the formulas that change by themselves (TODAY, RAND)
        var dirty = new HashSet<CellKey>();
        var work = new Stack<CellKey>();
        foreach (var seed in seeds) work.Push(seed);
        foreach (var (key, info) in _formulas)
            if (info.Volatile) work.Push(key);
        var edges = new Dictionary<CellKey, List<CellKey>>();
        var visited = new HashSet<CellKey>();
        while (work.Count > 0)
        {
            var key = work.Pop();
            if (!visited.Add(key)) continue;
            if (_formulas.ContainsKey(key)) dirty.Add(key);
            var readers = ReadersOf(key);
            if (readers.Count > 0) edges[key] = readers;
            foreach (var reader in readers) work.Push(reader);
        }
        if (dirty.Count == 0)
        {
            Recalculated?.Invoke();
            return;
        }

        var inbound = dirty.ToDictionary(k => k, _ => 0);
        foreach (var (from, to) in edges)
        {
            if (!dirty.Contains(from)) continue;   // a plain value that changed holds nobody up
            foreach (var reader in to)
                if (inbound.ContainsKey(reader)) inbound[reader]++;
        }
        var ready = new Queue<CellKey>(inbound.Where(e => e.Value == 0).Select(e => e.Key));
        var depth = dirty.ToDictionary(k => k, _ => 1);
        var done = 0;
        while (ready.Count > 0)
        {
            var key = ready.Dequeue();
            done++;
            Evaluate(key, depth[key]);
            if (!edges.TryGetValue(key, out var readers)) continue;
            foreach (var reader in readers)
            {
                if (!inbound.ContainsKey(reader)) continue;
                depth[reader] = Math.Max(depth[reader], depth[key] + 1);
                if (--inbound[reader] == 0) ready.Enqueue(reader);
            }
        }
        if (done < dirty.Count)
        {
            // what's left reads itself, directly or round a loop (or reads such a cell)
            foreach (var key in inbound.Where(e => e.Value > 0).Select(e => e.Key).ToList())
                SetResult(key, CellValue.Error(ErrorCodes.Circular), $"{Describe(key)} is part of a circular reference, or reads one");
        }
        Recalculated?.Invoke();
    }

    private List<CellKey> ReadersOf(CellKey key)
    {
        var result = new List<CellKey>();
        if (_readers.TryGetValue(key, out var direct)) result.AddRange(direct);
        if (_rangeReaders.TryGetValue(key.Sheet, out var ranges))
            foreach (var (area, reader) in ranges)
                if (key.Address.Row >= area.FirstRow && key.Address.Row <= area.LastRow && key.Address.Column >= area.FirstColumn && key.Address.Column <= area.LastColumn)
                    result.Add(reader);
        return result;
    }

    private string Describe(CellKey key) => $"{(_book.Sheets.Count > 1 ? key.Sheet.Name + "!" : "")}{key.Address}";

    private void Evaluate(CellKey key, int chain)
    {
        if (!_formulas.TryGetValue(key, out var info)) return;
        if (info.Node is null)
        {
            SetResult(key, CellValue.Error(ErrorCodes.Name), $"The formula can't be read: {info.Problem}");
            return;
        }
        if (chain > MaxChainDepth)
        {
            SetResult(key, CellValue.Error(ErrorCodes.Num), $"A chain of more than {MaxChainDepth:N0} formulas reading each other is too long to work out");
            return;
        }
        var evaluator = new Evaluator(this, key.Sheet, key.Address, Clock, _random);
        var value = evaluator.Evaluate(info.Node, out var message);
        SetResult(key, value, message);
    }

    private void SetResult(CellKey key, CellValue value, string? message)
    {
        if (key.Sheet.Get(key.Address) is { } cell) cell.Value = value;
        if (message is null || value.Kind != CellValueKind.Error) _messages.Remove(key);
        else _messages[key] = $"{Describe(key)}: {message}";
    }
}
