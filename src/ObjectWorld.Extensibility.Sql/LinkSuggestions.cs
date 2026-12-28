using System.Text.RegularExpressions;

namespace ObjectWorld.Extensibility.Sql;

/// <param name="Reason">Why these columns seem to belong together, for people.</param>
public sealed record SuggestedLink(
    SqlTableInfo From, IReadOnlyList<SqlColumnInfo> FromColumns, SqlTableInfo To, IReadOnlyList<SqlColumnInfo> ToColumns, string Reason)
{
    /// <summary>The link, without an ID yet.</summary>
    public DataMapLink ToLink(DataMapTableRef from, DataMapTableRef to)
    {
        return new("", from, [.. FromColumns.Select(c => c.Name)], to, [.. ToColumns.Select(c => c.Name)]) { Origin = DataMapLinkOrigin.Suggested };
    }
}

/// <summary>Guesses links from the names and types of columns, for databases that don't declare them (Spec 44 §2). Reads no rows.</summary>
public sealed partial class LinkSuggestions
{
    private static readonly HashSet<string> s_keyWords = new(["id", "key", "code", "no", "nr", "num", "number", "ref", "fk", "guid", "uuid"], StringComparer.Ordinal);
    private static readonly HashSet<string> s_prefixes = new(["fk", "id"], StringComparer.Ordinal);
    private static readonly HashSet<string> s_tablePrefixes = new(["tbl", "tb", "t", "vw", "v"], StringComparer.Ordinal);
    private static readonly HashSet<string> s_ownWords = new(["parent", "previous", "original", "replaces"], StringComparer.Ordinal);

    private readonly SqlDialect _dialect;
    private readonly Dictionary<string, List<Target>> _byName;
    private readonly ILookup<string, Target> _byKeyColumn;
    private readonly List<Target> _several;

    private sealed record Target(SqlTableInfo Table, string Name, IReadOnlyList<SqlColumnInfo> Key);

    /// <param name="tables">The tables that links may point at.</param>
    public LinkSuggestions(SqlDialect dialect, IEnumerable<SqlTableInfo> tables)
    {
        _dialect = dialect;
        List<Target> targets = [.. tables.Select(t => new Target(t, TableWord(t.Name), KeyOf(t))).Where(t => t.Key.Count > 0)];
        _byName = targets.GroupBy(t => t.Name).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        _several = [.. targets.Where(t => t.Key.Count > 1)];
        _byKeyColumn = targets.Where(t => t.Key.Count == 1).ToLookup(t => Join(Words(t.Key[0].Name)), StringComparer.Ordinal);
    }

    /// <summary>What the columns of one table seem to point at.</summary>
    public IEnumerable<SuggestedLink> From(SqlTableInfo table)
    {
        var ownKey = KeyOf(table);
        foreach (var column in table.Columns)
        {
            var words = Words(column.Name);
            var isOwnKey = ownKey.Count == 1 && ownKey[0] == column;
            var stem = Stem(words);
            var found = new HashSet<SqlTableInfo>(ReferenceEqualityComparer.Instance);

            if (stem.Count > 0 && stem.Count < words.Count)
            {
                // The longest name wins: BillingCustomerId is about Customers, unless there are BillingCustomers.
                for (var skip = 0; skip < stem.Count && found.Count == 0; skip++)
                {
                    foreach (var target in Near(table, _byName.GetValueOrDefault(Join(stem.Skip(skip)))))
                    {
                        if (target.Key.Count != 1 || !Fits(column, target.Key[0]) || (target.Table == table && (isOwnKey || skip == 0)) || !found.Add(target.Table))
                            continue;
                        yield return new(table, [column], target.Table, target.Key,
                            $"{column.Name} {(skip == 0 ? "names" : "ends with the name of")} {target.Table.DisplayName}, whose key is {target.Key[0].Name}.");
                    }
                }
                if (found.Count == 0 && !isOwnKey && ownKey.Count == 1 && stem.All(s_ownWords.Contains) && Fits(column, ownKey[0]))
                {
                    yield return new(table, [column], table, ownKey, $"{column.Name} seems to be another row of the same table.");
                    continue;
                }
            }

            // The key's own name says enough only when it isn't just "Id", and when this isn't simply this table's key as well.
            if (found.Count == 0 && !isOwnKey && !words.All(s_keyWords.Contains))
            {
                foreach (var target in Near(table, _byKeyColumn[Join(words)]))
                    if (target.Table != table && Fits(column, target.Key[0]) && !LooksLikeAnotherTablesName(target, words))
                        yield return new(table, [column], target.Table, target.Key, $"{column.Name} has the same name as the key of {target.Table.DisplayName}.");
            }
        }

        foreach (var several in SeveralColumns(table, ownKey))
            yield return several;
    }

    /// <summary>Keys of several columns, when the table has all of them under the same names.</summary>
    private IEnumerable<SuggestedLink> SeveralColumns(SqlTableInfo table, IReadOnlyList<SqlColumnInfo> ownKey)
    {
        var byWord = table.Columns.GroupBy(c => Join(Words(c.Name))).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var target in _several)
        {
            if (target.Table == table || target.Table.Schema != table.Schema)
                continue;
            var columns = target.Key.Select(k => byWord.GetValueOrDefault(Join(Words(k.Name)))).ToList();
            if (columns.Any(c => c is null) || target.Key.Where((k, i) => !Fits(columns[i]!, k)).Any() || (ownKey.Count == columns.Count && ownKey.All(columns.Contains)))
                continue;
            yield return new(table, columns!, target.Table, target.Key, $"{string.Join(" and ", target.Key.Select(k => k.Name))} are together the key of {target.Table.DisplayName}.");
        }
    }

    /// <summary>Tables of the same schema, when there are any with the name.</summary>
    private static IEnumerable<Target> Near(SqlTableInfo table, IEnumerable<Target>? targets)
    {
        var all = targets?.ToList() ?? [];
        return all.Any(t => t.Table.Schema == table.Schema) ? all.Where(t => t.Table.Schema == table.Schema) : all;
    }

    /// <summary>A table that shares its key with a main one (OrderNotes.OrderId, with Orders there too) isn't what the column means.</summary>
    private bool LooksLikeAnotherTablesName(Target target, IReadOnlyList<string> words) =>
        _byName.TryGetValue(Join(Stem(words)), out var named) && named.Any(n => n.Table != target.Table);

    private static IReadOnlyList<SqlColumnInfo> KeyOf(SqlTableInfo table)
    {
        if (table.PrimaryKey is { } key)
            return Columns(key);
        if (table.Indexes.FirstOrDefault(i => i.IsUnique) is { } unique)
            return Columns(unique);
        var name = TableWord(table.Name);
        return table.Columns.FirstOrDefault(c => Join(Words(c.Name)) is var word && (word == "id" || word == name + "id")) is { } id ? [id] : [];

        IReadOnlyList<SqlColumnInfo> Columns(SqlKeyInfo info)
        {
            var found = info.Columns.Select(c => MappedDatabase.FindColumn(table, c)).OfType<SqlColumnInfo>().ToList();
            return found.Count == info.Columns.Count ? found : [];
        }
    }

    private bool Fits(SqlColumnInfo a, SqlColumnInfo b)
    {
        var (first, second) = (Group(a), Group(b));
        return first == second && (first != SqlValueKind.Other || string.Equals(a.DataType, b.DataType, StringComparison.OrdinalIgnoreCase));

        SqlValueKind Group(SqlColumnInfo column) => _dialect.KindOf(column) switch
        {
            SqlValueKind.Byte or SqlValueKind.Int16 or SqlValueKind.Int32 or SqlValueKind.Int64 => SqlValueKind.Int64,
            SqlValueKind.Decimal when column.Scale is null or 0 => SqlValueKind.Int64,
            var kind => kind,
        };
    }

    /// <summary>The words of a column's name without the ones that only say it is a key.</summary>
    private static List<string> Stem(IReadOnlyList<string> words)
    {
        var stem = words.ToList();
        while (stem.Count > 1 && s_prefixes.Contains(stem[0]))
            stem.RemoveAt(0);
        while (stem.Count > 0 && s_keyWords.Contains(stem[^1]))
            stem.RemoveAt(stem.Count - 1);
        return stem;
    }

    /// <summary>A table's name as one word in the singular, so that Customers, customer and tbl_customers are the same.</summary>
    private static string TableWord(string name)
    {
        var words = Words(name);
        if (words.Count > 1 && s_tablePrefixes.Contains(words[0]))
            words.RemoveAt(0);
        return Join(words);
    }

    private static string Join(IEnumerable<string> words)
    {
        var all = words.ToList();
        return all.Count == 0 ? "" : string.Concat(all.SkipLast(1)) + Singular(all[^1]);
    }

    private static string Singular(string word) =>
        word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal) ? word[..^3] + "y"
        : word.Length > 4 && (word.EndsWith("sses", StringComparison.Ordinal) || word.EndsWith("xes", StringComparison.Ordinal) || word.EndsWith("ches", StringComparison.Ordinal)
            || word.EndsWith("shes", StringComparison.Ordinal) || (word.EndsWith("uses", StringComparison.Ordinal) && !word.EndsWith("ouses", StringComparison.Ordinal))) ? word[..^2]
        : word.Length > 2 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal) && !word.EndsWith("us", StringComparison.Ordinal) ? word[..^1]
        : word;

    /// <summary>The words of a name, in lower case: BillingCustomerID, billing_customer_id and "Billing customer id" are the same three.</summary>
    internal static List<string> Words(string name) => [.. WordPattern().Matches(name).Select(m => m.Value.ToLowerInvariant())];

    [GeneratedRegex(@"\p{Lu}+(?!\p{Ll})|\p{Lu}?[\p{Ll}\p{Lo}\p{Lm}\p{M}]+|\p{Nd}+")]
    private static partial Regex WordPattern();
}
