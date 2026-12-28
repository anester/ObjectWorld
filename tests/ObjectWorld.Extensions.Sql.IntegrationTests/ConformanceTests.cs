using ObjectWorld.Extensibility.Sql;
using ObjectWorld.Extensibility.Sql.Tests;

namespace ObjectWorld.Extensions.Sql.IntegrationTests;

public abstract class ServerConformance(DatabaseFixture db, string key) : SqlDialectConformance
{
    protected override SqlDialect Dialect { get; } = DialectTextTests.Dialect(key);

    protected override string ConnectionString
    {
        get
        {
            db.SkipIfUnavailable();
            return db.ConnectionString!;
        }
    }
}

public sealed class SqlServerConformanceTests(MsSqlFixture db) : ServerConformance(db, "mssql"), IClassFixture<MsSqlFixture>
{
    protected override string Schema => "dbo";
    protected override string SlowQuery => "SELECT COUNT_BIG(*) FROM sys.all_columns a CROSS JOIN sys.all_columns b CROSS JOIN sys.all_columns c";

    // Text keys that differ only in spaces at the end are the same key to SQL Server, so there is one of them.
    protected override IReadOnlyList<(string Type, string[] Values)> KeyTypes =>
    [
        ("bigint", ["9223372036854775807", "-1"]), ("int", ["1"]), ("smallint", ["-5"]), ("tinyint", ["255"]), ("bit", ["True"]),
        ("decimal(38,0)", ["12345678901234567890123456789012345678", "-1"]), ("decimal(10,2)", ["12.34"]),
        ("uniqueidentifier", ["0f8fad5b-d9cb-469f-a165-70867728950e"]),
        ("datetime2(7)", ["2026-12-27 14:30:00.1234567", "2026-12-27 14:30:00.1234568"]), ("datetime", ["2026-12-27 14:30:00.5"]), ("date", ["2026-12-27"]),
        ("datetimeoffset(7)", ["2026-12-27 12:30:00.1234567+00:00"]),
        ("varchar(50)", ["it's", "trailing  "]), ("nvarchar(50)", ["注文"]), ("char(5)", ["abcde"]), ("varbinary(20)", ["0x00FF10"]),
    ];
}

public sealed class PostgresConformanceTests(PostgresFixture db) : ServerConformance(db, "pg"), IClassFixture<PostgresFixture>
{
    protected override string Schema => "public";
    protected override string SlowQuery => "SELECT pg_sleep(30)";

    protected override IReadOnlyList<(string Type, string[] Values)> KeyTypes =>
    [
        ("bigint", ["9223372036854775807", "-1"]), ("int", ["1"]), ("smallint", ["-5"]), ("boolean", ["True"]),
        ("numeric(38,0)", ["12345678901234567890123456789012345678", "-1"]), ("numeric", ["12345678901234567890123456789012345678.5"]), ("numeric(10,2)", ["12.34"]),
        ("uuid", ["0f8fad5b-d9cb-469f-a165-70867728950e"]),
        ("timestamp", ["2026-12-27 14:30:00.123456"]), ("date", ["2026-12-27"]),
        ("varchar(50)", ["it's", "trailing  ", "trailing", "注文"]), ("char(5)", ["abcde"]), ("bytea", ["0x00FF10"]),
    ];
}
