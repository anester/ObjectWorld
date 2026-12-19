using System.Globalization;
using System.Text.RegularExpressions;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>Continuing a series when the cells look like one: <c>1, 2</c> gives <c>3</c>, <c>Mon</c> gives <c>Tue</c>, <c>Item 1</c> gives <c>Item 2</c>.</summary>
public static partial class SeriesFill
{
    private static readonly string[] Weekdays = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];
    private static readonly string[] Months = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    [GeneratedRegex(@"^(?<head>.*?)(?<n>-?\d+)(?<tail>\D*)$")]
    private static partial Regex Numbered();

    /// <summary>
    /// The values that continue <paramref name="source"/> for <paramref name="count"/> more cells (going backwards when <paramref name="forward"/> is false).
    /// A source that is not a series is repeated. <paramref name="series"/> asks for a series even from one number.
    /// </summary>
    public static List<CellValue> Continue(IReadOnlyList<CellValue> source, int count, bool forward, bool series)
    {
        var result = new List<CellValue>(count);
        if (count <= 0 || source.Count == 0) return result;
        if (TryNumbers(source, series, out var numbers))
        {
            var step = numbers.Count >= 2 ? (numbers[^1] - numbers[0]) / (numbers.Count - 1) : 1;
            for (var i = 1; i <= count; i++)
                result.Add(CellValue.Of(forward ? numbers[^1] + step * i : numbers[0] - step * i));
            return result;
        }
        if (TryNamed(source, count, forward, out var named)) return named;
        if (TryNumberedText(source, count, forward, series, out var numberedText)) return numberedText;
        for (var i = 0; i < count; i++)
            result.Add(forward ? source[i % source.Count] : source[(source.Count - 1 - i % source.Count)]);
        return result;
    }

    private static bool TryNumbers(IReadOnlyList<CellValue> source, bool series, out List<double> numbers)
    {
        numbers = [];
        if (source.Any(v => v.Kind != CellValueKind.Number)) return false;
        if (source.Count == 1 && !series) return false;
        numbers = [.. source.Select(v => v.Number)];
        if (numbers.Count >= 3)
        {
            var step = numbers[1] - numbers[0];
            for (var i = 2; i < numbers.Count; i++)
                if (Math.Abs(numbers[i] - numbers[i - 1] - step) > 1e-9 * Math.Max(1, Math.Abs(step))) return !series ? false : true;
        }
        return true;
    }

    private static bool TryNamed(IReadOnlyList<CellValue> source, int count, bool forward, out List<CellValue> result)
    {
        result = [];
        if (source.Count == 0 || source.Any(v => v.Kind != CellValueKind.Text)) return false;
        foreach (var list in new[] { Weekdays, Months })
        foreach (var length in new[] { 0, 3 })
        {
            var names = length == 0 ? list : list.Select(n => n[..3]).ToArray();
            var indexes = new List<int>();
            foreach (var v in source)
            {
                var at = Array.FindIndex(names, n => string.Equals(n, v.Text, StringComparison.OrdinalIgnoreCase));
                if (at < 0) break;
                indexes.Add(at);
            }
            if (indexes.Count != source.Count) continue;
            var step = indexes.Count >= 2 ? indexes[1] - indexes[0] : 1;
            if (step == 0) step = 1;
            var template = source[forward ? ^1 : 0].Text;
            var upper = template.All(c => !char.IsLetter(c) || char.IsUpper(c)) && template.Length > 1;
            var lower = template.All(c => !char.IsLetter(c) || char.IsLower(c));
            var from = forward ? indexes[^1] : indexes[0];
            for (var i = 1; i <= count; i++)
            {
                var n = names[(((from + (forward ? step : -step) * i) % names.Length) + names.Length) % names.Length];
                result.Add(CellValue.Of(upper ? n.ToUpperInvariant() : lower ? n.ToLowerInvariant() : n));
            }
            return true;
        }
        return false;
    }

    private static bool TryNumberedText(IReadOnlyList<CellValue> source, int count, bool forward, bool series, out List<CellValue> result)
    {
        result = [];
        var parts = new List<(string Head, long N, string Tail)>();
        foreach (var v in source)
        {
            if (v.Kind != CellValueKind.Text || Numbered().Match(v.Text) is not { Success: true } m || !long.TryParse(m.Groups["n"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) return false;
            parts.Add((m.Groups["head"].Value, n, m.Groups["tail"].Value));
        }
        if (parts.Any(p => p.Head != parts[0].Head || p.Tail != parts[0].Tail)) return false;
        var step = parts.Count >= 2 ? (parts[^1].N - parts[0].N) / (parts.Count - 1) : 1;
        var edge = forward ? parts[^1] : parts[0];
        for (var i = 1; i <= count; i++)
            result.Add(CellValue.Of(edge.Head + (forward ? edge.N + step * i : edge.N - step * i).ToString(CultureInfo.InvariantCulture) + edge.Tail));
        return true;
    }
}
