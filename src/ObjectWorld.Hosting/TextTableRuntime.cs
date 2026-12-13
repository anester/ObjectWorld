using System.Globalization;
using System.Text;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Hosting;

/// <summary>
/// A data source holding its own rows as CSV text: a header line, then one line per row. A column is
/// whole numbers, numbers, true/false or date-times when every value in it is, else text.
/// </summary>
public sealed class TextTableRuntime : DataSourceRuntime
{
    public const string CsvProperty = "csv";

    public TextTableRuntime(ObjectRuntimeContext context) : base(context)
    {
        if (context.World.TryGetSnapshot(context.Id) is { } snapshot)
            Load(snapshot);
    }

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys)
    {
        if (keys.Contains(CsvProperty))
            Load(snapshot);
    }

    private void Load(ObjectSnapshot snapshot) =>
        Publish(Parse(snapshot.GetProperty(CsvProperty).AsString(), Context.Services.Time.GetUtcNow()));

    /// <summary>The table in <paramref name="csv"/>, or null when it has no header.</summary>
    public static DataResult? Parse(string csv, DateTimeOffset producedAt)
    {
        var lines = Records(csv);
        if (lines.Count == 0)
            return null;
        var names = new List<string>();
        foreach (var header in lines[0].Take(DataResult.MaxColumns))
        {
            var name = header.Trim().Length > 0 ? header.Trim() : $"column{names.Count + 1}";
            var unique = name;
            for (var i = 2; names.Contains(unique, StringComparer.OrdinalIgnoreCase); i++)
                unique = $"{name}{i}";
            names.Add(unique);
        }
        var rows = lines.Skip(1).ToList();
        var columns = names.Select((_, c) => Column(rows.Select(r => c < r.Count ? r[c].Trim() : ""))).ToList();
        var builder = new DataResultBuilder(names.Select((n, c) => new DataColumn(n, columns[c].Kind)));
        foreach (var row in rows)
        {
            if (!builder.AddRow([.. columns.Select((column, c) => c < row.Count && row[c].Trim().Length > 0 ? column.Read(row[c].Trim())! : WorldValue.Null)]))
                break;
        }
        return builder.Build(producedAt);
    }

    private static readonly (ValueKind Kind, Func<string, WorldValue?> Read)[] Readers =
    [
        (ValueKind.Int, s => long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? WorldValue.Of(n) : null),
        (ValueKind.Double, s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? WorldValue.Of(n) : null),
        (ValueKind.Bool, s => bool.TryParse(s, out var b) ? WorldValue.Of(b) : null),
        (ValueKind.DateTime, s => s.Length >= 10 && s[4] == '-' && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? WorldValue.Of(t) : null),
    ];

    private static (ValueKind Kind, Func<string, WorldValue?> Read) Column(IEnumerable<string> values)
    {
        var present = values.Where(v => v.Length > 0).ToList();
        foreach (var reader in Readers)
        {
            if (present.Count > 0 && present.All(v => reader.Read(v) is not null))
                return reader;
        }
        return (ValueKind.String, s => WorldValue.Of(s));
    }

    // Comma-separated, with "quoted, values" and "" for a quote; blank lines are skipped.
    private static List<List<string>> Records(string csv)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i <= csv.Length; i++)
        {
            var c = i < csv.Length ? csv[i] : '\n';
            if (quoted && i < csv.Length)
            {
                if (c != '"')
                    field.Append(c);
                else if (i + 1 < csv.Length && csv[i + 1] == '"')
                    field.Append(csv[++i]);
                else
                    quoted = false;
            }
            else if (c == '"' && field.ToString().Trim().Length == 0)
            {
                field.Clear();
                quoted = true;
            }
            else if (c == ',' || c == '\n')
            {
                record.Add(field.ToString().TrimEnd('\r'));
                field.Clear();
                if (c == '\n')
                {
                    if (record.Count > 1 || record[0].Trim().Length > 0)
                        records.Add(record);
                    record = [];
                }
            }
            else
                field.Append(c);
        }
        return records;
    }
}
