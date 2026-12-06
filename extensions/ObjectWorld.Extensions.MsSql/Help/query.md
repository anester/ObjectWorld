---
id: objectworld.mssql/query
types: mssql.query
keywords: query, sql, select, parameters, run, result, completed, failed
order: 20
---
# SQL Server query

One SQL statement against a connection. Its result is a table for grids, charts, lists and stat tiles.

- `sql`: the statement. Use `@name` for parameters; never build SQL by joining strings.
- `parameters`: the values for `@name`, edited in the inspector or set from a script.
- `autoRun` / `refreshSec`: run automatically when inputs change, or every few seconds.
- Status (not saved): `lastRunAt`, `rowCount`, `elapsedMs`, `lastError`.

**Completed** fires after a successful run, **Failed** after an error.

```csharp
// On a dropdown's Changed: show the orders with the chosen status.
var orders = World.Find<MsSqlQueryObject>("Orders");
orders.SetParameter("status", Event.Data?.AsStringOrNull() ?? "open");
var result = await orders.RunAsync(CancellationToken);
Print($"{result.RowCount} orders in {orders.ElapsedMs} ms");
```
