using System.Globalization;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Hosting;

/// <summary>
/// A table document as a data source (Spec 34 §4): grids, charts, lists and drop-downs use it as their <c>source</c>, with
/// typed columns. It publishes again when the table changes. A text document publishes an empty result.
/// </summary>
public sealed class DocumentRuntime : DataSourceRuntime
{
    public DocumentRuntime(ObjectRuntimeContext context) : base(context)
    {
        if (context.World.TryGetSnapshot(context.Id) is { } snapshot)
            Load(snapshot);
    }

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys)
    {
        if (keys.Any(k => k is "kind" or "content" or "columns"))
            Load(snapshot);
    }

    private void Load(ObjectSnapshot snapshot) =>
        Publish(Build(snapshot.GetProperty("kind").AsString(), snapshot.GetProperty("columns").AsString(), snapshot.GetProperty("content").AsString(), Context.Services.Time.GetUtcNow()));

    /// <summary>The result of a document: its table with a column kind per type, or an empty result for text.</summary>
    public static DataResult Build(string kind, string columns, string content, DateTimeOffset producedAt)
    {
        if (kind != DocumentKinds.Table)
            return new DataResultBuilder([]).Build(producedAt);
        var table = DocumentTable.Parse(columns, content, out _);
        var kinds = table.Columns.Select(c => c.Type switch
        {
            DocumentColumnType.Number => ValueKind.Double,
            DocumentColumnType.Bool => ValueKind.Bool,
            DocumentColumnType.Date => ValueKind.DateTime,
            _ => ValueKind.String,
        }).ToList();
        var builder = new DataResultBuilder(table.Columns.Take(DataResult.MaxColumns).Select((c, i) => new DataColumn(c.Name, kinds[i])));
        foreach (var row in table.Rows)
        {
            if (!builder.AddRow([.. table.Columns.Take(DataResult.MaxColumns).Select((c, i) => Cell(row[i], kinds[i]))]))
                break;
        }
        return builder.Build(producedAt);
    }

    private static WorldValue Cell(string? text, ValueKind kind)
    {
        if (string.IsNullOrEmpty(text))
            return WorldValue.Null;
        return kind switch
        {
            ValueKind.Double when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) => WorldValue.Of(n),
            ValueKind.Bool => WorldValue.Of(text == "true"),
            ValueKind.DateTime when DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) => WorldValue.Of(d),
            _ => WorldValue.Of(text),
        };
    }
}
