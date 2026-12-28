---
id: objectworld.postgres/connection
types: pg.connection
keywords: connection, connection string, secret, readonly, timeout, test
order: 10
---
# PostgreSQL connection

- `connectionString`: the name of the secret that holds the connection string.
- `readOnly` (the default): only statements that read are sent. See below.
- `allowProcedures`: let queries call procedures while `readOnly` is on (off by default). A procedure can
  commit by itself, so what it changes can stay.
- `commandTimeoutSec`: how long a query may take, 1 to 3600 seconds.
- `maxRows`: results are cut off after this many rows and marked truncated.
- `serverVersion` (not saved): reported by the last **Test connection**.

Scripts can query a connection directly, with parameters:

```csharp
var db = World.Find<PgConnectionObject>("Sales DB");
var rows = await db.QueryAsync(
    "select count(*) as n from orders where status = @status",
    new Dictionary<string, object?> { ["status"] = "open" },
    CancellationToken);
World.Find<LabelObject>("Open orders").Text = rows.GetValue(0, 0).ToString();
```

## What read-only means

Before a query is sent, its text is checked. It may begin with `SELECT`, `WITH`, `VALUES`, `DECLARE` or `EXPLAIN` (without `ANALYZE`). Everything else is refused, with a message that names the word:
writing, also inside `WITH`, `SELECT … INTO`, `COMMIT` and other transaction control, other `SET`
statements, and procedures. A column whose name is such a word goes in quotes: `"update"`.

The query then runs in a transaction that is never committed. If something ended that transaction anyway, you get an error.

**Functions that a `SELECT` calls can't be checked from here, and some can write.** The real protection
is a **login that can only read**.
