using System.Data;
using System.Data.Common;
using Npgsql;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Sql;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Postgres.PostgresExtension))]

namespace ObjectWorld.Extensions.Postgres;

public sealed class PostgresExtension : IObjectWorldExtension
{
    public void Register(IExtensionBuilder builder)
    {
            SqlTypes.RegisterConnector(builder, new PostgresDialect(), "pg", "PostgreSQL",
                (world, id) => new PgConnectionObject(world, id),
                (world, id) => new PgQueryObject(world, id),
                "ObjectWorld.Extensions.Postgres");
        builder.AddHelpResources(typeof(PostgresExtension).Assembly);
    }
}

public sealed class PostgresDialect : SqlDialect
{
    public override string Name => "PostgreSQL";

    public override string ServerVersionQuery => "SELECT version()";

    public override string ReadOnlyGuarantee => "Only statements that read are sent, in a READ ONLY transaction in which the server refuses writes too.";

    public override SqlTextRules TextRules { get; } = new() { StatementsNeedSemicolons = true, DollarStrings = true, EscapeStrings = true };

    public override DbConnection CreateConnection(string connectionString) => new NpgsqlConnection(connectionString);

    /// <summary>The server rejects writes in a READ ONLY transaction, so read-only is enforced by PostgreSQL itself.</summary>
    public override async Task<DbTransaction> BeginReadOnlyAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SET TRANSACTION READ ONLY";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return transaction;
    }

    /// <summary>Asks the server: once the transaction has ended, a new one isn't read-only.</summary>
    public override async Task<bool> IsTransactionOpenAsync(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SHOW transaction_read_only";
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is "on";
    }
}

public sealed class PgConnectionObject(WorldRuntime world, ObjectId id) : SqlConnectionObject(world, id);

public sealed class PgQueryObject(WorldRuntime world, ObjectId id) : SqlQueryObject(world, id);
