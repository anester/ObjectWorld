using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using ObjectWorld.Core;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting;

/// <summary>
/// The state database (Spec 29) in one SQLite file per world: <c>&lt;library&gt;/state/&lt;world id&gt;.db</c>, created on
/// first use. WAL mode; one connection under a lock. With no path the state lives in memory, for worlds
/// without a library (and tests). Tables are stored as <c>t_&lt;name&gt;</c>, so a script's name can never reach the
/// internal <c>kv</c> table, and the clause given to <see cref="Query"/> can't name another table.
/// </summary>
public sealed partial class SqliteWorldState : IWorldState
{
    public const long DefaultMaxBytes = 50L * 1024 * 1024;
    public const string FileExtension = ".db";

    private const string KvTable = "kv";
    private const string TablePrefix = "t_";

    private readonly Lock _gate = new();
    private readonly string? _path;
    private SqliteConnection? _connection;
    private bool _disposed;

    public SqliteWorldState(string? path, long maxBytes = DefaultMaxBytes)
    {
        _path = path;
        MaxBytes = maxBytes;
    }

    public long MaxBytes { get; }

    public string? Path => _path;

    public bool FileExists => _path is not null && File.Exists(_path);

    public event Action<string, string>? ValueChanged;

    public event Action<string?>? TableChanged;

    /// <summary>The state file of a world in a library's <c>state</c> folder.</summary>
    public static string FileFor(string stateFolder, Guid worldId) => System.IO.Path.Combine(stateFolder, $"{worldId:D}{FileExtension}");

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,63}$")]
    private static partial Regex IdentifierPattern();

    [GeneratedRegex(@"\b(select|from|join|attach|detach|pragma|union|with|insert|update|delete|drop|create|alter|replace|vacuum)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ForbiddenWords();

    public static void CheckIdentifier(string name, string what)
    {
        if (name is null || !IdentifierPattern().IsMatch(name))
            throw new WorldException($"A {what} name must be letters, digits and underscores, starting with a letter or underscore, at most 64 long: '{name}'.");
    }

    // ---- Connection ----

    private SqliteConnection Open()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_connection is not null)
            return _connection;
        var builder = new SqliteConnectionStringBuilder { DataSource = _path ?? ":memory:", Pooling = false };
        if (_path is not null)
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        Exec(connection, "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;");
        Exec(connection, $"CREATE TABLE IF NOT EXISTS {KvTable} (scope TEXT NOT NULL, key TEXT NOT NULL, value TEXT NOT NULL, PRIMARY KEY (scope, key));");
        ApplyCap(connection);
        return _connection = connection;
    }

    private void ApplyCap(SqliteConnection connection)
    {
        var pageSize = Scalar(connection, "PRAGMA page_size;");
        Exec(connection, $"PRAGMA max_page_count = {Math.Max(1, MaxBytes / Math.Max(1, pageSize))};");
    }

    private static void Exec(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar() ?? 0L);
    }

    private T Run<T>(Func<SqliteConnection, T> action)
    {
        lock (_gate)
        {
            try
            {
                return action(Open());
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 13) // SQLITE_FULL
            {
                throw new WorldException($"The world's state is full ({MaxBytes / (1024 * 1024)} MB). Nothing was deleted; clear something in the State window to make room.");
            }
            catch (SqliteException ex)
            {
                throw new WorldException($"The state database refused that: {ex.Message}");
            }
        }
    }

    // ---- Values ----

    public string? GetValue(string scope, string key)
    {
        if (!FileExists && _path is not null)
            return null; // reading never creates the file
        return Run(c =>
        {
            using var command = c.CreateCommand();
            command.CommandText = $"SELECT value FROM {KvTable} WHERE scope = $s AND key = $k";
            command.Parameters.AddWithValue("$s", scope);
            command.Parameters.AddWithValue("$k", key);
            return command.ExecuteScalar() as string;
        });
    }

    public void SetValue(string scope, string key, string json)
    {
        if (key.Length > 512)
            throw new WorldException("A state key can be at most 512 characters.");
        if (json.Length > IWorldState.MaxValueChars)
            throw new WorldException($"A state value can be at most {IWorldState.MaxValueChars / (1024 * 1024)} MB; '{key}' is larger.");
        Run(c =>
        {
            using var command = c.CreateCommand();
            command.CommandText = $"INSERT INTO {KvTable} (scope, key, value) VALUES ($s, $k, $v) ON CONFLICT (scope, key) DO UPDATE SET value = $v";
            command.Parameters.AddWithValue("$s", scope);
            command.Parameters.AddWithValue("$k", key);
            command.Parameters.AddWithValue("$v", json);
            return command.ExecuteNonQuery();
        });
        ValueChanged?.Invoke(scope, key);
    }

    public bool RemoveValue(string scope, string key)
    {
        if (!FileExists && _path is not null)
            return false;
        var removed = Run(c =>
        {
            using var command = c.CreateCommand();
            command.CommandText = $"DELETE FROM {KvTable} WHERE scope = $s AND key = $k";
            command.Parameters.AddWithValue("$s", scope);
            command.Parameters.AddWithValue("$k", key);
            return command.ExecuteNonQuery() > 0;
        });
        if (removed)
            ValueChanged?.Invoke(scope, key);
        return removed;
    }

    public IReadOnlyList<string> Keys(string scope, string prefix)
    {
        if (!FileExists && _path is not null)
            return [];
        return Run(c =>
        {
            using var command = c.CreateCommand();
            command.CommandText = $"SELECT key FROM {KvTable} WHERE scope = $s AND substr(key, 1, length($p)) = $p ORDER BY key";
            command.Parameters.AddWithValue("$s", scope);
            command.Parameters.AddWithValue("$p", prefix);
            var keys = new List<string>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
                keys.Add(reader.GetString(0));
            return keys;
        });
    }

    // ---- Tables ----

    private static string Physical(string table)
    {
        CheckIdentifier(table, "table");
        return TablePrefix + table;
    }

    private static string Quote(string identifier) => "\"" + identifier + "\"";

    private static object Cell(object? value)
    {
        switch (value)
        {
            case null: return DBNull.Value;
            case string s:
                if (s.Length > IWorldState.MaxValueChars)
                    throw new WorldException($"A table value can be at most {IWorldState.MaxValueChars / (1024 * 1024)} MB.");
                return s;
            case bool b: return b ? 1L : 0L;
            case int or long or short or byte or sbyte or uint or ushort: return Convert.ToInt64(value);
            case float or double or decimal: return Convert.ToDouble(value);
            case DateTime t: return t.ToUniversalTime().ToString("O");
            case DateTimeOffset t: return t.UtcDateTime.ToString("O");
            default: throw new WorldException($"A table value must be text, a number, true/false or null, not {value.GetType().Name}. Turn lists and records into text yourself.");
        }
    }

    /// <summary>Makes the table, or adds the columns a new row brings.</summary>
    private void Shape(SqliteConnection c, string physical, IEnumerable<string> columns)
    {
        foreach (var column in columns)
            CheckIdentifier(column, "column");
        if (columns.Any(col => col.Equals("id", StringComparison.OrdinalIgnoreCase)))
            throw new WorldException("'id' is the table's own row number; pick another column name.");
        Exec(c, $"CREATE TABLE IF NOT EXISTS {Quote(physical)} (id INTEGER PRIMARY KEY AUTOINCREMENT);");
        var existing = Columns(c, physical);
        foreach (var column in columns.Where(col => !existing.Contains(col, StringComparer.OrdinalIgnoreCase)))
            Exec(c, $"ALTER TABLE {Quote(physical)} ADD COLUMN {Quote(column)};");
    }

    private static List<string> Columns(SqliteConnection c, string physical)
    {
        using var command = c.CreateCommand();
        command.CommandText = $"PRAGMA table_info({Quote(physical)})";
        var names = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            names.Add(reader.GetString(1));
        return names;
    }

    private static bool TableExists(SqliteConnection c, string physical)
    {
        using var command = c.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $n";
        command.Parameters.AddWithValue("$n", physical);
        return command.ExecuteScalar() is not null;
    }

    public long Insert(string table, IReadOnlyDictionary<string, object?> row)
    {
        var physical = Physical(table);
        if (row.Count == 0)
            throw new WorldException("A row needs at least one field.");
        var result = Run(c =>
        {
            using var transaction = c.BeginTransaction();
            Shape(c, physical, row.Keys);
            using var command = c.CreateCommand();
            command.Transaction = transaction;
            var columns = row.Keys.ToList();
            command.CommandText = $"INSERT INTO {Quote(physical)} ({string.Join(", ", columns.Select(Quote))}) VALUES ({string.Join(", ", columns.Select((_, i) => "$p" + i))}); SELECT last_insert_rowid();";
            for (var i = 0; i < columns.Count; i++)
                command.Parameters.AddWithValue("$p" + i, Cell(row[columns[i]]));
            var id = (long)command.ExecuteScalar()!;
            transaction.Commit();
            return id;
        });
        TableChanged?.Invoke(table);
        return result;
    }

    private static string WhereClause(SqliteCommand command, IReadOnlyDictionary<string, object?> where, string prefix)
    {
        if (where.Count == 0)
            throw new WorldException("Say which rows: a where needs at least one field. To remove everything, clear the table in the State window.");
        var parts = new List<string>();
        var n = 0;
        foreach (var (column, value) in where)
        {
            if (!column.Equals("id", StringComparison.OrdinalIgnoreCase))
                CheckIdentifier(column, "column");
            var name = $"${prefix}{n++}";
            if (value is null)
                parts.Add($"{Quote(column)} IS NULL");
            else
            {
                parts.Add($"{Quote(column)} = {name}");
                command.Parameters.AddWithValue(name, Cell(value));
            }
        }
        return string.Join(" AND ", parts);
    }

    public int Update(string table, IReadOnlyDictionary<string, object?> where, IReadOnlyDictionary<string, object?> values)
    {
        var physical = Physical(table);
        if (values.Count == 0)
            return 0;
        var count = Run(c =>
        {
            if (!TableExists(c, physical))
                return 0;
            using var transaction = c.BeginTransaction();
            Shape(c, physical, values.Keys);
            using var command = c.CreateCommand();
            command.Transaction = transaction;
            var sets = new List<string>();
            var n = 0;
            foreach (var (column, value) in values)
            {
                var name = "$v" + n++;
                sets.Add($"{Quote(column)} = {name}");
                command.Parameters.AddWithValue(name, Cell(value));
            }
            command.CommandText = $"UPDATE {Quote(physical)} SET {string.Join(", ", sets)} WHERE {WhereClause(command, where, "w")}";
            var changed = command.ExecuteNonQuery();
            transaction.Commit();
            return changed;
        });
        if (count > 0)
            TableChanged?.Invoke(table);
        return count;
    }

    public int Delete(string table, IReadOnlyDictionary<string, object?> where)
    {
        var physical = Physical(table);
        var count = Run(c =>
        {
            if (!TableExists(c, physical))
                return 0;
            using var command = c.CreateCommand();
            command.CommandText = $"DELETE FROM {Quote(physical)} WHERE ";
            command.CommandText += WhereClause(command, where, "w");
            return command.ExecuteNonQuery();
        });
        if (count > 0)
            TableChanged?.Invoke(table);
        return count;
    }

    public IReadOnlyList<IReadOnlyDictionary<string, object?>> Query(string table, string tail, IReadOnlyDictionary<string, object?> parameters)
    {
        var physical = Physical(table);
        CheckTail(tail);
        if (!FileExists && _path is not null)
            return [];
        return Run(c =>
        {
            if (!TableExists(c, physical))
                return (IReadOnlyList<IReadOnlyDictionary<string, object?>>)[];
            using var command = c.CreateCommand();
            command.CommandText = $"SELECT * FROM {Quote(physical)} {tail}";
            foreach (var (name, value) in parameters)
            {
                CheckIdentifier(name, "parameter");
                command.Parameters.AddWithValue("@" + name, Cell(value));
            }
            var rows = new List<IReadOnlyDictionary<string, object?>>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var row = new Dictionary<string, object?>(StringComparer.Ordinal);
                for (var i = 0; i < reader.FieldCount; i++)
                    row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                rows.Add(row);
            }
            return rows;
        });
    }

    /// <summary>
    /// The clause after <c>SELECT * FROM table</c> may filter, order and limit with named parameters, nothing else:
    /// no quotes (values go in parameters), no second statement, no comments, and none of the words that would
    /// name another table or change anything.
    /// </summary>
    public static void CheckTail(string tail)
    {
        if (tail.Length > 1000)
            throw new WorldException("A query clause can be at most 1000 characters.");
        if (tail.IndexOfAny([';', '\'', '"', '`', '[', ']', '\\']) >= 0 || tail.Contains("--", StringComparison.Ordinal) || tail.Contains("/*", StringComparison.Ordinal))
            throw new WorldException("A query clause can't contain quotes, semicolons or comments; put values in parameters (@name).");
        if (ForbiddenWords().Match(tail) is { Success: true } word)
            throw new WorldException($"A query clause may only use where, order by, limit and parameters, not '{word.Value}'.");
    }

    public long Count(string table)
    {
        var physical = Physical(table);
        if (!FileExists && _path is not null)
            return 0;
        return Run(c => TableExists(c, physical) ? Scalar(c, $"SELECT COUNT(*) FROM {Quote(physical)}") : 0);
    }

    // ---- Viewing, clearing, taking along ----

    public StateInfo Info()
    {
        if (_path is not null && !File.Exists(_path))
            return new StateInfo(false, 0, MaxBytes, 0, []);
        return Run(c => Describe(c, MaxBytes));
    }

    private static StateInfo Describe(SqliteConnection c, long max)
    {
        var bytes = Scalar(c, "PRAGMA page_count;") * Scalar(c, "PRAGMA page_size;");
        var keys = Scalar(c, $"SELECT COUNT(*) FROM {KvTable} WHERE substr(scope, 1, 4) <> 'app:'"); // the app's own memory isn't the world's data
        var tables = new List<StateTableInfo>();
        using (var command = c.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE 't\\_%' ESCAPE '\\' ORDER BY name";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                tables.Add(new StateTableInfo(reader.GetString(0)[TablePrefix.Length..], 0));
        }
        return new StateInfo(true, bytes, max, keys, [.. tables.Select(t => t with { Rows = Scalar(c, $"SELECT COUNT(*) FROM {Quote(TablePrefix + t.Name)}") })]);
    }

    public bool ClearTable(string table)
    {
        var physical = Physical(table);
        if (_path is not null && !File.Exists(_path))
            return false;
        var dropped = Run(c =>
        {
            if (!TableExists(c, physical))
                return false;
            Exec(c, $"DROP TABLE {Quote(physical)};");
            return true;
        });
        if (dropped)
            TableChanged?.Invoke(table);
        return dropped;
    }

    public void ClearAll()
    {
        if (_path is not null && !File.Exists(_path))
            return;
        Run(c =>
        {
            var tables = Describe(c, MaxBytes).Tables;
            foreach (var table in tables)
                Exec(c, $"DROP TABLE {Quote(TablePrefix + table.Name)};");
            Exec(c, $"DELETE FROM {KvTable};");
            Exec(c, "VACUUM;");
            return 0;
        });
        TableChanged?.Invoke(null);
    }

    public void Checkpoint()
    {
        lock (_gate)
        {
            if (_connection is null)
                return;
            Exec(_connection, "PRAGMA wal_checkpoint(TRUNCATE);");
        }
    }

    public void ExportTo(string file)
    {
        file = System.IO.Path.GetFullPath(file);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        if (File.Exists(file))
            File.Delete(file);
        Run(c =>
        {
            using var command = c.CreateCommand();
            command.CommandText = "VACUUM INTO $f";
            command.Parameters.AddWithValue("$f", file);
            return command.ExecuteNonQuery();
        });
    }

    public StateInfo Inspect(string file)
    {
        file = System.IO.Path.GetFullPath(file);
        var length = new FileInfo(file).Length;
        if (length > MaxBytes)
            throw new WorldException($"That state file is larger than the {MaxBytes / (1024 * 1024)} MB a world's state may take.");
        var copy = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ow-state-check-{Guid.NewGuid():N}{FileExtension}");
        File.Copy(file, copy);
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Pooling = false, Mode = SqliteOpenMode.ReadWrite }.ToString());
            connection.Open();
            try
            {
                if (Scalar(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'kv'") != 1)
                    throw new WorldException("That isn't a state file: it has no values table.");
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "PRAGMA quick_check";
                    if ((command.ExecuteScalar() as string) != "ok")
                        throw new WorldException("That state file is damaged.");
                }
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = $"SELECT key, length(value) FROM {KvTable}";
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        if (reader.GetString(0).Length > 512 || reader.GetInt64(1) > IWorldState.MaxValueChars)
                            throw new WorldException("That state file has a key or value larger than the limits.");
                    }
                }
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT name, type FROM sqlite_master WHERE name NOT LIKE 'sqlite\\_%' ESCAPE '\\'";
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        var name = reader.GetString(0);
                        var type = reader.GetString(1);
                        if (type != "table" && !(type == "index" && name.StartsWith("sqlite_autoindex", StringComparison.Ordinal)))
                            throw new WorldException($"That state file holds a {type} ('{name}'), which state files never do.");
                        if (type == "table" && name != KvTable && !(name.StartsWith(TablePrefix, StringComparison.Ordinal) && IdentifierPattern().IsMatch(name[TablePrefix.Length..])))
                            throw new WorldException($"That state file has a table with an unacceptable name ('{name}').");
                    }
                }
                foreach (var table in Describe(connection, MaxBytes).Tables)
                {
                    foreach (var column in Columns(connection, TablePrefix + table.Name))
                    {
                        if (!IdentifierPattern().IsMatch(column))
                            throw new WorldException($"That state file has a column with an unacceptable name ('{column}').");
                    }
                }
                var info = Describe(connection, MaxBytes);
                return info with { Bytes = length };
            }
            finally
            {
                connection.Close();
                SqliteConnection.ClearAllPools();
            }
        }
        catch (SqliteException ex)
        {
            throw new WorldException($"That isn't a readable state file: {ex.Message}");
        }
        finally
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                try { File.Delete(copy + suffix); } catch (IOException) { }
        }
    }

    public void ImportFrom(string file)
    {
        Inspect(file);
        file = System.IO.Path.GetFullPath(file);
        lock (_gate)
        {
            var target = Open();
            using var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString());
            source.Open();
            try
            {
                source.BackupDatabase(target);
            }
            catch (SqliteException ex)
            {
                throw new WorldException($"The state could not be imported: {ex.Message}");
            }
            ApplyCap(target);
            Exec(target, "PRAGMA journal_mode=WAL;");
        }
        TableChanged?.Invoke(null);
    }

    public void Close()
    {
        lock (_gate)
        {
            _connection?.Dispose();
            _connection = null;
            SqliteConnection.ClearAllPools();
        }
    }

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
