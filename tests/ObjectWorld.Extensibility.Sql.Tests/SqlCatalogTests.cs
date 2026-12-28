namespace ObjectWorld.Extensibility.Sql.Tests;

/// <summary>Spec 44.2: columns, keys, indexes and foreign keys, and what happens when a part can't be read.</summary>
public sealed class SqlCatalogTests : IDisposable
{
    private readonly SqliteFixture _f = new();

    public SqlCatalogTests() => _f.Execute("""
        CREATE TABLE "Order Lines" (OrderId INTEGER NOT NULL, LineNo INTEGER NOT NULL, Sku TEXT, Price REAL, Twice REAL AS (Price * 2), PRIMARY KEY (LineNo, OrderId));
        CREATE TABLE Parcels (Id INTEGER PRIMARY KEY, Line INTEGER, OrderId INTEGER, Code TEXT UNIQUE, ParentId INTEGER REFERENCES Parcels(Id),
            FOREIGN KEY (Line, OrderId) REFERENCES "Order Lines"(LineNo, OrderId));
        CREATE INDEX ix_parcels ON Parcels (OrderId, Line);
        CREATE UNIQUE INDEX ux_some ON Parcels (Line) WHERE Line > 5;
        CREATE VIEW AllParcels AS SELECT Id FROM Parcels;
        """);

    public void Dispose() => _f.Dispose();

    private class NoKeys : SqliteDialect
    {
        public override string? KeysQuery => null;
        public override string? ForeignKeysQuery => "SELECT * FROM not_there";
        public override string? CatalogNotesQuery => "SELECT 'Two tables are left out.'";
    }

    private Task<SqlSchema> Read(SqlDialect dialect) =>
        SqlCatalog.ReadAsync(dialect, new SqlSettings(_f.ConnectionString, ReadOnly: false, 30, 1), TimeProvider.System, CancellationToken.None);

    [Fact]
    public async Task Catalog_HasKeysIndexesAndForeignKeys_WithColumnsInOrder()
    {
        var schema = await Read(new SqliteDialect());

        Assert.Empty(schema.Notes);
        var lines = schema.Find("main", "Order Lines")!;
        Assert.Equal(["LineNo", "OrderId"], lines.PrimaryKey!.Columns);
        Assert.False(lines.Columns[0].Nullable);
        Assert.True(lines.Columns[2].Nullable);
        Assert.Equal(["Twice"], lines.Columns.Where(c => c.Computed).Select(c => c.Name));

        var parcels = schema.Find("main", "Parcels")!;
        Assert.Equal(["OrderId", "Line"], parcels.Indexes.Single(i => i.Name == "ix_parcels").Columns);
        Assert.True(parcels.Indexes.Single(i => i.Columns.SequenceEqual(["Code"])).IsUnique);
        Assert.False(parcels.Indexes.Single(i => i.Name == "ux_some").IsUnique); // only some rows
        Assert.True(parcels.IsIndexed(["Line", "OrderId"]));
        Assert.True(parcels.IsIndexed(["Id"]));
        Assert.False(parcels.IsIndexed(["ParentId"]));

        Assert.Equal(2, schema.ForeignKeys.Count);
        var link = schema.ForeignKeys.Single(k => k.TargetTable == "Order Lines");
        Assert.Equal(["Line", "OrderId"], link.Columns);
        Assert.Equal(["LineNo", "OrderId"], link.TargetColumns);
        Assert.Equal("Parcels", schema.ForeignKeys.Single(k => k.Columns.SequenceEqual(["ParentId"])).TargetTable); // to itself

        Assert.True(schema.Find("main", "AllParcels") is { IsView: true, PrimaryKey: null });
    }

    [Fact]
    public async Task PartThatCannotBeRead_BecomesANote_AndTheRestWorks()
    {
        var schema = await Read(new NoKeys());
        Assert.Equal(4, schema.Tables.Count);
        Assert.Empty(schema.ForeignKeys);
        Assert.Equal(3, schema.Notes.Count);
        Assert.Contains(schema.Notes, n => n.Contains("Foreign keys could not be read") && n.Contains("not_there"));
        Assert.Contains("Two tables are left out.", schema.Notes);
    }

    [Fact]
    public void Catalog_IsKept_UntilReadAgain()
    {
        var (connection, _) = _f.CreateObjects();
        var runtime = _f.World.GetRuntime<SqlConnectionRuntime>(connection.Id);
        var first = _f.Run(runtime.GetCachedSchemaAsync);
        _f.Execute("CREATE TABLE Later (Id INTEGER)");

        Assert.Same(first, _f.Run(runtime.GetCachedSchemaAsync));
        var again = _f.Run(runtime.GetSchemaAsync);
        Assert.NotNull(again.Find("main", "Later"));
        Assert.Same(again, _f.Run(runtime.GetCachedSchemaAsync));
    }

    [Fact]
    public void BuiltQueries_RunAFewAtATime()
    {
        var (connection, _) = _f.CreateObjects();
        var runtime = _f.World.GetRuntime<SqlConnectionRuntime>(connection.Id);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int running = 0, most = 0;
        ((SqliteDialect)runtime.Dialect).DuringSelect = async () =>
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref most, now);
            if (now == SqlConnectionRuntime.MaxConcurrentSelects)
                gate.TrySetResult(); // so many did run together
            await gate.Task;
            Interlocked.Decrement(ref running);
        };

        var select = new SqlSelect("main", "orders", [new(0, new SqlColumnInfo("id", "bigint"))]);
        var results = _f.Run(ct => Task.WhenAll(Enumerable.Range(0, 12).Select(_ => runtime.SelectAsync(select, ct))));

        Assert.All(results, r => Assert.Equal(3, r.Rows.Count));
        Assert.Equal(SqlConnectionRuntime.MaxConcurrentSelects, most);

        static void InterlockedMax(ref int target, int value)
        {
            for (var seen = Volatile.Read(ref target); value > seen; seen = Volatile.Read(ref target))
                Interlocked.CompareExchange(ref target, value, seen);
        }
    }

    [Theory]
    [InlineData(50, null, null, "t(50)")]
    [InlineData(null, 10, 2, "t(10,2)")]
    [InlineData(null, null, 7, "t(7)")]
    [InlineData(null, null, null, "t")]
    public void DisplayType_ReadsAsWritten(int? length, int? precision, int? scale, string expected) =>
        Assert.Equal(expected, new SqlColumnInfo("c", "t") { MaxLength = length, Precision = precision, Scale = scale }.DisplayType);
}
