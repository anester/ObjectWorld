using System.Text.RegularExpressions;

namespace ObjectWorld.Extensibility.Sql;

/// <summary>Which row: its table, and the exact values of the table's key columns in order. Lives in memory only.</summary>
public sealed record RecordKey(DataMapTableRef Table, IReadOnlyList<SqlExactValue> Values)
{
    public string Text => string.Join(", ", Values.Select(v => v.Text));

    public bool Equals(RecordKey? other) => other is not null && Table == other.Table && Values.SequenceEqual(other.Values);

    public override int GetHashCode() => Values.Aggregate(Table.GetHashCode(), HashCode.Combine);

    public override string ToString() => $"{Table.Name} {Text}";
}

/// <summary>What a value points at.</summary>
/// <param name="Label">The label of the row; null when it has none, or isn't there.</param>
/// <param name="Key">The row, to open it; null when it isn't there or has no key.</param>
/// <param name="IsMissing">The value is there, but no row has it.</param>
public sealed record RecordLink(MappedStep Step, string? Label, RecordKey? Key, bool IsMissing);

public sealed record RecordCell(SqlColumnInfo Column, SqlExactValue? Value, IReadOnlyList<RecordLink> Links)
{
    public string Text => Value?.Text ?? "";
}

/// <summary>One row, with the labels of what it points at.</summary>
/// <param name="Table">Null for a row of the user's own query.</param>
/// <param name="Way">Columns of tables on the way to it, with their table's title.</param>
/// <param name="Times">How often a path led to it.</param>
public sealed record RecordRow(MappedTable? Table, RecordKey? Key, string? Label, IReadOnlyList<RecordCell> Cells, IReadOnlyList<(string Title, RecordCell Cell)> Way, int Times = 1)
{
    /// <summary>What to call it: "A-1042", or its key.</summary>
    public string DisplayLabel => string.IsNullOrWhiteSpace(Label) ? Key?.Text ?? "?" : Label;
}

public sealed record RecordRows(IReadOnlyList<RecordRow> Rows, bool Truncated);

/// <summary>A built query together with how to read its rows.</summary>
public sealed class RecordQuery
{
    private readonly Func<SqlRowSet, RecordRows> _read;

    internal RecordQuery(SqlSelect select, SqlSelect count, Func<SqlRowSet, RecordRows> read) => (Select, CountSelect, _read) = (select, count, read);

    public SqlSelect Select { get; }

    /// <summary>Counts the rows, without the limit and without the labels.</summary>
    public SqlSelect CountSelect { get; }

    public RecordRows Read(SqlRowSet rows) => _read(rows);
}

/// <summary>
/// Builds the queries of an investigation from a mapped database (Spec 44 §3 and §4). Labels come with their rows, by joins in the
/// same query. It knows no database, and runs nothing.
/// </summary>
public sealed partial class RecordQueries(MappedDatabase database)
{
    /// <summary>Links whose labels are fetched with a row; a table with more shows the rest without.</summary>
    public const int MaxLabelJoins = 40;

    public MappedDatabase Database { get; } = database;

    // Records

    /// <summary>One row, by its key.</summary>
    public RecordQuery Record(RecordKey key)
    {
        var table = Table(key.Table);
        return new Builder(Database, table, []) { Conditions = KeyConditions(table, key), Limit = 1, WithBinary = true }.Build();
    }

    /// <summary>Several rows by their keys, which must have one column.</summary>
    public RecordQuery Records(IReadOnlyList<RecordKey> keys)
    {
        var table = Table(keys[0].Table);
        if (table.Key.Count != 1)
            throw new InvalidOperationException("Rows with a key of several columns are read one by one.");
        return new Builder(Database, table, []) { Conditions = [new(0, table.Key[0], SqlComparison.Equal, [.. keys.Select(k => k.Values[0])])], Limit = keys.Count }.Build();
    }

    private MappedTable Table(DataMapTableRef table) => Database.Find(table) ?? throw new InvalidOperationException($"{table} isn't in the map, or not in this database.");

    /// <summary>A key from texts, e.g. of a script or of the same record in another database.</summary>
    /// <exception cref="FormatException">A value doesn't fit its column.</exception>
    public RecordKey ParseKey(DataMapTableRef table, IReadOnlyList<string> values)
    {
        var mapped = Table(table);
        if (mapped.Key.Count == 0)
            throw new FormatException($"{mapped.Title} has no key, so its rows can't be opened. Choose its key columns in the map.");
        if (mapped.Key.Count != values.Count)
            throw new FormatException($"The key of {mapped.Title} is {string.Join(", ", mapped.Key.Select(k => k.Name))}: {mapped.Key.Count} value{(mapped.Key.Count == 1 ? "" : "s")}, not {values.Count}.");
        return new RecordKey(table, [.. mapped.Key.Select((c, i) => SqlExactValue.Parse(Database.Dialect, c, values[i]))]);
    }

    private static List<SqlCondition> KeyConditions(MappedTable table, RecordKey key) =>
        table.Key.Count == 0 || table.Key.Count != key.Values.Count
            ? throw new InvalidOperationException($"{table.Title} has no key, so its rows can't be opened. Choose its key columns in the map.")
            : [.. table.Key.Select((c, i) => new SqlCondition(0, c, SqlComparison.Equal, key.Values[i]) { Parameter = ParameterName(c.Name) })];

    /// <summary>A column's name as people can write it after an @.</summary>
    public static string ParameterName(string column)
    {
        var name = NotInNames().Replace(column, "_");
        return name.Length == 0 || char.IsAsciiDigit(name[0]) ? "k_" + name : name;
    }

    [GeneratedRegex("[^A-Za-z0-9_]")]
    private static partial Regex NotInNames();

    // Starting points

    /// <summary>Rows found by a starting point's columns. A box with several values finds rows with any of them.</summary>
    /// <param name="values">The text of each box, by its name.</param>
    /// <exception cref="FormatException">A value is missing, or doesn't fit its column; the message says which.</exception>
    public RecordQuery Lookup(DataMapStart start, IReadOnlyDictionary<string, IReadOnlyList<string>> values, int limit)
    {
        var table = Table(start.Table);
        var conditions = new List<SqlCondition>();
        foreach (var box in start.Boxes)
        {
            var texts = Texts(box, values);
            if (texts.Count == 0)
                continue;
            var column = table.Column(box.Name) ?? throw new FormatException($"{table.Title} has no column {box.Name}.");
            conditions.Add(new(0, column, SqlComparison.Equal, [.. texts.Select(t => SqlExactValue.Parse(Database.Dialect, column, t))]));
        }
        return conditions.Count == 0
            ? throw new FormatException("Fill in at least one box.")
            : new Builder(Database, table, []) { Conditions = conditions, Limit = limit, Order = KeyOrder(table, 0) }.Build();
    }

    /// <summary>The parameters of a starting point's own query, one for each box; an empty one is NULL.</summary>
    public IReadOnlyList<(string Name, SqlColumnInfo Column, object? Value)> Parameters(DataMapStart start, IReadOnlyDictionary<string, IReadOnlyList<string>> values) =>
        [.. start.Boxes.Select(b =>
        {
            var type = b.Type ?? "nvarchar";
            var column = new SqlColumnInfo(b.Name, type.Split('(')[0].Trim());
            var texts = Texts(b, values);
            return (b.Name, column, texts.Count == 0 ? null : (object?)SqlExactValue.Parse(Database.Dialect, column, texts[0]).Value);
        })];

    /// <summary>The keys that a starting point's own query returned, each once.</summary>
    public IReadOnlyList<RecordKey> KeysOf(DataMapTableRef table, SqlTextRows rows)
    {
        var mapped = Table(table);
        var at = mapped.Key.Select(k => rows.Columns.ToList().FindIndex(c => string.Equals(c.Name, k.Name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (at.Contains(-1) || at.Count == 0)
            throw new InvalidOperationException($"The query must return the key of {mapped.Title}: {string.Join(", ", mapped.Key.Select(k => k.Name))}.");
        return [.. rows.Rows.Where(r => at.All(i => r[i] is not null)).Select(r => new RecordKey(table, [.. at.Select((i, k) => new SqlExactValue(mapped.Key[k], r[i]!))])).Distinct()];
    }

    private static List<string> Texts(DataMapBox box, IReadOnlyDictionary<string, IReadOnlyList<string>> values)
    {
        var texts = (values.GetValueOrDefault(box.Name) ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        return texts.Count == 0 && !box.Optional ? throw new FormatException($"{box.DisplayLabel} is empty.") : texts;
    }

    /// <summary>What a drop-down offers: value and label, by label.</summary>
    public SqlSelect Choices(DataMapChoices choices, int limit = 500)
    {
        var table = Table(choices.Table);
        var value = table.Column(choices.Value) ?? throw new InvalidOperationException($"{table.Title} has no column {choices.Value}.");
        var label = choices.Label is null ? value : table.Column(choices.Label) ?? value;
        return new SqlSelect(table.Info.Schema, table.Info.Name, [new(0, value), new(0, label)]) { OrderBy = [(new(0, label), false)], Limit = limit };
    }

    // Sections

    /// <summary>The rows that a path leads to from a record.</summary>
    public RecordQuery Section(RecordKey root, DataMapSection section, int limit)
    {
        var path = Database.Resolve(section.Table, section.Path, out var problem) ?? throw new InvalidOperationException(problem);
        if (path.Count == 0)
            throw new InvalidOperationException($"The section '{section.Name}' has no steps.");
        var table = Table(section.Table);
        var last = path[^1].Target;
        var filters = section.Filters.Select(f =>
        {
            var column = last.Column(f.Column) ?? throw new InvalidOperationException($"{last.Title} has no column {f.Column}.");
            return new SqlCondition(path.Count, column, f.Comparison, f.Comparison is SqlComparison.IsNull or SqlComparison.IsNotNull ? [] : [SqlExactValue.Parse(Database.Dialect, column, f.Value ?? "")]);
        });
        return new Builder(Database, table, path)
        {
            Conditions = [.. KeyConditions(table, root), .. filters],
            Order = section.Sort.Count > 0 ? [.. section.Sort.Select(s => (new SqlSelectColumn(path.Count, last.Column(s.Column)!), s.Descending))] : KeyOrder(last, path.Count),
            Way = [.. section.Columns.Where(c => c.Step >= 1 && c.Step < path.Count).Select(c => (c.Step, path[c.Step - 1].Target.Column(c.Column)!))],
            Limit = limit,
        }.Build();
    }

    /// <summary>The parameters of a section's own query: the record's key columns.</summary>
    public IReadOnlyList<(string Name, SqlColumnInfo Column, object? Value)> Parameters(RecordKey root) =>
        [.. root.Values.Select(v => (ParameterName(v.Column.Name), v.Column, (object?)v.Value))];

    /// <summary>The rows of a person's own query, as the sections show them. They can't be opened.</summary>
    public static RecordRows ReadText(SqlTextRows rows) =>
        new([.. rows.Rows.Select(r => new RecordRow(null, null, null, [.. rows.Columns.Select((c, i) => new RecordCell(c, r[i] is null ? null : new SqlExactValue(c, r[i]!), []))], []))], rows.Truncated);

    private static List<(SqlSelectColumn, bool)> KeyOrder(MappedTable table, int at) => [.. table.Key.Select(c => (new SqlSelectColumn(at, c), false))];

    /// <summary>
    /// The sections a record has without anyone making them: one for each link that leads to several rows. A table that only joins two
    /// others is passed through, to the rows on its other side.
    /// </summary>
    public IReadOnlyList<DataMapSection> AutomaticSections(MappedTable table)
    {
        var sections = new List<DataMapSection>();
        foreach (var step in Database.StepsFrom(table).Where(s => s.Back || !s.IsToOne))
        {
            var beyond = step is { Back: true, Target.IsJoinTable: true } ? Database.StepsFrom(step.Target).Where(s => !s.Back && s.Link != step.Link).ToList() : [];
            if (beyond.Count == 0)
                sections.Add(Make([step]));
            else
                sections.AddRange(beyond.Select(b => Make([step, b])));
        }
        return sections;

        DataMapSection Make(IReadOnlyList<MappedStep> path) => new(NameOf(path), table.Map.Table) { Path = [.. path.Select(Saved)] };
    }

    public static DataMapStep Saved(MappedStep step) => new(step.Link.Map.Id, step.Back);

    /// <summary>What a section is called at first: what is at the end of its path, with the columns when there are several ways of the same length.</summary>
    public string NameOf(IReadOnlyList<MappedStep> path)
    {
        var last = path[^1];
        return last.Name + (HasTwin(last) ? $" ({Columns(last)})" : path.Count > 1 && HasTwin(path[0]) ? $" ({Columns(path[0])})" : "");
    }

    /// <summary>Another link between the same two tables, with the same name.</summary>
    private bool HasTwin(MappedStep step) =>
        Database.StepsFrom(step.Source).Any(s => s.Link != step.Link && s.Back == step.Back && s.Target == step.Target && s.Name == step.Name);

    private static string Columns(MappedStep step) => string.Join(", ", step.Link.FromColumns.Select(c => c.Name));

    /// <summary>A path for people: "Orders › OrderShipments › Shipments".</summary>
    public string Describe(MappedTable root, IReadOnlyList<MappedStep> path) =>
        string.Join(" › ", path.Select(s => (s.Name == s.Target.Title ? s.Target.Title : $"{s.Target.Title} as {s.Name}") + (HasTwin(s) ? $" ({Columns(s)})" : "")).Prepend(root.Title));

    /// <summary>
    /// Every table that can be reached, with the ways to it, the shortest first. No way passes a table twice, except over a link
    /// of a table to itself.
    /// </summary>
    public IReadOnlyList<(MappedTable Table, IReadOnlyList<IReadOnlyList<MappedStep>> Paths)> Reachable(MappedTable root, int maxSteps = DataMapSection.MaxSteps)
    {
        const int maxPathsPerTable = 12, maxTotal = 20_000;
        var found = new Dictionary<MappedTable, List<IReadOnlyList<MappedStep>>>();
        var queue = new Queue<IReadOnlyList<MappedStep>>([[]]);
        var steps = new Dictionary<MappedTable, List<MappedStep>>();
        for (var total = 0; total < maxTotal && queue.TryDequeue(out var path); total++)
        {
            var at = path.Count == 0 ? root : path[^1].Target;
            if (!steps.TryGetValue(at, out var next))
                steps[at] = next = [.. Database.StepsFrom(at)];
            foreach (var step in next)
            {
                var self = step.Source == step.Target;
                if (self ? path.Any(p => p.Link == step.Link) : step.Target == root || path.Any(p => p.Target == step.Target))
                    continue;
                if (!found.TryGetValue(step.Target, out var paths))
                    found[step.Target] = paths = [];
                // One that isn't worth showing isn't worth following either.
                if (paths.Count >= maxPathsPerTable)
                    continue;
                IReadOnlyList<MappedStep> longer = [.. path, step];
                paths.Add(longer);
                if (longer.Count < maxSteps)
                    queue.Enqueue(longer);
            }
        }
        return [.. found.OrderBy(f => f.Value[0].Count).ThenBy(f => f.Key.Title, StringComparer.CurrentCultureIgnoreCase).Select(f => (f.Key, (IReadOnlyList<IReadOnlyList<MappedStep>>)f.Value))];
    }

    // One table

    /// <summary>A page of a table's rows, in the order of its key, with the labels of what they point at.</summary>
    /// <param name="columns">Columns to show, in order; empty shows those of the map.</param>
    /// <param name="after">The last row of the page before; null for the first page.</param>
    public RecordQuery Page(DataMapTableRef table, IReadOnlyList<string> columns, IReadOnlyList<SqlCondition> filters, RecordKey? after, int limit)
    {
        var mapped = Table(table);
        var only = columns.Select(c => mapped.Column(c) ?? throw new InvalidOperationException($"{mapped.Title} has no column {c}.")).Distinct().ToList();
        return new Builder(Database, mapped, [])
        {
            Conditions = filters, Order = KeyOrder(mapped, 0), Limit = limit, Only = only,
            After = after is null ? [] : [.. mapped.Key.Select((c, i) => (new SqlSelectColumn(0, c), after.Values[i]))],
        }.Build();
    }

    /// <summary>
    /// What a filter box says: text finds what begins with it, other values what is equal. A sign first says otherwise:
    /// <c>=</c>, <c>&lt;&gt;</c>, <c>&lt;</c>, <c>&lt;=</c>, <c>&gt;</c>, <c>&gt;=</c>; <c>empty</c> and <c>not empty</c> ask for NULL. Null for an empty box.
    /// </summary>
    /// <exception cref="FormatException">The value doesn't fit the column.</exception>
    public SqlCondition? Filter(SqlColumnInfo column, string text)
    {
        text = text.Trim();
        if (text.Length == 0)
            return null;
        if (text.Equals("empty", StringComparison.OrdinalIgnoreCase))
            return new(0, column, SqlComparison.IsNull);
        if (text.Equals("not empty", StringComparison.OrdinalIgnoreCase))
            return new(0, column, SqlComparison.IsNotNull);
        foreach (var (sign, comparison) in s_signs)
            if (text.StartsWith(sign, StringComparison.Ordinal))
                return new(0, column, comparison, SqlExactValue.Parse(Database.Dialect, column, text[sign.Length..].Trim()));
        return Database.Dialect.KindOf(column) == SqlValueKind.Text
            ? new(0, column, SqlComparison.StartsWith, SqlExactValue.Parse(Database.Dialect, column with { MaxLength = null }, text))
            : new(0, column, SqlComparison.Equal, SqlExactValue.Parse(Database.Dialect, column, text));
    }

    private static readonly (string, SqlComparison)[] s_signs =
        [("<>", SqlComparison.NotEqual), ("<=", SqlComparison.LessOrEqual), (">=", SqlComparison.GreaterOrEqual), ("<", SqlComparison.Less), (">", SqlComparison.Greater), ("=", SqlComparison.Equal)];

    // Find a value

    /// <summary>
    /// Where a value could be: the key and link columns it fits, one query to count each. Those with an index come first; the
    /// others make the server read whole tables.
    /// </summary>
    public IReadOnlyList<ValuePlace> Places(string text, IEnumerable<MappedTable>? tables = null)
    {
        text = text.Trim();
        var places = new List<ValuePlace>();
        foreach (var table in tables ?? Database.Tables)
        {
            var columns = table.Key.Concat(Database.Links.Where(l => l.From == table).SelectMany(l => l.FromColumns)).Concat(Database.Links.Where(l => l.To == table).SelectMany(l => l.ToColumns))
                .Concat(table.Info.Indexes.Where(i => i.IsUnique).SelectMany(i => i.Columns).Select(table.Column).OfType<SqlColumnInfo>()).Distinct();
            foreach (var column in columns)
            {
                SqlExactValue value;
                try { value = SqlExactValue.Parse(Database.Dialect, column, text); }
                catch (FormatException) { continue; }
                places.Add(new(table, column, !table.Info.IsView && table.Info.IsIndexed([column.Name]), value));
            }
        }
        return [.. places.OrderBy(p => !p.IsIndexed)];
    }

    /// <summary>The rows of one place.</summary>
    public RecordQuery Rows(ValuePlace place, int limit) =>
        new Builder(Database, place.Table, []) { Conditions = [new(0, place.Column, SqlComparison.Equal, place.Value)], Limit = limit, Order = KeyOrder(place.Table, 0) }.Build();

    /// <summary>Puts a query together: the path's tables, the last one's columns, and the labels of what it points at.</summary>
    private sealed class Builder(MappedDatabase database, MappedTable root, IReadOnlyList<MappedStep> path)
    {
        private readonly List<SqlSelectColumn> _columns = [];
        private readonly List<SqlJoin> _joins = [];

        public IReadOnlyList<SqlCondition> Conditions { get; init; } = [];
        public IReadOnlyList<(SqlSelectColumn, bool)> Order { get; init; } = [];
        public IReadOnlyList<(int Step, SqlColumnInfo Column)> Way { get; init; } = [];
        public IReadOnlyList<(SqlSelectColumn, SqlExactValue)> After { get; init; } = [];
        public IReadOnlyList<SqlColumnInfo> Only { get; init; } = [];
        public int Limit { get; init; }
        public bool WithBinary { get; init; }

        private int Add(int table, SqlColumnInfo column)
        {
            var wanted = new SqlSelectColumn(table, column);
            var at = _columns.IndexOf(wanted);
            if (at >= 0)
                return at;
            _columns.Add(wanted);
            return _columns.Count - 1;
        }

        public RecordQuery Build()
        {
            for (var i = 0; i < path.Count; i++)
                _joins.Add(Join(path[i], i, i + 1, optional: false));
            var at = path.Count;
            var table = at == 0 ? root : path[^1].Target;

            var key = table.Key.Select(c => Add(at, c)).ToList();
            var label = table.Label.Select(c => Add(at, c)).ToList();
            var shown = (Only.Count > 0 ? Only : table.Columns).Where(c => WithBinary || database.Dialect.KindOf(c) != SqlValueKind.Binary || table.Key.Contains(c)).Select(c => (Column: c, At: Add(at, c))).ToList();
            if (_columns.Count == 0)
                shown = [.. table.Info.Columns.Take(1).Select(c => (Column: c, At: Add(at, c)))]; // nothing but binary columns, and no key
            var way = Way.Select(w => (w.Step, path[w.Step - 1].Target.Title, w.Column, At: Add(w.Step, w.Column))).ToList();

            var links = new List<(MappedStep Step, List<int> Values, List<int> Label, List<int> Key, bool Joined)>();
            foreach (var link in database.Links.Where(l => l.From == table && l.IsToOne).Take(MaxLabelJoins))
            {
                var step = new MappedStep(link, Back: false);
                var values = link.FromColumns.Select(c => Add(at, c)).ToList();
                var target = link.To;
                if (target.Label.Count == 0 && link.Conditions.Count == 0 && target.Key.Count == link.ToColumns.Count && target.Key.All(link.ToColumns.Contains))
                {
                    // Its key is already here, and there is nothing to show beside it.
                    links.Add((step, values, [], [.. target.Key.Select(k => values[link.ToColumns.ToList().IndexOf(k)])], false));
                    continue;
                }
                var index = _joins.Count + 1;
                _joins.Add(Join(step, at, index, optional: true));
                links.Add((step, values, [.. target.Label.Select(c => Add(index, c))], [.. (target.Key.Count > 0 ? target.Key : link.ToColumns).Select(c => Add(index, c))], true));
            }

            var select = new SqlSelect(root.Info.Schema, root.Info.Name, _columns) { Joins = _joins, Conditions = Conditions, OrderBy = Order, After = After, Limit = Limit };
            var count = select with { After = [], Joins = [.. _joins.Take(path.Count)], Columns = [], Count = true };
            return new RecordQuery(select, count, Read);

            RecordRows Read(SqlRowSet rows)
            {
                var result = new List<RecordRow>();
                var known = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var r = 0; r < rows.Rows.Count; r++)
                {
                    var row = r;
                    SqlExactValue? Value(int column) => rows.Exact(row, column);
                    string? Text(List<int> columns) => columns.Select(Value).OfType<SqlExactValue>().Select(v => v.Text).ToList() is { Count: > 0 } parts ? string.Join(" ", parts) : null;
                    RecordKey? Key(MappedTable of, List<int> columns) =>
                        of.Key.Count > 0 && columns.Select(Value).ToList() is var values && values.All(v => v is not null)
                            ? new RecordKey(of.Map.Table, [.. values.Select((v, i) => new SqlExactValue(of.Key[i], v!.Value))]) : null;

                    var targets = new List<(SqlColumnInfo At, RecordLink Link)>();
                    foreach (var link in links)
                    {
                        if (link.Values.Any(v => Value(v) is null))
                            continue;
                        var isThere = !link.Joined || link.Key.Any(k => Value(k) is not null);
                        // A link with a condition says nothing about rows it isn't for.
                        if (isThere || link.Step.Link.Conditions.Count == 0)
                            targets.Add((link.Step.Link.FromColumns[^1], new RecordLink(link.Step, Text(link.Label), isThere ? Key(link.Step.Target, link.Key) : null, !isThere)));
                    }
                    var cells = shown.Select(s => new RecordCell(s.Column, Value(s.At), [.. targets.Where(t => t.At == s.Column).Select(t => t.Link)])).ToList();
                    var onTheWay = way.Select(w => (w.Title, new RecordCell(w.Column, Value(w.At), []))).ToList();
                    var made = new RecordRow(table, Key(table, key), Text(label), cells, onTheWay);
                    if (path.Count > 1)
                    {
                        var identity = string.Join('\u0001', (made.Key?.Values.Select(v => v.Text) ?? cells.Select(c => c.Value?.Text ?? "\u0002")).Concat(onTheWay.Select(w => w.Item2.Value?.Text ?? "\u0002")));
                        if (known.TryGetValue(identity, out var first))
                        {
                            result[first] = result[first] with { Times = result[first].Times + 1 };
                            continue;
                        }
                        known[identity] = result.Count;
                    }
                    result.Add(made);
                }
                return new RecordRows(result, rows.Truncated);
            }
        }

        private static SqlJoin Join(MappedStep step, int from, int to, bool optional) =>
            new(step.Target.Info.Schema, step.Target.Info.Name, from, step.Back
                ? [.. step.Link.ToColumns.Zip(step.Link.FromColumns, (a, b) => (a.Name, b.Name))]
                : [.. step.Link.FromColumns.Zip(step.Link.ToColumns, (a, b) => (a.Name, b.Name))], optional)
            {
                Conditions = [.. step.Link.Conditions.Select(c => c with { Table = step.Back ? to : from })],
            };
    }
}

/// <summary>A column that could hold a value that is looked for.</summary>
public sealed record ValuePlace(MappedTable Table, SqlColumnInfo Column, bool IsIndexed, SqlExactValue Value)
{
    public override string ToString() => $"{Table.Title}.{Column.Name}";
}
