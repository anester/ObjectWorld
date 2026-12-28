using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.Sql.IntegrationTests;

/// <summary>What can be said about the real dialects without a server.</summary>
public sealed class DialectTextTests
{
    public static TheoryData<string> Dialects => ["mssql", "pg"];

    internal static SqlDialect Dialect(string key) =>
        (SqlDialect)Activator.CreateInstance((key == "mssql" ? Connectors.MsSql : Connectors.Postgres).Assembly!.GetTypes().Single(t => t.IsSubclassOf(typeof(SqlDialect))))!;

    [Theory]
    [MemberData(nameof(Dialects))]
    public void CatalogQueries_PassTheReadOnlyCheck(string key)
    {
        var dialect = Dialect(key);
        foreach (var sql in new[] { dialect.SchemaQuery, dialect.KeysQuery, dialect.ForeignKeysQuery, dialect.CatalogNotesQuery, dialect.ServerVersionQuery, dialect.SampleQuery("a\"]b", "update", 5) })
        {
            if (sql is not null)
                SqlReadOnlyCheck.Check(sql, dialect.TextRules, allowProcedures: false);
        }
        Assert.NotNull(dialect.KeysQuery);
        Assert.NotNull(dialect.ForeignKeysQuery);
    }
}
