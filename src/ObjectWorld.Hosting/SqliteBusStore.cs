using Microsoft.Data.Sqlite;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting;

/// <summary>
/// The durable store (Spec 14 §6) in a SQLite file, one per world: <c>&lt;data folder&gt;/bus/&lt;world id&gt;.db</c>.
/// The file is created on first use, so a world that never uses a standard queue leaves nothing behind.
/// </summary>
public sealed class SqliteBusStore(string path) : IBusStore
{
    private readonly Lock _gate = new();
    private SqliteConnection? _connection;
    private bool _disposed;

    public string Path { get; } = path;

    /// <summary>The store for a world under a data folder.</summary>
    public static string FileFor(string dataFolder, Guid worldId) =>
        System.IO.Path.Combine(dataFolder, "bus", $"{worldId:N}.db");

    private SqliteConnection Open()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_connection is not null)
            return _connection;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS messages (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                queue TEXT NOT NULL,
                data TEXT NOT NULL,
                time TEXT NOT NULL,
                sender_id TEXT,
                sender_name TEXT,
                failures INTEGER NOT NULL DEFAULT 0,
                failed INTEGER NOT NULL DEFAULT 0,
                error TEXT,
                depth INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX IF NOT EXISTS messages_queue ON messages (queue, failed, id);
            CREATE TABLE IF NOT EXISTS stream (queue TEXT NOT NULL, seq INTEGER NOT NULL, data TEXT NOT NULL, time TEXT NOT NULL, sender_id TEXT, sender_name TEXT, depth INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (queue, seq));
            CREATE TABLE IF NOT EXISTS stream_offsets (queue TEXT PRIMARY KEY, next INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS store (scope TEXT NOT NULL, key TEXT NOT NULL, value TEXT NOT NULL, PRIMARY KEY (scope, key));
            """;
        command.ExecuteNonQuery();
        return _connection = connection;
    }

    private T Run<T>(Func<SqliteConnection, T> action)
    {
        lock (_gate)
            return action(Open());
    }

    public StoredMessage Add(string queue, string data, DateTimeOffset time, BusSender? sender, int depth = 0) => Run(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = "INSERT INTO messages (queue, data, time, sender_id, sender_name, depth) VALUES ($q, $d, $t, $si, $sn, $depth); SELECT last_insert_rowid();";
        command.Parameters.AddWithValue("$q", queue);
        command.Parameters.AddWithValue("$d", data);
        command.Parameters.AddWithValue("$t", time.ToString("O"));
        command.Parameters.AddWithValue("$si", (object?)sender?.InstanceId.ToString() ?? DBNull.Value);
        command.Parameters.AddWithValue("$sn", (object?)sender?.AppTitle ?? DBNull.Value);
        command.Parameters.AddWithValue("$depth", depth);
        var id = (long)command.ExecuteScalar()!;
        return new StoredMessage(id, queue, data, time, sender?.InstanceId.ToString(), sender?.AppTitle, 0, null, depth);
    });

    public IReadOnlyList<StoredMessage> Waiting(string queue) => Select(queue, failed: false);

    public IReadOnlyList<StoredMessage> Failed(string queue) => Select(queue, failed: true);

    private List<StoredMessage> Select(string queue, bool failed) => Run(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = "SELECT id, queue, data, time, sender_id, sender_name, failures, error, depth FROM messages WHERE queue = $q AND failed = $f ORDER BY id";
        command.Parameters.AddWithValue("$q", queue);
        command.Parameters.AddWithValue("$f", failed ? 1 : 0);
        var result = new List<StoredMessage>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            result.Add(new StoredMessage(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                DateTimeOffset.Parse(reader.GetString(3), System.Globalization.CultureInfo.InvariantCulture),
                reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetInt32(6), reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetInt32(8)));
        return result;
    });

    public int WaitingCount(string queue) => Run(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM messages WHERE queue = $q AND failed = 0";
        command.Parameters.AddWithValue("$q", queue);
        return (int)(long)command.ExecuteScalar()!;
    });

    public void Remove(long id) => Execute("DELETE FROM messages WHERE id = $id", ("$id", id));

    public bool RecordFailure(long id, string error, int maxFailures) => Run(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = "UPDATE messages SET failures = failures + 1, error = $e, failed = (failures + 1 >= $max) WHERE id = $id; SELECT failed FROM messages WHERE id = $id";
        command.Parameters.AddWithValue("$e", error);
        command.Parameters.AddWithValue("$max", maxFailures);
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() is long failed && failed != 0;
    });

    public void Retry(long id) => Run(c =>
    {
        // A new id puts it after the messages that are already waiting.
        using var command = c.CreateCommand();
        command.CommandText = """
            INSERT INTO messages (queue, data, time, sender_id, sender_name, depth)
                SELECT queue, data, time, sender_id, sender_name, depth FROM messages WHERE id = $id AND failed = 1;
            DELETE FROM messages WHERE id = $id AND failed = 1;
            """;
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery();
    });

    public void DeleteQueue(string queue) => Execute("DELETE FROM messages WHERE queue = $q; DELETE FROM stream WHERE queue = $q; DELETE FROM stream_offsets WHERE queue = $q", ("$q", queue));

    private void Execute(string sql, (string Name, object Value) parameter) => Run(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        return command.ExecuteNonQuery();
    });

    public string? GetValue(string scope, string key) => Run(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = "SELECT value FROM store WHERE scope = $s AND key = $k";
        command.Parameters.AddWithValue("$s", scope);
        command.Parameters.AddWithValue("$k", key);
        return command.ExecuteScalar() as string;
    });

    public void SetValue(string scope, string key, string json) => Run(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = "INSERT INTO store (scope, key, value) VALUES ($s, $k, $v) ON CONFLICT (scope, key) DO UPDATE SET value = $v";
        command.Parameters.AddWithValue("$s", scope);
        command.Parameters.AddWithValue("$k", key);
        command.Parameters.AddWithValue("$v", json);
        return command.ExecuteNonQuery();
    });

    public bool RemoveValue(string scope, string key) => Run(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = "DELETE FROM store WHERE scope = $s AND key = $k";
        command.Parameters.AddWithValue("$s", scope);
        command.Parameters.AddWithValue("$k", key);
        return command.ExecuteNonQuery() > 0;
    });

    public IReadOnlyList<string> Keys(string scope) => Run(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = "SELECT key FROM store WHERE scope = $s ORDER BY key";
        command.Parameters.AddWithValue("$s", scope);
        var keys = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            keys.Add(reader.GetString(0));
        return keys;
    });

    public long ValueSize(string scope) => Run(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = "SELECT COALESCE(SUM(LENGTH(key) + LENGTH(value)), 0) FROM store WHERE scope = $s";
        command.Parameters.AddWithValue("$s", scope);
        return (long)command.ExecuteScalar()!;
    });

    public void DeleteScope(string scope)
    {
        lock (_gate)
        {
            if (_connection is null && !File.Exists(Path))
                return; // nothing was ever stored: don't create the file just to delete from it
        }
        Execute("DELETE FROM store WHERE scope = $s", ("$s", scope));
    }

    public StoredMessage AppendStream(string queue, string data, DateTimeOffset time, BusSender? sender, int depth = 0) => Run(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = """
            INSERT INTO stream_offsets (queue, next) VALUES ($q, 0) ON CONFLICT (queue) DO NOTHING;
            INSERT INTO stream (queue, seq, data, time, sender_id, sender_name, depth)
                SELECT $q, next, $d, $t, $si, $sn, $depth FROM stream_offsets WHERE queue = $q;
            UPDATE stream_offsets SET next = next + 1 WHERE queue = $q;
            SELECT next - 1 FROM stream_offsets WHERE queue = $q;
            """;
        command.Parameters.AddWithValue("$q", queue);
        command.Parameters.AddWithValue("$d", data);
        command.Parameters.AddWithValue("$t", time.ToString("O"));
        command.Parameters.AddWithValue("$si", (object?)sender?.InstanceId.ToString() ?? DBNull.Value);
        command.Parameters.AddWithValue("$sn", (object?)sender?.AppTitle ?? DBNull.Value);
        command.Parameters.AddWithValue("$depth", depth);
        return new StoredMessage((long)command.ExecuteScalar()!, queue, data, time, sender?.InstanceId.ToString(), sender?.AppTitle, 0, null, depth);
    });

    public IReadOnlyList<StoredMessage> ReadStream(string queue, long from, int limit) => Run(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = "SELECT seq, queue, data, time, sender_id, sender_name, depth FROM stream WHERE queue = $q AND seq >= $from ORDER BY seq LIMIT $limit";
        command.Parameters.AddWithValue("$q", queue);
        command.Parameters.AddWithValue("$from", from);
        command.Parameters.AddWithValue("$limit", limit);
        var result = new List<StoredMessage>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            result.Add(new StoredMessage(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                DateTimeOffset.Parse(reader.GetString(3), System.Globalization.CultureInfo.InvariantCulture),
                reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5), 0, null, reader.GetInt32(6)));
        return result;
    });

    public long NextOffset(string queue) => Run(c =>
    {
        using var command = c.CreateCommand();
        command.CommandText = "SELECT next FROM stream_offsets WHERE queue = $q";
        command.Parameters.AddWithValue("$q", queue);
        return command.ExecuteScalar() is long next ? next : 0;
    });

    public void TrimStream(string queue, int keepCount, DateTimeOffset oldest) => Run(c =>
    {
        using var command = c.CreateCommand();
        // Times are ISO 8601 in UTC ("O" of a UTC value), so text order is time order.
        command.CommandText = """
            DELETE FROM stream WHERE queue = $q AND (
                seq <= (SELECT next FROM stream_offsets WHERE queue = $q) - 1 - $keep
                OR time < $oldest);
            """;
        command.Parameters.AddWithValue("$q", queue);
        command.Parameters.AddWithValue("$keep", keepCount);
        command.Parameters.AddWithValue("$oldest", oldest.ToUniversalTime().ToString("O"));
        return command.ExecuteNonQuery();
    });

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _connection?.Dispose();
            _connection = null;
        }
    }
}
