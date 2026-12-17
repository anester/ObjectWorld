---
id: types/statetable
types: statetable
path: Built-in types
keywords: state, table, data source, rows, grid, chart, stored
order: 169
---
# State table

A data source that shows one of the world's **state tables**: the tables scripts keep with
`State.Table("name")`. Point a data grid, chart, list or drop-down at it with their `source`. It reads
only; change the rows through `State.Table(...)`.

| Property | Meaning |
|---|---|
| `table` | The table's name (letters, digits and underscores). |
| `where` | Which rows, e.g. `total > @min`. Values go in `parameters`, never inside the text. |
| `parameters` | The values of `@name` in `where`. |
| `orderBy` | Columns, each optionally followed by `asc` or `desc`, e.g. `total desc, id`. |
| `limit` | The most rows to show (default 1000). |

It reads again a moment after the table is written, so many writes make one refresh. A table that
doesn't exist yet shows no rows. Untrusted worlds can't read state, so they show nothing; apps have no
state at all.

```csharp
State.Table("orders").Insert(new { customer = "Ann", total = 12.5 });
World.Find<StateTableObject>("Orders").Where = "total > @min";
World.Find<StateTableObject>("Orders").SetParameter("min", 10);
```
