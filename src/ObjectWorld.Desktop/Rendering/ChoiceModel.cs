using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>
/// The choices a data source gives a dropdown or autocomplete box (Spec 22 §2): the values of one
/// column, each listed once, with what is shown for each.
/// </summary>
internal sealed record Choices(IReadOnlyList<string> Values, IReadOnlyList<string> Labels, string? Problem)
{
    public static readonly Choices None = new([], [], null);

    /// <param name="column">The column holding the values; empty means the first.</param>
    /// <param name="labelColumn">The column shown; empty shows the values.</param>
    public static Choices From(DataResult? result, string column, string labelColumn)
    {
        if (result is null)
            return new([], [], "No data yet");
        var value = StatTileModel.ColumnIndex(result, column);
        if (value < 0)
            return new([], [], column.Length > 0 ? $"No column named '{column}'" : "No columns");
        var label = labelColumn.Length > 0 ? StatTileModel.ColumnIndex(result, labelColumn) : value;
        if (label < 0)
            return new([], [], $"No column named '{labelColumn}'");

        var values = new List<string>();
        var labels = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var row = 0; row < result.RowCount && values.Count < BuiltInTypes.MaxChoiceItems; row++)
        {
            var text = ValueText.Format(result.GetValue(row, value));
            if (text.Length == 0 || !seen.Add(text))
                continue;
            values.Add(text);
            labels.Add(label == value ? text : ValueText.Format(result.GetValue(row, label)));
        }
        return new(values, labels, null);
    }

    /// <summary>Whether a result that has the column no longer holds <paramref name="selected"/> in it.</summary>
    public static bool Lacks(DataResult? result, string column, string selected)
    {
        if (result is null || selected.Length == 0)
            return false;
        var index = StatTileModel.ColumnIndex(result, column);
        return index >= 0 && !Enumerable.Range(0, result.RowCount).Any(r => ValueText.Format(result.GetValue(r, index)) == selected);
    }
}
