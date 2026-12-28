namespace ObjectWorld.Extensibility.Sql.Tests;

public sealed class SqliteConformanceTests : SqlDialectConformance
{
    private readonly SqliteFixture _f = new();

    protected override SqlDialect Dialect { get; } = new SqliteDialect();
    protected override string ConnectionString => _f.ConnectionString;
    protected override string Schema => "main";
    protected override string? SlowQuery => null;

    protected override IReadOnlyList<(string Type, string[] Values)> KeyTypes =>
    [
        ("bigint", ["9223372036854775807", "-1"]),
        ("text", ["it's", "trailing  ", "trailing", "注文"]),
        ("blob", ["0x00FF10", "0x"]),
    ];

    public override void Dispose()
    {
        base.Dispose();
        _f.Dispose();
    }
}

/// <summary>Spec 44.3: what people type, and the text of built queries.</summary>
public sealed class SqlExactValueTests
{
    private static readonly SqliteDialect Dialect = new();

    private static string Parse(SqlColumnInfo column, string text) => SqlExactValue.Parse(Dialect, column, text).Text;

    [Theory]
    [InlineData("int", " 42 ", "42")]
    [InlineData("uuid", "{0F8FAD5B-D9CB-469F-A165-70867728950E}", "0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("datetime2", "2026-12-27 14:30:00.1234567", "2026-12-27 14:30:00.1234567")]
    [InlineData("date", "2026-12-27", "2026-12-27")]
    [InlineData("datetimeoffset", "2026-12-27 14:30:00 +02:00", "2026-12-27 12:30:00+00:00")]
    [InlineData("varbinary", "0x0aFF", "0x0AFF")]
    [InlineData("bit", "yes", "True")]
    [InlineData("varchar", " as typed ", " as typed ")]
    public void TypedText_BecomesTheColumnsType(string type, string text, string expected) => Assert.Equal(expected, Parse(new("Code", type), text));

    [Theory]
    [InlineData("int", "2147483648")]
    [InlineData("int", "1.5")]
    [InlineData("int", "")]
    [InlineData("tinyint", "-1")]
    [InlineData("uuid", "A-1042")]
    [InlineData("date", "27/12/2026")]
    [InlineData("datetime2", "")]
    [InlineData("varbinary", "0x0")]
    [InlineData("decimal", "1,5")]
    [InlineData("decimal", "")]
    [InlineData("bit", "2")]
    public void WhatDoesNotFit_IsRefused_NamingTheColumn(string type, string text) =>
        Assert.Contains("Code", Assert.Throws<FormatException>(() => Parse(new("Code", type), text)).Message);

    [Fact]
    public void LengthsAndDigits_AreChecked()
    {
        Assert.Throws<FormatException>(() => Parse(new("Code", "varchar") { MaxLength = 3 }, "abcd"));
        var money = new SqlColumnInfo("Total", "decimal") { Precision = 5, Scale = 2 };
        Assert.Equal("123.4", Parse(money, "0123.40"));
        Assert.Throws<FormatException>(() => Parse(money, "1234"));
        Assert.Throws<FormatException>(() => Parse(money, "1.234"));

        const string digits = "-12345678901234567890123456789012345678";
        Assert.Equal(digits, Parse(new("Total", "decimal") { Precision = 38, Scale = 0 }, digits));
        Assert.Equal(digits, Parse(new("Total", "numeric"), digits)); // no size known
    }

    [Fact]
    public void Values_AreNeverPartOfTheText()
    {
        var code = new SqlColumnInfo("Code", "varchar") { MaxLength = 50 };
        const string marker = "'; DROP TABLE x; --";
        var (sql, parameters) = new SqlSelect("s", "t", [new(0, code)])
        {
            Conditions = [new(0, code, SqlComparison.Equal, SqlExactValue.Parse(Dialect, code, marker)), new(0, code, SqlComparison.StartsWith, SqlExactValue.Parse(Dialect, code, marker))],
        }.ToSql(Dialect);
        Assert.DoesNotContain("DROP", sql);
        Assert.Equal(2, parameters.Count);
        SqlReadOnlyCheck.Check(sql, Dialect.TextRules, false);

        var number = new SqlColumnInfo("N", "int");
        Assert.Throws<InvalidOperationException>(() => new SqlSelect("s", "t", [new(0, number)]) { Conditions = [new(0, number, SqlComparison.StartsWith, new SqlExactValue(number, 1))] }.ToSql(Dialect));
        Assert.Throws<InvalidOperationException>(() => new SqlSelect("s", "t", [new(1, number)]).ToSql(Dialect));
    }

    [Theory]
    [InlineData("varchar", System.Data.DbType.AnsiString)]
    [InlineData("nvarchar", System.Data.DbType.String)]
    [InlineData("char", System.Data.DbType.AnsiStringFixedLength)]
    [InlineData("datetime", System.Data.DbType.DateTime)]
    [InlineData("datetime2", System.Data.DbType.DateTime2)]
    public void Parameters_HaveTheTypeOfTheColumn(string type, System.Data.DbType expected)
    {
        var parameter = new Microsoft.Data.Sqlite.SqliteParameter();
        Dialect.SetExactValue(parameter, new SqlColumnInfo("c", type), "x");
        Assert.Equal(expected, parameter.DbType);
    }
}
