using System.Globalization;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>A cell position, one-based as in A1 (row 1, column 1).</summary>
public readonly record struct CellAddress(int Row, int Column) : IComparable<CellAddress>
{
    public bool IsValid => Row is >= 1 and <= SpreadsheetLimits.MaxRows && Column is >= 1 and <= SpreadsheetLimits.MaxColumns;

    public override string ToString() => ColumnName(Column) + Row.ToString(CultureInfo.InvariantCulture);

    public int CompareTo(CellAddress other) => Row != other.Row ? Row.CompareTo(other.Row) : Column.CompareTo(other.Column);

    public static string ColumnName(int column)
    {
        Span<char> buffer = stackalloc char[3];
        var i = buffer.Length;
        for (var n = column; n > 0; n = (n - 1) / 26) buffer[--i] = (char)('A' + (n - 1) % 26);
        return new string(buffer[i..]);
    }

    /// <summary>"A" to "XFD" (any case) to 1 to 16384, or 0 when it isn't a column inside the grid.</summary>
    public static int ParseColumn(ReadOnlySpan<char> text)
    {
        if (text.Length is 0 or > 3) return 0;
        var n = 0;
        foreach (var c in text)
        {
            var u = char.ToUpperInvariant(c);
            if (u is < 'A' or > 'Z') return 0;
            n = n * 26 + (u - 'A' + 1);
        }
        return n <= SpreadsheetLimits.MaxColumns ? n : 0;
    }

    /// <summary>"B7" or "$B$7" (any case); false when malformed or outside the grid.</summary>
    public static bool TryParse(string? text, out CellAddress address)
    {
        address = default;
        if (string.IsNullOrEmpty(text)) return false;
        var s = text.AsSpan();
        var i = 0;
        if (i < s.Length && s[i] == '$') i++;
        var start = i;
        while (i < s.Length && char.IsAsciiLetter(s[i])) i++;
        var column = ParseColumn(s[start..i]);
        if (column == 0) return false;
        if (i < s.Length && s[i] == '$') i++;
        var digits = s[i..];
        if (digits.Length is 0 or > 7 || digits[0] == '0') return false;
        foreach (var d in digits) if (!char.IsAsciiDigit(d)) return false;
        var row = int.Parse(digits, CultureInfo.InvariantCulture);
        if (row > SpreadsheetLimits.MaxRows) return false;
        address = new CellAddress(row, column);
        return true;
    }
}
