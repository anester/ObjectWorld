using System.Data.Common;
using Microsoft.Data.SqlClient;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Sql;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.MsSql.MsSqlExtension))]

namespace ObjectWorld.Extensions.MsSql;

public sealed class MsSqlExtension : IObjectWorldExtension
{
    public void Register(IExtensionBuilder builder)
    {
            SqlTypes.RegisterConnector(builder, new MsSqlDialect(), "mssql", "SQL Server",
                (world, id) => new MsSqlConnectionObject(world, id),
                (world, id) => new MsSqlQueryObject(world, id),
                "ObjectWorld.Extensions.MsSql");
        builder.AddHelpResources(typeof(MsSqlExtension).Assembly);
    }
}

/// <summary>
/// SQL Server cannot make a session refuse writes, so the check of the text is the main guard; the
/// transaction that is always rolled back (the base behavior) is the second.
/// </summary>
public sealed class MsSqlDialect : SqlDialect
{
    public override string Name => "SQL Server";

    public override string ServerVersionQuery => "SELECT @@VERSION";

    public override SqlTextRules TextRules { get; } = new() { BracketNames = true, ProcedureWords = ["EXEC", "EXECUTE"], BareProcedureCalls = true };

    public override DbConnection CreateConnection(string connectionString) => new SqlConnection(connectionString);

    public override string QuoteIdentifier(string name) => "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";

    public override string SampleQuery(string schema, string table, int rows) =>
        $"SELECT TOP ({rows}) * FROM {QuoteIdentifier(schema)}.{QuoteIdentifier(table)}";
}

public sealed class MsSqlConnectionObject(WorldRuntime world, ObjectId id) : SqlConnectionObject(world, id);

public sealed class MsSqlQueryObject(WorldRuntime world, ObjectId id) : SqlQueryObject(world, id);
