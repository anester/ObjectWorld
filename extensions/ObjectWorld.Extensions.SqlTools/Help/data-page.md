---
id: objectworld.sqltools/data-page
types: sqltools.rows, sqltools.table, sqltools.connectionbar
keywords: data page, new data page, investigation, one table, filter, paging, environment, production, switch connection, table view, connection bar, record rows, sqltools.rows, sqltools.table, sqltools.connectionbar
order: 13
---
# Data pages

**File → New data page…** (also in the SQL schema panel) makes a page to look into a database with. It only
reads. Choose a connection, then a [data map](help:objectworld.sqltools/data-map), or a table to make a map
for: it takes in the tables around that one. The preview shows the parts and the SQL before anything is made.

- **Investigation:** a [Record explorer](help:objectworld.sqltools/record-explorer) with its starting points,
  and a data grid for each section you choose. **One Record explorer only** leaves the grids out.
- **One table:** filter boxes, rows a page at a time, and the selected row in a Record explorer.

The page goes in a panel on the desktop, in a new window, or in a new app. An app gets its own copy of the
connection object, with the name of the secret and never the secret, and of the map. Everything on the page is
an ordinary object: move it, restyle it, or put a chart beside it. One Undo removes the page. Making a page
again makes a new one.

## Record rows

A **Record rows** object is the data source of one section: its `explorer` says whose record it follows, and
`section` which section. Use it as the `source` of a grid, a chart or an alert. Each link has a column with the
label beside the raw value. The record's key isn't saved in the world, as it would be in a query's parameters.

## Table view

- Text in a filter box finds what begins with it; other values are compared as they are. Write `=`, `<>`, `<`,
  `<=`, `>` or `>=` before a value to say otherwise, or `empty` and `not empty`.
- Filters run in the database, over the whole table. What you type in them is never saved.
- Pages follow the table's key, so a table without one has a single page. Choose key columns in the map.
- `detail` is the Record explorer that opens the selected row.

```csharp
var orders = World.Find<RecordTableObject>("Orders table");
await orders.Search(new Dictionary<string, string> { ["Number"] = "A-10", ["StatusId"] = "<> 2" });
await orders.NextPage();
```

## Which database is this?

Give each connection an `environment`, such as *Development*, and an `environmentColor`. Record explorers,
Table views and Connection bars always show both. The **Connection bar** has the page's one drop-down:
choosing another connection clears the page and looks up the same starting values there. It offers the
connections that everything beside it can use: a query object of one kind of database can't run on another.

A connection whose environment is `production` asks before **Find a value** searches columns without an index,
and before a Record explorer with `loadAll` loads every section.

```csharp
await World.Find<ConnectionBarObject>("Orders connection").SwitchTo("Shop test");
```
