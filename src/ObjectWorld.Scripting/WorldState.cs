namespace ObjectWorld.Scripting;

/// <summary>A table in the state database (Spec 29 §3, §6).</summary>
public sealed record StateTableInfo(string Name, long Rows);

/// <summary>What the state viewer shows (Spec 29 §6): size, the number of keys and the tables.</summary>
public sealed record StateInfo(bool Exists, long Bytes, long MaxBytes, long Keys, IReadOnlyList<StateTableInfo> Tables);

/// <summary>
/// A world's state database (Spec 29): named values per scope, and tables the scripts make. Opened on first
/// use, so a world that never uses state leaves no file. Every method throws <see cref="ObjectWorld.Core.WorldException"/>
/// with a plain message when a limit is reached; nothing is ever deleted to make room.
/// </summary>
public interface IWorldState : IDisposable
{
    /// <summary>The most one world's state may take, in bytes.</summary>
    long MaxBytes { get; }

    /// <summary>The most one value (or one table cell) may take, in characters.</summary>
    const int MaxValueChars = 1024 * 1024;

    /// <summary>Raised after a value is set or removed: the scope and the key.</summary>
    event Action<string, string>? ValueChanged;

    /// <summary>Raised after a table's rows or the table itself changed: the table's name, or null when everything may have (clear all, import). Any thread.</summary>
    event Action<string?>? TableChanged;

    string? GetValue(string scope, string key);

    void SetValue(string scope, string key, string json);

    bool RemoveValue(string scope, string key);

    /// <summary>The keys of a scope that start with <paramref name="prefix"/>, in order.</summary>
    IReadOnlyList<string> Keys(string scope, string prefix);

    // ---- Tables. Names and columns are plain identifiers, checked here. ----

    long Insert(string table, IReadOnlyDictionary<string, object?> row);

    int Update(string table, IReadOnlyDictionary<string, object?> where, IReadOnlyDictionary<string, object?> values);

    int Delete(string table, IReadOnlyDictionary<string, object?> where);

    /// <summary>Rows of <c>SELECT * FROM table</c> followed by <paramref name="tail"/> (where, order by, limit), with named parameters.</summary>
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Query(string table, string tail, IReadOnlyDictionary<string, object?> parameters);

    long Count(string table);

    // ---- Viewing, clearing, taking along ----

    StateInfo Info();

    /// <summary>Removes every row of a table and the table itself.</summary>
    bool ClearTable(string table);

    /// <summary>Removes every key and table.</summary>
    void ClearAll();

    /// <summary>Writes pending changes into the main file, so it can be copied.</summary>
    void Checkpoint();

    /// <summary>Writes a compacted copy of the state to a file.</summary>
    void ExportTo(string file);

    /// <summary>Checks a state file the way writes are checked, without changing anything. Throws with the reason when it isn't acceptable.</summary>
    StateInfo Inspect(string file);

    /// <summary>Replaces the state with the contents of a checked state file.</summary>
    void ImportFrom(string file);

    /// <summary>Releases the file so it can be moved or deleted; the next use opens it again.</summary>
    void Close();
}
