using System.Globalization;
using System.Text.Json;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Schema;

/// <summary>A Variable's <c>kind</c> (Spec 13 §4).</summary>
public static class VariableKinds
{
    public const string Text = "text";
    public const string Number = "number";
    public const string TrueFalse = "truefalse";
    public const string Json = "json";
    public static readonly string[] All = [Text, Number, TrueFalse, Json];
}

/// <summary>
/// A Variable's value is stored as text, whatever its kind: the number or <c>true</c> written
/// invariantly, or the JSON itself. This converts between that and .NET values.
/// </summary>
public static class VariableValues
{
    /// <summary>What a variable of this kind holds before anything is set.</summary>
    public static string DefaultFor(string kind) => kind.ToLowerInvariant() switch
    {
        VariableKinds.Number => "0",
        VariableKinds.TrueFalse => "false",
        VariableKinds.Json => "null",
        _ => "",
    };

    /// <summary>Why <paramref name="text"/> isn't a value of this kind, or null if it is.</summary>
    public static string? Check(string kind, string text)
    {
        switch (kind.ToLowerInvariant())
        {
            case VariableKinds.Number:
                return TryNumber(text, out _) ? null : $"'{Shorten(text)}' is not a number.";
            case VariableKinds.TrueFalse:
                return bool.TryParse(text, out _) ? null : $"'{Shorten(text)}' is not true or false.";
            case VariableKinds.Json:
                try
                {
                    using var _ = JsonDocument.Parse(text);
                    return null;
                }
                catch (JsonException ex)
                {
                    return $"The value is not valid JSON: {ex.Message}";
                }
            default:
                return null;
        }
    }

    /// <summary>
    /// The value as scripts see it: a string, a double, a bool, or for JSON the matching mix of
    /// <c>Dictionary&lt;string, object?&gt;</c>, <c>List&lt;object?&gt;</c>, strings, doubles, bools and null.
    /// </summary>
    public static object? Read(string kind, string text)
    {
        // A file or an initial property can hold anything; such a value reads as the kind's default.
        if (Check(kind, text) is not null)
            text = DefaultFor(kind);
        switch (kind.ToLowerInvariant())
        {
            case VariableKinds.Number:
                TryNumber(text, out var number);
                return number;
            case VariableKinds.TrueFalse:
                return bool.Parse(text);
            case VariableKinds.Json:
                using (var document = JsonDocument.Parse(text))
                    return FromJson(document.RootElement);
            default:
                return text;
        }
    }

    /// <summary>The stored text for a value a script assigned.</summary>
    /// <exception cref="WorldException">The value doesn't fit the kind.</exception>
    public static string Write(string kind, object? value)
    {
        switch (kind.ToLowerInvariant())
        {
            case VariableKinds.Number:
                var text = value switch
                {
                    double d => d.ToString("R", CultureInfo.InvariantCulture),
                    float f => ((double)f).ToString("R", CultureInfo.InvariantCulture),
                    _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
                };
                return TryNumber(text, out _) ? text : throw new WorldException($"A number variable can't hold '{Shorten(text)}'.");
            case VariableKinds.TrueFalse:
                return value switch
                {
                    bool b => b ? "true" : "false",
                    string s when bool.TryParse(s, out var parsed) => parsed ? "true" : "false",
                    _ => throw new WorldException($"A true/false variable can't hold '{Shorten(value?.ToString() ?? "null")}'."),
                };
            case VariableKinds.Json:
                try
                {
                    return JsonSerializer.Serialize(value);
                }
                catch (Exception ex) when (ex is NotSupportedException or JsonException)
                {
                    throw new WorldException($"The value can't be written as JSON: {ex.Message}");
                }
            default:
                return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }
    }

    /// <summary>The value as a world value, for a Changed event's data. JSON stays as its text.</summary>
    public static WorldValue ToEventData(string kind, string text) =>
        Read(kind, text) switch
        {
            double d when kind.Equals(VariableKinds.Number, StringComparison.OrdinalIgnoreCase) => WorldValue.Of(d),
            bool b when kind.Equals(VariableKinds.TrueFalse, StringComparison.OrdinalIgnoreCase) => WorldValue.Of(b),
            _ => WorldValue.Of(text),
        };

    private static bool TryNumber(string text, out double number) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);

    private static object? FromJson(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().GroupBy(p => p.Name).ToDictionary(g => g.Key, g => FromJson(g.Last().Value)),
        JsonValueKind.Array => element.EnumerateArray().Select(FromJson).ToList(),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

    private static string Shorten(string text) => text.Length <= 40 ? text : text[..40] + "…";
}
