using Microsoft.Data.Sqlite;

namespace ObjectWorld.Extensibility.Sql.Tests;

/// <summary>The made-up shop of Spec 44, in a SQLite file under the temporary folder: with its foreign keys, or the same without any.</summary>
public sealed class ShopDatabase : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"objectworld-shop-{Guid.NewGuid():N}.db");

    public ShopDatabase(bool foreignKeys = true)
    {
        ConnectionString = new SqliteConnectionStringBuilder { DataSource = _path, Pooling = false, ForeignKeys = false }.ToString();
        string References(string table) => foreignKeys ? $" REFERENCES {table}(Id)" : "";
        Execute($"""
            CREATE TABLE Statuses (Id INTEGER PRIMARY KEY, Name varchar);
            CREATE TABLE Customers (Id INTEGER PRIMARY KEY, Name varchar NOT NULL, Email varchar);
            CREATE TABLE Products (Id INTEGER PRIMARY KEY, Name varchar);
            CREATE TABLE Carriers (Id INTEGER PRIMARY KEY, Name varchar);
            CREATE TABLE Orders (Id INTEGER PRIMARY KEY, Number varchar NOT NULL UNIQUE, Store varchar, Year int,
                CustomerId int{References("Customers")}, ShippingCustomerId int{References("Customers")}, StatusId int{References("Statuses")},
                ParentOrderId int{References("Orders")}, Note varchar);
            CREATE TABLE OrderLines (OrderId int NOT NULL{References("Orders")}, LineNo int NOT NULL, ProductId int{References("Products")}, Quantity int, PRIMARY KEY (OrderId, LineNo));
            CREATE TABLE Shipments (Id INTEGER PRIMARY KEY, CarrierId int{References("Carriers")}, StatusId int{References("Statuses")}, Weight real);
            CREATE TABLE OrderShipments (OrderId int NOT NULL{References("Orders")}, ShipmentId int NOT NULL{References("Shipments")}, PRIMARY KEY (OrderId, ShipmentId));
            CREATE TABLE ShipmentEvents (Id INTEGER PRIMARY KEY, ShipmentId int{References("Shipments")}, Message varchar);
            CREATE TABLE ImportMessages (Id INTEGER PRIMARY KEY, EntityType varchar, EntityId int, Message varchar);
            CREATE VIEW OrderNames AS SELECT o.Id AS OrderId, o.Number, c.Name AS Customer FROM Orders o JOIN Customers c ON c.Id = o.CustomerId;
            CREATE INDEX ix_orders_customer ON Orders (CustomerId);
            CREATE INDEX ix_events ON ShipmentEvents (ShipmentId);

            INSERT INTO Statuses VALUES (1, 'New'), (2, 'Sent'), (3, 'Failed');
            INSERT INTO Customers VALUES (42, 'Example Ltd', 'post@example.com'), (43, 'Sample Stores', NULL);
            INSERT INTO Products VALUES (1, 'Kettle'), (2, 'Teapot');
            INSERT INTO Carriers VALUES (5, 'Quick Parcels');
            INSERT INTO Orders VALUES
                (1042, 'A-1042', 'North', 2026, 42, 43, 3, NULL, NULL),
                (1043, 'A-1043', 'North', 2026, 42, 42, 1, 1042, 'Replaces A-1042'),
                (1044, 'B-1', 'South', 2026, 43, 43, 2, NULL, NULL),
                (1045, 'B-2', 'South', 2026, 99, NULL, 2, NULL, NULL);
            INSERT INTO OrderLines VALUES (1042, 1, 1, 2), (1042, 2, 2, 1), (1043, 1, 1, 1), (1044, 1, 2, 5);
            INSERT INTO Shipments VALUES (77, 5, 3, 1.5), (78, 5, 2, 0.5);
            INSERT INTO OrderShipments VALUES (1042, 77), (1042, 78), (1043, 78);
            INSERT INTO ShipmentEvents VALUES (1, 77, 'Picked up'), (2, 77, 'Lost'), (3, 78, 'Picked up');
            INSERT INTO ImportMessages VALUES (1, 'Order', 1042, 'Imported'), (2, 'Order', 1042, 'Carrier refused'), (3, 'Customer', 1042, 'Another kind of thing');
            """);
    }

    public string ConnectionString { get; }

    public void Execute(string sql)
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public SqlSettings Settings => new(ConnectionString, ReadOnly: true, 30, 100_000);

    public Task<SqlSchema> ReadSchemaAsync(SqlDialect dialect) => SqlCatalog.ReadAsync(dialect, Settings, TimeProvider.System, CancellationToken.None);

    public static DataMapTableRef Ref(string name) => new("main", name);

    /// <summary>A map of the whole shop: what the database declares, every suggestion accepted, and the link with a condition.</summary>
    public async Task<DataMap> CreateMapAsync(SqlDialect dialect)
    {
        var schema = await ReadSchemaAsync(dialect);
        var map = DataMapEditing.AddTables(new DataMap(), dialect, schema.Tables);
        map = DataMapEditing.AddLinks(map, new MappedDatabase(map, schema, dialect).Links.Select(l => l.Map));
        map = DataMapEditing.AddLinks(map, DataMapEditing.Suggest(new MappedDatabase(map, schema, dialect)).Select(s => s.Link));
        return DataMapEditing.AddLinks(map, [new DataMapLink("messages", Ref("ImportMessages"), ["EntityId"], Ref("Orders"), ["Id"]) { Name = "Order", ReverseName = "Import messages", Conditions = [new("EntityType", "Order")] }]);
    }

    public void Dispose()
    {
        try { File.Delete(_path); } catch (IOException) { }
    }
}
