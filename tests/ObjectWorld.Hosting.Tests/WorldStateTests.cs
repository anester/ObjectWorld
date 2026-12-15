using ObjectWorld.Core;
using ObjectWorld.Hosting;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 29 §1 to §3 and §6: the state database.</summary>
public sealed class WorldStateTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "objectworld-tests", "state", Guid.NewGuid().ToString("N"));
    private readonly List<SqliteWorldState> _open = [];

    private SqliteWorldState Store(Guid? world = null, long max = SqliteWorldState.DefaultMaxBytes)
    {
        var store = new SqliteWorldState(SqliteWorldState.FileFor(_folder, world ?? _world), max);
        _open.Add(store);
        return store;
    }

    private readonly Guid _world = Guid.NewGuid();

    public void Dispose()
    {
        foreach (var store in _open)
            store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    private static Dictionary<string, object?> Row(params (string, object?)[] fields) => fields.ToDictionary(f => f.Item1, f => f.Item2);

    [Fact]
    public void ANeverUsedStore_LeavesNoFile_AndReadsAreEmpty()
    {
        var store = Store();
        Assert.Null(store.GetValue("s", "k"));
        Assert.Empty(store.Keys("s", ""));
        Assert.Equal(0, store.Count("things"));
        Assert.False(store.Info().Exists);
        Assert.False(File.Exists(SqliteWorldState.FileFor(_folder, _world)));
        store.SetValue("s", "k", "1");
        Assert.True(File.Exists(SqliteWorldState.FileFor(_folder, _world)));
    }

    [Fact]
    public void Values_RoundTripAcrossAReopen_AndScopesDontCollide()
    {
        using (var store = Store())
        {
            store.SetValue("obj:a", "count", "3");
            store.SetValue("obj:b", "count", "\"seven\"");
            store.SetValue("shared", "count", "[1,2]");
            store.SetValue("obj:a", "count", "4"); // overwrite
        }
        using var again = Store();
        Assert.Equal("4", again.GetValue("obj:a", "count"));
        Assert.Equal("\"seven\"", again.GetValue("obj:b", "count"));
        Assert.Equal("[1,2]", again.GetValue("shared", "count"));
        Assert.Equal(["count"], again.Keys("obj:a", ""));
        Assert.True(again.RemoveValue("obj:a", "count"));
        Assert.False(again.RemoveValue("obj:a", "count"));
        Assert.Null(again.GetValue("obj:a", "count"));
    }

    [Fact]
    public void Keys_FilterByPrefix_InOrder_AndRaiseChanges()
    {
        var store = Store();
        var changes = new List<string>();
        store.ValueChanged += (scope, key) => changes.Add($"{scope}/{key}");
        foreach (var key in new[] { "b", "a2", "a1" })
            store.SetValue("s", key, "0");
        Assert.Equal(["a1", "a2"], store.Keys("s", "a"));
        store.RemoveValue("s", "b");
        Assert.Equal(["s/b", "s/a2", "s/a1", "s/b"], changes);
    }

    [Fact]
    public void ABigValue_IsRefused_WithAClearMessage()
    {
        var store = Store();
        var ex = Assert.Throws<WorldException>(() => store.SetValue("s", "big", new string('x', IWorldState.MaxValueChars + 1)));
        Assert.Contains("at most 1 MB", ex.Message);
        Assert.Null(store.GetValue("s", "big"));
    }

    [Fact]
    public void Tables_InsertQueryUpdateDelete_AndGrowColumns()
    {
        var store = Store();
        var id = store.Insert("orders", Row(("customer", "Ann"), ("total", 12.5), ("paid", true)));
        store.Insert("orders", Row(("customer", "Bo"), ("total", 40L), ("paid", false)));
        store.Insert("orders", Row(("customer", "Cy"), ("total", 7L), ("note", "later"))); // a new column

        Assert.Equal(3, store.Count("orders"));
        var rows = store.Query("orders", "where total > @min order by total desc", Row(("min", 10)));
        Assert.Equal(["Bo", "Ann"], rows.Select(r => (string)r["customer"]!));
        Assert.Equal(id, rows.Single(r => (string)r["customer"]! == "Ann")["id"]);
        Assert.Null(rows[0]["note"]);

        Assert.Equal(1, store.Update("orders", Row(("customer", "Ann")), Row(("paid", 0), ("total", 13L))));
        Assert.Equal(13L, store.Query("orders", "where customer = @c", Row(("c", "Ann")))[0]["total"]);
        Assert.Equal(1, store.Delete("orders", Row(("customer", "Bo"))));
        Assert.Equal(2, store.Count("orders"));
        Assert.Equal(0, store.Delete("nothing", Row(("a", 1))));
    }

    [Theory]
    [InlineData("orders; drop table kv")]
    [InlineData("o\"rders")]
    [InlineData("my orders")]
    [InlineData("")]
    [InlineData("1abc")]
    public void BadTableNames_AreRefused(string name)
    {
        var store = Store();
        Assert.Throws<WorldException>(() => store.Insert(name, Row(("a", 1))));
        Assert.Throws<WorldException>(() => store.Query(name, "", Row()));
    }

    [Fact]
    public void BadColumnNames_AreRefused_AndTablesAreNotChangedByTheFailure()
    {
        var store = Store();
        Assert.Throws<WorldException>(() => store.Insert("t", Row(("a b", 1))));
        Assert.Throws<WorldException>(() => store.Insert("t", Row(("x\"; drop table kv; --", 1))));
        Assert.Throws<WorldException>(() => store.Insert("t", Row(("id", 5))));
        Assert.Throws<WorldException>(() => store.Insert("t", Row(("list", new[] { 1, 2 }))));
        Assert.Equal(0, store.Count("t"));
    }

    [Theory]
    [InlineData("where 1=1; drop table t_orders")]
    [InlineData("where x = 'a'")]
    [InlineData("where x in (select value from kv)")]
    [InlineData("union select value, 1 from kv")]
    [InlineData("where x = 1 -- comment")]
    [InlineData("join kv on 1")]
    [InlineData("where x = @a /* c */")]
    public void QueryClauses_CantReachOtherTablesOrRunOtherStatements(string tail)
    {
        var store = Store();
        store.Insert("orders", Row(("x", 1)));
        store.SetValue("s", "secretish", "\"v\"");
        Assert.Throws<WorldException>(() => store.Query("orders", tail, Row(("a", 1))));
        Assert.Equal("\"v\"", store.GetValue("s", "secretish"));
        Assert.Equal(1, store.Count("orders"));
    }

    [Fact]
    public void ADeleteWithNoWhere_IsRefused()
    {
        var store = Store();
        store.Insert("t", Row(("a", 1)));
        Assert.Throws<WorldException>(() => store.Delete("t", Row()));
        Assert.Equal(1, store.Count("t"));
    }

    [Fact]
    public void TheSizeCap_Holds_AndLeavesTheDataIntact()
    {
        var store = Store(max: 256 * 1024);
        store.SetValue("s", "keep", "\"kept\"");
        var failed = false;
        for (var i = 0; i < 100 && !failed; i++)
        {
            try { store.SetValue("s", "k" + i, "\"" + new string('x', 20_000) + "\""); }
            catch (WorldException ex) { failed = true; Assert.Contains("full", ex.Message); Assert.Contains("Nothing was deleted", ex.Message); }
        }
        Assert.True(failed);
        Assert.Equal("\"kept\"", store.GetValue("s", "keep"));
        Assert.Equal("\"" + new string('x', 20_000) + "\"", store.GetValue("s", "k0"));
        Assert.True(store.Info().Bytes <= 256 * 1024);
    }

    [Fact]
    public void Info_ListsTablesWithRowCounts_AndClearWorks()
    {
        var store = Store();
        store.SetValue("s", "a", "1");
        store.Insert("orders", Row(("x", 1)));
        store.Insert("orders", Row(("x", 2)));
        store.Insert("log", Row(("m", "hi")));
        var info = store.Info();
        Assert.True(info.Exists);
        Assert.Equal(1, info.Keys);
        Assert.Equal(["log:1", "orders:2"], info.Tables.Select(t => $"{t.Name}:{t.Rows}"));

        Assert.True(store.ClearTable("orders"));
        Assert.False(store.ClearTable("orders"));
        Assert.Equal(["log"], store.Info().Tables.Select(t => t.Name));
        store.ClearAll();
        var cleared = store.Info();
        Assert.Equal(0, cleared.Keys);
        Assert.Empty(cleared.Tables);
    }

    [Fact]
    public void ExportThenImport_OnAnotherWorld_GivesTheSameValuesAndTables()
    {
        var file = Path.Combine(_folder, "out", "world.oworld-state");
        var source = Store();
        source.SetValue("obj:a", "n", "5");
        source.Insert("orders", Row(("x", 1), ("name", "Ann")));
        source.ExportTo(file);

        var other = Store(Guid.NewGuid());
        other.SetValue("s", "old", "1");
        var info = other.Inspect(file);
        Assert.Equal(1, info.Keys);
        other.ImportFrom(file);

        Assert.Null(other.GetValue("s", "old")); // replaced, not merged
        Assert.Equal("5", other.GetValue("obj:a", "n"));
        Assert.Equal("Ann", other.Query("orders", "", Row())[0]["name"]);
        other.SetValue("s", "after", "2"); // still writable
    }

    [Fact]
    public void ImportingSomethingThatIsNotAStateFile_IsRefused_AndChangesNothing()
    {
        var store = Store();
        store.SetValue("s", "k", "1");
        var notState = Path.Combine(_folder, "not-state.oworld-state");
        Directory.CreateDirectory(_folder);
        File.WriteAllText(notState, "this is not a database");
        Assert.Throws<WorldException>(() => store.ImportFrom(notState));

        // A real database with a table state files never have.
        var foreign = Path.Combine(_folder, "foreign.oworld-state");
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={foreign};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE kv (scope TEXT, key TEXT, value TEXT); CREATE TABLE evil (a); CREATE TRIGGER t AFTER INSERT ON kv BEGIN SELECT 1; END;";
            command.ExecuteNonQuery();
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Assert.Throws<WorldException>(() => store.ImportFrom(foreign));
        Assert.Equal("1", store.GetValue("s", "k"));
    }

    [Fact]
    public void Checkpoint_MakesTheMainFileCompleteToCopy()
    {
        var store = Store();
        store.SetValue("s", "k", "42");
        store.Checkpoint();
        store.Close(); // releases the file, as before a move or delete
        var copy = Path.Combine(_folder, "copy.db");
        File.Copy(SqliteWorldState.FileFor(_folder, _world), copy);
        var copied = new SqliteWorldState(copy);
        _open.Add(copied);
        Assert.Equal("42", copied.GetValue("s", "k"));
    }
}
