---
id: objectworld.datagrid/datagrid
types: grid.datagrid
keywords: grid, table, columns, sort, rowselected, copy
order: 10
---
# Data grid

Shows its `source`'s rows, read-only.

- `columns`: comma-separated column names to show, in order. Empty shows every column.
- `sortColumn` and `sortDescending`: the sort order. Empty keeps the source's order. Clicking a header
  in interact mode changes it, and the choice is saved with the world.
- `columnWidth`: the starting width of each column.

In interact mode, selecting a row raises **RowSelected** with the row as a map in `Event.Data`, and
**Ctrl+C** copies the selected rows as tab-separated text.

```csharp
// On RowSelected: show the customer of the picked row.
if (Event.Data is MapValue row && row.Entries.TryGetValue("customer", out var customer))
    World.Find<LabelObject>("Customer").Text = customer.ToString();
```

```csharp
var grid = World.Find<DataGridObject>("Orders grid");
grid.Columns = "id, customer, total";
grid.SortColumn = "total";
grid.SortDescending = true;
```
