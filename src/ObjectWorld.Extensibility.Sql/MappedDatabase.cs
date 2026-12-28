namespace ObjectWorld.Extensibility.Sql;

/// <summary>A table of a map, as one database has it.</summary>
public sealed class MappedTable
{
    internal MappedTable(DataMapTable map, SqlTableInfo info)
    {
        (Map, Info) = (map, info);
        Label = [.. map.Label.Select(Column).OfType<SqlColumnInfo>()];
        var key = map.Key.Select(Column).OfType<SqlColumnInfo>().ToList();
        // A key with a column missing would find the wrong rows.
        if (map.Key.Count > 0 && key.Count == map.Key.Count)
            Key = key;
        else if (info.PrimaryKey is { } primary)
            Key = [.. primary.Columns.Select(Column).OfType<SqlColumnInfo>()];
        else
            Key = [.. info.Indexes.Where(i => i.IsUnique).Select(i => i.Columns.Select(Column).OfType<SqlColumnInfo>().ToList())
                .FirstOrDefault(c => c.Count > 0 && c.All(x => !x.Nullable)) ?? []];
        var first = map.First.Select(Column).OfType<SqlColumnInfo>().Distinct().ToList();
        var hidden = map.Hidden.Select(Column).OfType<SqlColumnInfo>().ToHashSet();
        Columns = [.. first.Concat(info.Columns.Except(first)).Where(c => !hidden.Contains(c))];
        if (Columns.Count == 0)
            Columns = info.Columns;
    }

    public DataMapTable Map { get; }
    public SqlTableInfo Info { get; }
    public string Title => Map.DisplayTitle;

    /// <summary>The columns that name a row; may be empty.</summary>
    public IReadOnlyList<SqlColumnInfo> Label { get; }

    /// <summary>The columns that identify a row. Empty: rows can be shown, but not opened or compared.</summary>
    public IReadOnlyList<SqlColumnInfo> Key { get; }

    /// <summary>The columns to show, in order.</summary>
    public IReadOnlyList<SqlColumnInfo> Columns { get; }

    public SqlColumnInfo? Column(string name) => MappedDatabase.FindColumn(Info, name);

    /// <summary>Whether at most one row has given values in these columns.</summary>
    public bool IsUnique(IReadOnlyCollection<SqlColumnInfo> columns)
    {
        var names = columns.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        return (Key.Count > 0 && Key.All(c => names.Contains(c.Name)))
            || (Info.PrimaryKey is { } primary && primary.Columns.All(names.Contains))
            || Info.Indexes.Any(i => i.IsUnique && i.Columns.All(names.Contains));
    }

    /// <summary>Nothing but keys: the columns of its links make up the whole table, as in a table that only joins two others.</summary>
    public bool IsJoinTable { get; internal set; }

    public override string ToString() => Title;
}

/// <summary>A link of a map that this database has all tables and columns for.</summary>
public sealed record MappedLink(
    DataMapLink Map, MappedTable From, IReadOnlyList<SqlColumnInfo> FromColumns, MappedTable To, IReadOnlyList<SqlColumnInfo> ToColumns,
    IReadOnlyList<SqlCondition> Conditions)
{
    /// <summary>It leads to at most one row, whose label can be shown beside the value.</summary>
    public bool IsToOne { get; } = To.IsUnique(ToColumns);

    /// <summary>What the target is called from here.</summary>
    public string Name => string.IsNullOrWhiteSpace(Map.Name) ? To.Title : Map.Name;

    /// <summary>What the rows that point at the target are called from there.</summary>
    public string ReverseName => string.IsNullOrWhiteSpace(Map.ReverseName) ? From.Title : Map.ReverseName;

    /// <summary>Why following it may read a whole table; null when both ends have an index.</summary>
    public string? SlowReason
    {
        get
        {
            string?[] without =
            [
                From.Info.IsView || From.Info.IsIndexed([.. FromColumns.Select(c => c.Name)]) ? null : $"{From.Info.DisplayName} ({string.Join(", ", FromColumns.Select(c => c.Name))})",
                To.Info.IsView || To.Info.IsIndexed([.. ToColumns.Select(c => c.Name)]) ? null : $"{To.Info.DisplayName} ({string.Join(", ", ToColumns.Select(c => c.Name))})",
            ];
            var missing = without.OfType<string>().ToList();
            return missing.Count == 0 ? null : $"May be slow: no index on {string.Join(" or ", missing)}.";
        }
    }
}

/// <summary>One link followed in one direction.</summary>
public sealed record MappedStep(MappedLink Link, bool Back)
{
    public MappedTable Source => Back ? Link.To : Link.From;
    public MappedTable Target => Back ? Link.From : Link.To;
    public string Name => Back ? Link.ReverseName : Link.Name;
    public bool IsToOne => Back ? Link.From.IsUnique(Link.FromColumns) : Link.IsToOne;
}

/// <param name="Item">The table, link, starting point or section of the map; null for the whole map.</param>
/// <param name="IsOff">Whether it can't be used here. Otherwise it is only something to know.</param>
public sealed record DataMapProblem(object? Item, string Text, bool IsOff = true);

/// <summary>
/// A data map laid over the catalog of one database. What the database doesn't have is named in <see cref="Problems"/>, and only
/// what uses it is left out. Foreign keys between tables of the map are used without being in it.
/// </summary>
public sealed class MappedDatabase
{
    private readonly Dictionary<DataMapTableRef, MappedTable> _tables = [];
    private readonly Dictionary<string, MappedLink> _links = new(StringComparer.Ordinal);
    private readonly Dictionary<object, IReadOnlyList<MappedStep>> _paths = new(ReferenceEqualityComparer.Instance);

    public MappedDatabase(DataMap map, SqlSchema schema, SqlDialect dialect)
    {
        (Map, Schema, Dialect) = (map, schema, dialect);
        var problems = new List<DataMapProblem>();
        var names = new CatalogNames(schema);

        foreach (var table in map.Tables)
        {
            var info = names.Find(table.Table, out var note);
            if (info is null)
            {
                problems.Add(new(table, note!));
                continue;
            }
            if (note is not null)
                problems.Add(new(table, note, IsOff: false));
            var missing = table.Label.Concat(table.Hidden).Concat(table.First).Concat(table.Key).Distinct(StringComparer.Ordinal).Where(c => FindColumn(info, c) is null).ToList();
            if (missing.Count > 0)
                problems.Add(new(table, $"{info.DisplayName} has no column {string.Join(", ", missing)}.", IsOff: false));
            _tables[table.Table] = new MappedTable(table, info);
        }

        foreach (var link in map.Links)
        {
            if (MapLink(link, out var why) is { } mapped)
                _links[link.Id] = mapped;
            else
                problems.Add(new(link, why!));
        }
        AddForeignKeys();
        Links = [.. _links.Values];

        foreach (var table in _tables.Values)
        {
            var ends = Links.Where(l => l.From == table).ToList();
            table.IsJoinTable = ends.Select(l => l.To).Count() > 1
                && table.Info.Columns.All(c => ends.Any(l => l.FromColumns.Contains(c)) || (table.Key.Count == 1 && table.Key[0] == c));
        }

        Starts = [.. map.Starts.Where(s => Take(s, CheckStart(s)))];
        Sections = [.. map.Sections.Where(s => Take(s, CheckSection(s)))];
        Problems = problems;

        bool Take(object item, string? problem)
        {
            if (problem is not null)
                problems.Add(new(item, problem));
            return problem is null;
        }
    }

    public DataMap Map { get; }
    public SqlSchema Schema { get; }
    public SqlDialect Dialect { get; }
    public IReadOnlyCollection<MappedTable> Tables => _tables.Values;

    /// <summary>Every link that can be followed here, also foreign keys that aren't in the map.</summary>
    public IReadOnlyList<MappedLink> Links { get; }

    /// <summary>The starting points that work here.</summary>
    public IReadOnlyList<DataMapStart> Starts { get; }

    /// <summary>The sections that work here.</summary>
    public IReadOnlyList<DataMapSection> Sections { get; }

    public IReadOnlyList<DataMapProblem> Problems { get; }

    public MappedTable? Find(DataMapTableRef table) => _tables.GetValueOrDefault(table);

    public MappedLink? FindLink(string id) => _links.GetValueOrDefault(id);

    /// <summary>Links that leave a table, and links that point at it, as steps from it.</summary>
    public IEnumerable<MappedStep> StepsFrom(MappedTable table)
    {
        foreach (var link in Links)
        {
            if (link.From == table)
                yield return new(link, Back: false);
            if (link.To == table)
                yield return new(link, Back: true);
        }
    }

    /// <summary>The steps of a section in <see cref="Sections"/>; empty for one with its own SQL.</summary>
    public IReadOnlyList<MappedStep> PathOf(DataMapSection section) => _paths.GetValueOrDefault(section) ?? [];

    /// <summary>Turns saved steps into links; null, with the reason, when one is missing or doesn't begin where the last one ended.</summary>
    public IReadOnlyList<MappedStep>? Resolve(DataMapTableRef start, IReadOnlyList<DataMapStep> path, out string? problem)
    {
        problem = null;
        var at = Find(start);
        var steps = new List<MappedStep>();
        foreach (var step in path)
        {
            if (FindLink(step.Link) is not { } link)
                problem = $"The link '{step.Link}' can't be used here.";
            else if (new MappedStep(link, step.Back) is var next && next.Source != at)
                problem = $"The link '{step.Link}' doesn't begin at {at?.Title}.";
            else
            {
                steps.Add(next);
                at = next.Target;
                continue;
            }
            return null;
        }
        return steps;
    }

    private MappedLink? MapLink(DataMapLink link, out string? problem)
    {
        problem = null;
        if (Find(link.From) is not { } from || Find(link.To) is not { } to)
        {
            problem = $"{(Find(link.From) is null ? link.From : link.To)} isn't in the map, or not in this database.";
            return null;
        }
        var fromColumns = link.FromColumns.Select(from.Column).ToList();
        var toColumns = link.ToColumns.Select(to.Column).ToList();
        var missing = link.FromColumns.Where((_, i) => fromColumns[i] is null).Select(c => $"{link.From}.{c}")
            .Concat(link.ToColumns.Where((_, i) => toColumns[i] is null).Select(c => $"{link.To}.{c}"))
            .Concat(link.Conditions.Where(c => from.Column(c.Column) is null).Select(c => $"{link.From}.{c.Column}")).ToList();
        if (missing.Count > 0)
        {
            problem = $"This database has no {string.Join(", ", missing)}.";
            return null;
        }
        try
        {
            var conditions = link.Conditions.Select(c => new SqlCondition(0, from.Column(c.Column)!, SqlComparison.Equal, SqlExactValue.Parse(Dialect, from.Column(c.Column)!, c.Value))).ToList();
            return new MappedLink(link, from, fromColumns!, to, toColumns!, conditions);
        }
        catch (FormatException ex)
        {
            problem = ex.Message;
            return null;
        }
    }

    private void AddForeignKeys()
    {
        var byInfo = _tables.Values.GroupBy(t => (t.Info.Schema, t.Info.Name)).ToDictionary(g => g.Key, g => g.First());
        var known = _links.Values.Select(Ends).Concat(Map.Links.Select(l => l.Signature)).Concat(Map.Dismissed).ToHashSet(StringComparer.Ordinal);
        var ids = Map.Links.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var key in Schema.ForeignKeys)
        {
            if (!byInfo.TryGetValue((key.Schema, key.Table), out var from) || !byInfo.TryGetValue((key.TargetSchema, key.TargetTable), out var to))
                continue;
            var link = new DataMapLink("", from.Map.Table, key.Columns, to.Map.Table, key.TargetColumns) { Origin = DataMapLinkOrigin.Declared };
            if (MapLink(link, out _) is not { } mapped || known.Contains(link.Signature) || !known.Add(Ends(mapped)))
                continue;
            var id = DataMap.FreeLinkId(ids, link.From, link.FromColumns, link.To);
            _links[id] = mapped with { Map = link with { Id = id } };
        }

        // The same names as the database writes them, so that a map with other capitals has the link once.
        static string Ends(MappedLink link) => new DataMapLink("", link.From.Map.Table, [.. link.FromColumns.Select(c => c.Name)], link.To.Map.Table, [.. link.ToColumns.Select(c => c.Name)])
            { Conditions = link.Map.Conditions }.Signature;
    }

    private string? CheckStart(DataMapStart start)
    {
        if (Find(start.Table) is not { } table)
            return $"{start.Table} isn't in the map, or not in this database.";
        if (start.Boxes.FirstOrDefault(b => b.Choices is { } c && (Find(c.Table) is not { } from || from.Column(c.Value) is null || (c.Label is not null && from.Column(c.Label) is null))) is { } choices)
            return $"The choices of '{choices.DisplayLabel}' come from {choices.Choices!.Table}, which isn't in the map, or has other columns here.";
        if (start.Sql is not null)
            return table.Key.Count == 0 ? $"{table.Info.DisplayName} has no key, so its rows can't be opened. Choose its key columns in the map." : null;
        if (start.Boxes.Count == 0)
            return "It has no boxes.";
        return start.Boxes.FirstOrDefault(b => table.Column(b.Name) is null) is { } box ? $"{table.Info.DisplayName} has no column {box.Name}." : null;
    }

    private string? CheckSection(DataMapSection section)
    {
        if (Find(section.Table) is null)
            return $"{section.Table} isn't in the map, or not in this database.";
        if (section.Sql is not null)
            return null;
        if (section.Path.Count == 0)
            return "It has no steps.";
        if (Resolve(section.Table, section.Path, out var problem) is not { } path)
            return problem;
        if (section.Columns.FirstOrDefault(c => c.Step < 1 || c.Step > path.Count || path[c.Step - 1].Target.Column(c.Column) is null) is { } column)
            return $"The column {column.Column} isn't in the table of step {column.Step}.";
        var last = path[^1].Target;
        if (section.Filters.Select(f => f.Column).Concat(section.Sort.Select(s => s.Column)).FirstOrDefault(c => last.Column(c) is null) is { } name)
            return $"{last.Info.DisplayName} has no column {name}.";
        _paths[section] = path;
        return null;
    }

    /// <summary>A column by its name, or by the only name that differs in capitals alone.</summary>
    internal static SqlColumnInfo? FindColumn(SqlTableInfo table, string name)
    {
        if (table.Columns.FirstOrDefault(c => c.Name == name) is { } exact)
            return exact;
        var similar = table.Columns.Where(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return similar.Count == 1 ? similar[0] : null;
    }

    /// <summary>
    /// Finds tables by name. Databases have their own default schema and habits with capitals, so a table that isn't there under its
    /// exact name is looked for by its name alone, and used, with a note, when there is just one.
    /// </summary>
    private sealed class CatalogNames(SqlSchema schema)
    {
        private readonly Dictionary<(string, string), SqlTableInfo> _exact = schema.Tables.GroupBy(t => (t.Schema, t.Name)).ToDictionary(g => g.Key, g => g.First());
        private readonly ILookup<string, SqlTableInfo> _byName = schema.Tables.ToLookup(t => t.Name, StringComparer.OrdinalIgnoreCase);

        public SqlTableInfo? Find(DataMapTableRef table, out string? note)
        {
            note = null;
            if (_exact.TryGetValue((table.Schema, table.Name), out var info))
                return info;
            var similar = _byName[table.Name].ToList();
            var sameSchema = similar.Where(t => string.Equals(t.Schema, table.Schema, StringComparison.OrdinalIgnoreCase)).ToList();
            if (sameSchema.Count > 0)
                similar = sameSchema;
            if (similar.Count == 1)
            {
                note = $"{table} is {similar[0].DisplayName} in this database.";
                return similar[0];
            }
            note = similar.Count == 0
                ? $"This database has no table {table}, or this login may not see it."
                : $"This database has no table {table}, and {similar.Count} others with that name.";
            return null;
        }
    }
}
