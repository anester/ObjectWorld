---
id: objectworld.datagrid/datagrid
types: grid.datagrid
keywords: grid, table, columns, sort, filter, colour, color, selected row, row actions, rowselected, copy
order: 10
---
# Data grid

Shows its `source`'s rows, read-only.

- `columns`: comma-separated column names to show, in order. Empty shows every column.
- `sortColumn` and `sortDescending`: the sort order. Empty keeps the source's order. Clicking a header
  in interact mode changes it, and the choice is saved with the world.
- `columnWidth`: the starting width of each column.
- `filter` and `columnFilters`: the boxes above the rows. A row shows when a cell contains the text,
  ignoring case; `=text` is a whole cell and `!text` leaves matches out.
- `colorRules`: one rule per line, e.g. `status = Failed -> red`. Also `!=`, `>`, `>=`, `<`, `<=` and
  `~` (contains). The first rule that matches tints the row.
- `keyColumn`: the column that tells rows apart (empty: `id`, `name` or the first), so the selected row
  stays selected when the data changes.

In interact mode, selecting a row puts it in `row`, raises **RowSelected** with the row as a map in
`Event.Data`, and **Ctrl+C** copies the selected rows as tab-separated text. Other objects can be bound
to the selection, e.g. `{Orders.row.id}` for a grid named `Orders`.

**Row actions.** `rowActions` is a comma-separated list, e.g. `Open, Retry`, shown as buttons and on
right-click. Choosing one raises **RowAction** with `Event.Data` a map of `action` and `row`:

```csharp
// On RowAction
var data = (MapValue)Event.Data!;
var row = (MapValue)data.Entries["row"];
Print($"{data.Entries["action"]}: {row.Entries["id"]}");
```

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
