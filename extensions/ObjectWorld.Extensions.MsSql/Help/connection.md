---
id: objectworld.mssql/connection
types: mssql.connection
keywords: connection, connection string, secret, readonly, timeout, test
order: 10
---
# SQL Server connection

- `connectionString`: the name of the secret that holds the connection string.
- `readOnly`: keep data safe from queries that write (the default).
- `commandTimeoutSec`: how long a query may take, 1 to 3600 seconds.
- `maxRows`: results are cut off after this many rows and marked truncated.
- `serverVersion` (not saved): reported by the last **Test connection**.

Scripts can query a connection directly, with parameters:

```csharp
var db = World.Find<MsSqlConnectionObject>("Sales DB");
var rows = await db.QueryAsync(
    "select count(*) as n from orders where status = @status",
    new Dictionary<string, object?> { ["status"] = "open" },
    CancellationToken);
World.Find<LabelObject>("Open orders").Text = rows.GetValue(0, 0).ToString();
```
