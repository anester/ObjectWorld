namespace ObjectWorld.Extensibility.Sql;

/// <param name="Why">How it was reached, e.g. "Orders.CustomerId points at it"; null for the table itself.</param>
public sealed record RelatedTable(SqlTableInfo Table, int Steps, string? Why);

/// <summary>Changes to a data map. Each gives a new map; nothing here reads rows.</summary>
public static class DataMapEditing
{
    private static readonly string[] s_labelNames = ["name", "title", "number", "code", "description"];

    /// <summary>A table and those it links to, or that link to it, up to some steps away: over foreign keys, and over names that look like links.</summary>
    public static IReadOnlyList<RelatedTable> Related(SqlSchema schema, SqlDialect dialect, SqlTableInfo start, int steps)
    {
        var tables = schema.Tables.GroupBy(t => (t.Schema, t.Name)).ToDictionary(g => g.Key, g => g.First());
        var next = new Dictionary<SqlTableInfo, List<(SqlTableInfo Table, string Why)>>(ReferenceEqualityComparer.Instance);
        foreach (var key in schema.ForeignKeys)
            if (tables.TryGetValue((key.Schema, key.Table), out var from) && tables.TryGetValue((key.TargetSchema, key.TargetTable), out var to))
                Connect(from, string.Join(", ", key.Columns), to, "");
        var suggestions = new LinkSuggestions(dialect, schema.Tables);
        foreach (var link in schema.Tables.SelectMany(suggestions.From))
            Connect(link.From, string.Join(", ", link.FromColumns.Select(c => c.Name)), link.To, " (by its name)");

        var found = new Dictionary<SqlTableInfo, RelatedTable>(ReferenceEqualityComparer.Instance) { [start] = new(start, 0, null) };
        var order = new List<RelatedTable> { found[start] };
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i].Steps == steps)
                continue;
            foreach (var (table, why) in next.GetValueOrDefault(order[i].Table) ?? [])
                if (found.TryAdd(table, new(table, order[i].Steps + 1, why)))
                    order.Add(found[table]);
        }
        return order;

        void Connect(SqlTableInfo from, string columns, SqlTableInfo to, string how)
        {
            Add(from, to, $"{from.Name}.{columns} points at it{how}");
            Add(to, from, $"its {columns} points at {to.Name}{how}");
        }

        void Add(SqlTableInfo from, SqlTableInfo to, string why)
        {
            if (!next.TryGetValue(from, out var list))
                next[from] = list = [];
            list.Add((to, why));
        }
    }

    /// <summary>Adds tables that aren't in the map yet, each with a label when a column looks like one.</summary>
    public static DataMap AddTables(DataMap map, SqlDialect dialect, IEnumerable<SqlTableInfo> tables)
    {
        var known = map.Tables.Select(t => t.Table).ToHashSet();
        return map with
        {
            Tables = [.. map.Tables, .. tables.Where(t => known.Add(new(t.Schema, t.Name)))
                .Select(t => new DataMapTable(new(t.Schema, t.Name)) { Label = GuessLabel(dialect, t) is { } label ? [label] : [] })],
        };
    }

    /// <summary>Takes a table out, with its links, starting points and sections, and with the sections that pass through it.</summary>
    public static DataMap RemoveTable(DataMap map, DataMapTableRef table)
    {
        map = map with
        {
            Tables = [.. map.Tables.Where(t => t.Table != table)],
            Starts = [.. map.Starts.Where(s => s.Table != table && s.Boxes.All(b => b.Choices?.Table != table))],
            Sections = [.. map.Sections.Where(s => s.Table != table)],
        };
        return WithoutLinks(map, l => l.From == table || l.To == table);
    }

    /// <summary>Takes a link out, with the sections that follow it. It isn't suggested again, also when it is a foreign key.</summary>
    public static DataMap RemoveLink(DataMap map, DataMapLink link) =>
        Dismiss(WithoutLinks(map, l => l.Id == link.Id), [link]);

    /// <summary>Remembers that these aren't wanted.</summary>
    public static DataMap Dismiss(DataMap map, IEnumerable<DataMapLink> links) =>
        map with { Dismissed = [.. map.Dismissed.Union(links.Select(l => l.Signature), StringComparer.Ordinal)] };

    /// <summary>Adds links, or accepts suggestions. One that is there already is left out.</summary>
    public static DataMap AddLinks(DataMap map, IEnumerable<DataMapLink> links)
    {
        var known = map.Links.Select(l => l.Signature).ToHashSet(StringComparer.Ordinal);
        var ids = map.Links.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        var all = map.Links.ToList();
        foreach (var link in links.Where(l => known.Add(l.Signature)))
            all.Add(ids.Add(link.Id) ? link : link with { Id = DataMap.FreeLinkId(ids, link.From, link.FromColumns, link.To) });
        return map with { Links = all, Dismissed = [.. map.Dismissed.Where(d => !known.Contains(d))] };
    }

    /// <summary>Links between tables of the map that look right, without those it has, those the database declares, and dismissed ones.</summary>
    public static IReadOnlyList<(DataMapLink Link, string Reason)> Suggest(MappedDatabase database)
    {
        var refs = database.Tables.GroupBy(t => t.Info).ToDictionary(g => g.Key, g => g.First().Map.Table);
        // The columns as the database writes them, since the map may have other capitals.
        var known = database.Links.Select(l => Ends(l.From.Info, l.FromColumns, l.To.Info, l.ToColumns)).ToHashSet(StringComparer.Ordinal);
        known.UnionWith(database.Map.Dismissed);
        var suggestions = new LinkSuggestions(database.Dialect, refs.Keys);
        var ids = database.Links.Select(l => l.Map.Id).Concat(database.Map.Links.Select(l => l.Id)).ToHashSet(StringComparer.Ordinal);
        var found = new List<(DataMapLink, string)>();
        foreach (var suggestion in refs.Keys.SelectMany(suggestions.From))
        {
            var link = suggestion.ToLink(refs[suggestion.From], refs[suggestion.To]);
            if (known.Contains(link.Signature) || !known.Add(Ends(suggestion.From, suggestion.FromColumns, suggestion.To, suggestion.ToColumns)))
                continue;
            found.Add((link with { Id = DataMap.FreeLinkId(ids, link.From, link.FromColumns, link.To) }, suggestion.Reason));
        }
        return found;

        string Ends(SqlTableInfo from, IReadOnlyList<SqlColumnInfo> fromColumns, SqlTableInfo to, IReadOnlyList<SqlColumnInfo> toColumns) =>
            new DataMapLink("", refs[from], [.. fromColumns.Select(c => c.Name)], refs[to], [.. toColumns.Select(c => c.Name)]).Signature;
    }

    /// <summary>
    /// A query for up to <paramref name="sample"/> different values of a link, with what they point at. A row's last value is null
    /// when nothing was found.
    /// </summary>
    public static SqlSelect CheckQuery(MappedLink link, int sample = 100) =>
        new(link.From.Info.Schema, link.From.Info.Name, [.. link.FromColumns.Select(c => new SqlSelectColumn(0, c)), .. link.ToColumns.Select(c => new SqlSelectColumn(1, c))])
        {
            Joins = [new(link.To.Info.Schema, link.To.Info.Name, 0, [.. link.FromColumns.Zip(link.ToColumns, (f, t) => (f.Name, t.Name))], Optional: true)],
            Conditions = [.. link.FromColumns.Select(c => new SqlCondition(0, c, SqlComparison.IsNotNull)), .. link.Conditions],
            Distinct = true,
            Limit = sample,
        };

    /// <summary>The result of <see cref="CheckQuery"/>, such as "97 of 100 found".</summary>
    public static string DescribeCheck(SqlRowSet rows) =>
        rows.Rows.Count == 0 ? "There are no values to check." : $"{rows.Rows.Count(r => r[^1] is not null)} of {rows.Rows.Count} found";

    /// <summary>Starting points made of the keys of a table: its primary key, and each unique key.</summary>
    public static IReadOnlyList<DataMapStart> ReadyStarts(MappedTable table)
    {
        var keys = new List<IReadOnlyList<string>>();
        if (table.Key.Count > 0)
            keys.Add([.. table.Key.Select(c => c.Name)]);
        keys.AddRange(table.Info.Indexes.Where(i => i.IsUnique).Select(i => i.Columns));
        return [.. keys.Where(k => k.All(c => table.Column(c) is not null)).DistinctBy(k => string.Join('\n', k))
            .Select(k => new DataMapStart($"{table.Title} by {string.Join(", ", k)}", table.Map.Table, [.. k.Select(c => new DataMapBox(c))]))];
    }

    /// <summary>Adds a section, with the foreign keys it follows that aren't in the map yet.</summary>
    public static DataMap AddSection(DataMap map, MappedDatabase database, DataMapSection section)
    {
        var links = section.Path.Where(p => map.FindLink(p.Link) is null).Select(p => database.FindLink(p.Link)?.Map).OfType<DataMapLink>().DistinctBy(l => l.Id);
        return map with { Links = [.. map.Links, .. links], Sections = [.. map.Sections, section] };
    }

    private static DataMap WithoutLinks(DataMap map, Func<DataMapLink, bool> remove)
    {
        var gone = map.Links.Where(remove).Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        return map with
        {
            Links = [.. map.Links.Where(l => !gone.Contains(l.Id))],
            Sections = [.. map.Sections.Where(s => !s.Path.Any(p => gone.Contains(p.Link)))],
        };
    }

    private static string? GuessLabel(SqlDialect dialect, SqlTableInfo table)
    {
        var texts = table.Columns.Where(c => dialect.KindOf(c) == SqlValueKind.Text).Select(c => (c.Name, Words: LinkSuggestions.Words(c.Name))).ToList();
        return s_labelNames.Select(n => texts.FirstOrDefault(t => t.Words is [var only] && only == n).Name ?? texts.FirstOrDefault(t => t.Words.Count > 1 && t.Words[^1] == n).Name)
            .FirstOrDefault(n => n is not null);
    }
}
