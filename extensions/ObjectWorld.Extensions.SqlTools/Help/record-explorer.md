---
id: objectworld.sqltools/record-explorer
types: sqltools.record
keywords: record explorer, investigate, id, lookup, follow, sections, labels, compare, before and after, find a value, sqltools.record
order: 12
---
# Record explorer

Start from an ID, and see everything the database knows about it, without writing a query. Add a **Record
explorer**, choose its `connection` and its `map` (a [data map](help:objectworld.sqltools/data-map)) in the
inspector, and press **Read the map**. It only reads.

## Looking up

Choose a starting point, fill in its boxes and press **Look up** or Enter. One row is opened; several are
listed to choose from. In a starting point with one box you can paste a list, one value a line, up to 100.
**Recent** has the last lookups. They are kept until the world closes, and never saved.

## The record

- A value that points at another row shows that row's label beside it: `StatusId 3 (Failed)`. Click the
  label to go there. **Back**, **Forward** and the trail bring you back.
- Below are the **sections**: rows that point at this one. A section loads when you open it, by itself: a
  slow or failing one leaves the others alone, and has its own Refresh and Cancel. It shows as many as
  1,000 rows and says how many there are, or *many* when counting takes too long.
- **Add section…** lists every table that can be reached, up to six links away, with the ways there. The
  section is saved in the map, for every record of that table. A row reached several times is shown once,
  with the number of times.
- **Beside** opens a second record next to the first. Right-click a value to copy it.
- **Show SQL** gives the statement with its values, to paste into a query tool. **Make a query object**
  adds it to the world; give its parameters a value, since keys aren't written into the world.

## Find a value

**Find a value…** counts where a value appears in the key and link columns of the map's tables. Columns
without an index are only searched when you say so, because the server has to read the whole table.

## Before and after

**Remember this** keeps the record and its sections in memory. Let your process run, then **Compare… →
Compare with now** shows what was added, removed and changed. Leave out columns that always change, such as
a modified date. **Compare databases** does the same with another connection. The two are read at slightly
different moments. Nothing is saved, unless you copy the comparison as text or CSV.

## Bindings and scripts

`table`, `key` and `row` hold the open record, for bindings such as `{Explorer.row.Id}`. They are never
saved. The events are RecordOpened, NotFound and Failed.

```csharp
var explorer = World.Find<RecordExplorerObject>("Explorer");
await explorer.Open("Order number", "A-1042");
await explorer.OpenRecord("OrderLines", 1042, 1);
await explorer.Back();
```

Rows, keys and comparisons are never written to the world, its state, its history or the log.
