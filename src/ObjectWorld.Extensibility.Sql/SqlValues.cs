using System.Data;
using System.Data.Common;
using System.Globalization;

namespace ObjectWorld.Extensibility.Sql;

/// <summary>What a column holds, whatever its database calls the type.</summary>
public enum SqlValueKind { Text, Int16, Int32, Int64, Byte, Decimal, Double, Single, Bool, Guid, Date, DateTime, DateTimeOffset, Time, Binary, Other }

/// <summary>
/// A value exactly as the driver gave it, with its column. World values lose digits, bytes and the last
/// parts of a second, so a key is kept like this to find its row again. Lives in memory only.
/// </summary>
public sealed class SqlExactValue(SqlColumnInfo column, object value) : IEquatable<SqlExactValue>
{
    public SqlColumnInfo Column { get; } = column;

    /// <summary>Never null: NULL identifies nothing.</summary>
    public object Value { get; } = value is null or DBNull ? throw new ArgumentException("NULL is not a key value.", nameof(value)) : value;

    /// <summary>For people; every digit is there.</summary>
    public string Text => Value switch
    {
        string s => s,
        byte[] bytes => "0x" + Convert.ToHexString(bytes),
        DateTime d => d.ToString(d.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTimeOffset d => d.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => Value.ToString() ?? "",
    };

    public bool Equals(SqlExactValue? other) => other is not null
        && (Value is byte[] a && other.Value is byte[] b ? a.AsSpan().SequenceEqual(b) : Value.Equals(other.Value));

    public override bool Equals(object? obj) => Equals(obj as SqlExactValue);

    public override int GetHashCode() => Value is byte[] bytes ? Convert.ToHexString(bytes).GetHashCode(StringComparison.Ordinal) : Value.GetHashCode();

    public override string ToString() => Text;

    /// <summary>Turns what someone typed into a value of the column's type.</summary>
    /// <exception cref="FormatException">It doesn't fit; the message says why.</exception>
    public static SqlExactValue Parse(SqlDialect dialect, SqlColumnInfo column, string text)
    {
        var kind = dialect.KindOf(column);
        var trimmed = text.Trim();
        const NumberStyles whole = NumberStyles.AllowLeadingSign;
        var invariant = CultureInfo.InvariantCulture;
        object? value = kind switch
        {
            SqlValueKind.Text => column.MaxLength is { } max && text.Length > max
                ? throw new FormatException($"{column.Name} holds at most {max} characters, and this has {text.Length}.")
                : text,
            SqlValueKind.Byte => byte.TryParse(trimmed, whole, invariant, out var v) ? v : null,
            SqlValueKind.Int16 => short.TryParse(trimmed, whole, invariant, out var v) ? v : null,
            SqlValueKind.Int32 => int.TryParse(trimmed, whole, invariant, out var v) ? v : null,
            SqlValueKind.Int64 => long.TryParse(trimmed, whole, invariant, out var v) ? v : null,
            SqlValueKind.Decimal => ParseDecimal(column, trimmed),
            SqlValueKind.Double => double.TryParse(trimmed, NumberStyles.Float, invariant, out var v) && double.IsFinite(v) ? v : null,
            SqlValueKind.Single => float.TryParse(trimmed, NumberStyles.Float, invariant, out var v) && float.IsFinite(v) ? v : null,
            SqlValueKind.Bool => trimmed.ToLowerInvariant() switch { "1" or "true" or "yes" => true, "0" or "false" or "no" => false, _ => null },
            SqlValueKind.Guid => Guid.TryParse(trimmed, out var v) ? v : null,
            SqlValueKind.Date => DateTime.TryParseExact(trimmed, "yyyy-MM-dd", invariant, DateTimeStyles.None, out var v) ? v : null,
            SqlValueKind.DateTime => DateTime.TryParse(trimmed, invariant, DateTimeStyles.None, out var v) && v.Kind == DateTimeKind.Unspecified && char.IsAsciiDigit(trimmed[0]) ? v : null,
            SqlValueKind.DateTimeOffset => DateTimeOffset.TryParse(trimmed, invariant, DateTimeStyles.AssumeUniversal, out var v) ? v.ToUniversalTime() : null,
            SqlValueKind.Time => TimeSpan.TryParse(trimmed, invariant, out var v) && v >= TimeSpan.Zero && v < TimeSpan.FromDays(1) ? v : null,
            SqlValueKind.Binary => ParseBinary(trimmed),
            _ => text,
        };
        return value is null
            ? throw new FormatException($"'{(text.Length > 60 ? text[..60] + "…" : text)}' is not a value for {column.Name}, which is {column.DisplayType}{Example(kind)}.")
            : new SqlExactValue(column, value);
    }

    private static string Example(SqlValueKind kind) => kind switch
    {
        SqlValueKind.Date => " (write 2026-12-27)",
        SqlValueKind.DateTime => " (write 2026-12-27 14:30:00)",
        SqlValueKind.DateTimeOffset => " (write 2026-12-27 14:30:00 +02:00)",
        SqlValueKind.Binary => " (write 0x and hexadecimal digits)",
        SqlValueKind.Decimal => " (write 1234.56)",
        _ => "",
    };

    /// <summary>Digits are counted in the text, since a <see cref="decimal"/> holds only 28 of the 38 a database can. Longer ones stay text.</summary>
    private static object? ParseDecimal(SqlColumnInfo column, string text)
    {
        var digits = text.TrimStart('-', '+');
        var parts = digits.Split('.');
        if (digits.Length == 0 || digits == "." || text.Length - digits.Length > 1 || parts.Length > 2 || parts.Any(p => !p.All(char.IsAsciiDigit)))
            return null;
        var whole = parts[0].TrimStart('0');
        var fraction = parts.Length == 2 ? parts[1].TrimEnd('0') : "";
        if (column.Precision is { } precision && (fraction.Length > (column.Scale ?? 0) || whole.Length > precision - (column.Scale ?? 0)))
            throw new FormatException($"{column.Name} is {column.DisplayType}, and {text} has more digits than that.");
        var plain = (text[0] == '-' ? "-" : "") + (whole.Length == 0 ? "0" : whole) + (fraction.Length == 0 ? "" : "." + fraction);
        return IsWide(column) || whole.Length + fraction.Length > 28 ? plain : decimal.Parse(plain, NumberStyles.Number, CultureInfo.InvariantCulture);
    }

    /// <summary>Whether a number column can hold more digits than a <see cref="decimal"/>, so that its values travel as text.</summary>
    public static bool IsWide(SqlColumnInfo column) => column.Precision > 28;

    private static byte[]? ParseBinary(string text)
    {
        if (!text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return null;
        try { return Convert.FromHexString(text[2..]); }
        catch (FormatException) { return null; }
    }

    /// <summary>The kind for the type names that databases share.</summary>
    internal static SqlValueKind CommonKind(string dataType) => dataType.ToLowerInvariant() switch
    {
        "char" or "varchar" or "text" or "nchar" or "nvarchar" or "ntext" or "character" or "character varying" or "bpchar" => SqlValueKind.Text,
        "tinyint" => SqlValueKind.Byte,
        "smallint" => SqlValueKind.Int16,
        "int" or "integer" => SqlValueKind.Int32,
        "bigint" => SqlValueKind.Int64,
        "decimal" or "numeric" or "money" or "smallmoney" => SqlValueKind.Decimal,
        "float" or "double precision" => SqlValueKind.Double,
        "real" => SqlValueKind.Single,
        "bit" or "boolean" => SqlValueKind.Bool,
        "uniqueidentifier" or "uuid" => SqlValueKind.Guid,
        "date" => SqlValueKind.Date,
        "datetime" or "smalldatetime" or "datetime2" or "timestamp" or "timestamp without time zone" => SqlValueKind.DateTime,
        "datetimeoffset" or "timestamp with time zone" => SqlValueKind.DateTimeOffset,
        "time" or "time without time zone" => SqlValueKind.Time,
        "binary" or "varbinary" or "image" or "rowversion" or "bytea" or "blob" => SqlValueKind.Binary,
        _ => SqlValueKind.Other,
    };

    /// <summary>
    /// Types a parameter like its column, so that the server compares without converting the column and
    /// can use its index: a Unicode parameter would make it read the whole of a non-Unicode one.
    /// </summary>
    internal static void SetType(DbParameter parameter, SqlColumnInfo column, SqlValueKind kind)
    {
        var name = column.DataType.ToLowerInvariant();
        DbType? type = kind switch
        {
            SqlValueKind.Text => (name[0] == 'n', name is "char" or "nchar" or "character" or "bpchar") switch
            {
                (true, true) => DbType.StringFixedLength,
                (true, false) => DbType.String,
                (false, true) => DbType.AnsiStringFixedLength,
                _ => DbType.AnsiString,
            },
            SqlValueKind.Byte => DbType.Byte,
            SqlValueKind.Int16 => DbType.Int16,
            SqlValueKind.Int32 => DbType.Int32,
            SqlValueKind.Int64 => DbType.Int64,
            SqlValueKind.Decimal => DbType.Decimal,
            SqlValueKind.Double => DbType.Double,
            SqlValueKind.Single => DbType.Single,
            SqlValueKind.Bool => DbType.Boolean,
            SqlValueKind.Guid => DbType.Guid,
            SqlValueKind.Date => DbType.Date,
            SqlValueKind.DateTime => name is "datetime" or "smalldatetime" ? DbType.DateTime : DbType.DateTime2,
            SqlValueKind.DateTimeOffset => DbType.DateTimeOffset,
            SqlValueKind.Time => DbType.Time,
            SqlValueKind.Binary => DbType.Binary,
            _ => null,
        };
        if (type is { } known)
            parameter.DbType = known;
        if (kind is SqlValueKind.Text or SqlValueKind.Binary && column.MaxLength is { } length)
            parameter.Size = length;
        if (kind == SqlValueKind.Decimal && column.Precision is { } precision)
        {
            parameter.Precision = (byte)precision;
            parameter.Scale = (byte)(column.Scale ?? 0);
        }
    }
}
