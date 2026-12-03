using System.Globalization;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>Formats world values for editing and parses edited text back, using invariant culture.</summary>
public static class ValueText
{
    public static bool IsEditable(ValueKind kind) => kind is
        ValueKind.Bool or ValueKind.Int or ValueKind.Double or ValueKind.String or ValueKind.DateTime;

    public static string Format(WorldValue value) => value switch
    {
        StringValue s => s.Value,
        NullValue => "",
        _ => value.ToString() ?? "",
    };

    /// <returns>An error message, or null when <paramref name="value"/> was parsed.</returns>
    public static string? TryParse(string text, ValueKind kind, out WorldValue value)
    {
        value = WorldValue.Null;
        var trimmed = text.Trim();
        switch (kind)
        {
            case ValueKind.String:
                value = WorldValue.Of(text);
                return null;
            case ValueKind.Bool when bool.TryParse(trimmed, out var b):
                value = WorldValue.Of(b);
                return null;
            case ValueKind.Int when long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i):
                value = WorldValue.Of(i);
                return null;
            case ValueKind.Double when double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d):
                value = WorldValue.Of(d);
                return null;
            case ValueKind.DateTime when DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t):
                value = WorldValue.Of(t);
                return null;
            case ValueKind.Bool:
                return "Enter true or false.";
            case ValueKind.Int:
                return "Enter a whole number.";
            case ValueKind.Double:
                return "Enter a finite number (use '.' as the decimal separator).";
            case ValueKind.DateTime:
                return "Enter a date and time, e.g. 2026-01-31T09:00:00Z.";
            default:
                return $"{kind} values cannot be edited as text.";
        }
    }
}
