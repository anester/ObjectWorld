using System.Globalization;
using System.Text;

namespace ObjectWorld.Extensibility.Sql;

/// <summary>The rows of one section as they were: texts only, by key.</summary>
/// <param name="HasKeys">Without keys, rows can only be there or not: a changed one is a removed and an added one.</param>
public sealed record SnapshotSection(string Name, IReadOnlyList<string> Columns, IReadOnlyList<(string Key, IReadOnlyList<string?> Values)> Rows, bool HasKeys, bool Truncated)
{
    public static SnapshotSection Of(string name, RecordRows rows)
    {
        var hasKeys = rows.Rows.All(r => r.Key is not null);
        var first = rows.Rows.FirstOrDefault();
        var used = new Dictionary<string, int>(StringComparer.Ordinal);
        return new(name, first is null ? [] : [.. first.Cells.Select(c => c.Column.Name), .. first.Way.Select(w => $"{w.Title}.{w.Cell.Column.Name}")],
            [.. rows.Rows.Select(r => (Key: Unique(r.Key?.Text ?? ""), Values: (IReadOnlyList<string?>)[.. r.Cells.Select(c => c.Value?.Text), .. r.Way.Select(w => w.Cell.Value?.Text)]))], hasKeys, rows.Truncated);

        // The same row can be there twice, with other values of a table on the way.
        string Unique(string key)
        {
            var n = used[key] = used.GetValueOrDefault(key) + 1;
            return n == 1 ? key : $"{key} ({n})";
        }
    }
}

/// <summary>A record and its sections at one moment, in memory only (Spec 44.11).</summary>
public sealed record RecordSnapshot(DateTimeOffset Time, string Connection, RecordKey Key, string Title, SnapshotSection Record, IReadOnlyList<SnapshotSection> Sections)
{
    /// <summary>Rows of each section that are remembered.</summary>
    public const int MaxRows = 1000;

    public override string ToString() => $"{Title} · {Connection} · {Time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture)}";
}

public enum RowChange { Added, Removed, Changed }

/// <param name="Column">Null for a row that was added or removed.</param>
public sealed record RecordDifference(string Section, RowChange Change, string Row, string? Column, string? Before, string? After);

/// <summary>What is different between two snapshots, by key.</summary>
public sealed record RecordComparison(RecordSnapshot Before, RecordSnapshot After, IReadOnlyList<RecordDifference> Differences, IReadOnlyList<string> Notes)
{
    /// <param name="leaveOut">Columns that don't matter, such as a modified date; in any table.</param>
    public static RecordComparison Compare(RecordSnapshot before, RecordSnapshot after, IReadOnlyCollection<string> leaveOut)
    {
        var ignored = leaveOut.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var differences = new List<RecordDifference>();
        var notes = new List<string> { "The two were read at slightly different moments, and each section by itself." };
        Section(before.Record, after.Record);
        foreach (var name in before.Sections.Concat(after.Sections).Select(s => s.Name).Distinct(StringComparer.Ordinal))
        {
            var (first, second) = (before.Sections.FirstOrDefault(s => s.Name == name), after.Sections.FirstOrDefault(s => s.Name == name));
            if (first is null || second is null)
                notes.Add($"{name} was only read {(first is null ? "the second" : "the first")} time, so it isn't compared.");
            else
                Section(first, second);
        }
        return new(before, after, differences, notes);

        void Section(SnapshotSection a, SnapshotSection b)
        {
            if (a.Truncated || b.Truncated)
                notes.Add($"{a.Name} has more than {RecordSnapshot.MaxRows:N0} rows. Only the first were compared, so some may look added or removed.");
            if (!a.HasKeys || !b.HasKeys)
            {
                notes.Add($"{a.Name} has no key, so a changed row is shown as a removed and an added one.");
                WithoutKeys(a, b);
                return;
            }
            var later = b.Rows.ToDictionary(r => r.Key, r => r.Values, StringComparer.Ordinal);
            foreach (var (key, values) in a.Rows)
            {
                if (!later.Remove(key, out var now))
                {
                    differences.Add(new(a.Name, RowChange.Removed, key, null, Line(a, values), null));
                    continue;
                }
                foreach (var (column, i) in a.Columns.Select((c, i) => (c, i)).Where(c => !IsIgnored(c.c)))
                {
                    var j = IndexOf(b.Columns, column);
                    if (j >= 0 && !string.Equals(values[i], now[j], StringComparison.Ordinal))
                        differences.Add(new(a.Name, RowChange.Changed, key, column, values[i], now[j]));
                }
            }
            foreach (var (key, values) in b.Rows.Where(r => later.ContainsKey(r.Key)))
                differences.Add(new(a.Name, RowChange.Added, key, null, null, Line(b, values)));
        }

        void WithoutKeys(SnapshotSection a, SnapshotSection b)
        {
            var left = b.Rows.Select(r => Line(b, r.Values)).ToList();
            foreach (var line in a.Rows.Select(r => Line(a, r.Values)))
                if (!left.Remove(line))
                    differences.Add(new(a.Name, RowChange.Removed, "", null, line, null));
            differences.AddRange(left.Select(line => new RecordDifference(a.Name, RowChange.Added, "", null, null, line)));
        }

        string Line(SnapshotSection section, IReadOnlyList<string?> values) =>
            string.Join(", ", section.Columns.Select((c, i) => (c, Value: values[i])).Where(c => !IsIgnored(c.c) && c.Value is not null).Select(c => $"{c.c}: {c.Value}"));

        bool IsIgnored(string column) => ignored.Contains(column) || ignored.Contains(column[(column.LastIndexOf('.') + 1)..]);

        static int IndexOf(IReadOnlyList<string> columns, string name)
        {
            for (var i = 0; i < columns.Count; i++)
                if (string.Equals(columns[i], name, StringComparison.OrdinalIgnoreCase))
                    return i;
            return -1;
        }
    }

    public string ToText()
    {
        var text = new StringBuilder($"{Before}\n{After}\n");
        foreach (var note in Notes)
            text.Append(note).Append('\n');
        if (Differences.Count == 0)
            text.Append("\nNothing is different.\n");
        foreach (var section in Differences.GroupBy(d => d.Section))
        {
            text.Append('\n').Append(section.Key).Append('\n');
            foreach (var d in section)
                text.Append(d.Change switch
                {
                    RowChange.Added => $"  + {d.Row}  {d.After}\n",
                    RowChange.Removed => $"  - {d.Row}  {d.Before}\n",
                    _ => $"  * {d.Row}  {d.Column}: {d.Before ?? "(empty)"} → {d.After ?? "(empty)"}\n",
                });
        }
        return text.ToString();
    }

    public string ToCsv()
    {
        var text = new StringBuilder("Section,Change,Row,Column,Before,After\r\n");
        foreach (var d in Differences)
            text.AppendJoin(',', new[] { d.Section, d.Change.ToString(), d.Row, d.Column, d.Before, d.After }.Select(Cell)).Append("\r\n");
        return text.ToString();

        // A spreadsheet runs a cell that begins like a formula, and these values come from a database.
        static string Cell(string? value)
        {
            value ??= "";
            if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                value = "'" + value;
            return value.AsSpan().IndexOfAny("\",\r\n") >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
        }
    }
}
