---
id: objectworld.sqltools/data-map
keywords: data map, owdatamap, links, foreign keys, suggest links, starting point, label, tables, investigate
order: 10
---
# Data maps

A data map says once what a database doesn't say itself: what its tables are called, which column names a
row, and how the tables belong together. It is a file of the world (`.owdatamap`), made with **New** in the
Files pane. It holds names of tables and columns only, never rows or secrets, and doesn't say which
connection it is for: it works with any database that has the same tables.

Open the file, choose a connection and press **Read tables**. Each change is saved at once, and **Undo**
takes it back.

## Tables

**Add tables…** lists the tables of the database. Choose one and press **With linked tables** to get those
around it too, as many steps away as you like. For each table:

- **Friendly name:** what you call one row, such as *Order*.
- **Label:** the column, or columns, that name a row, such as `Name`. It is shown beside every value that
  points at the row.
- **Key:** only for a view, or a table without a primary key. Without any key its rows are shown, but can't
  be opened.
- **First** and **Hide:** which columns come first, and which aren't shown.

## Links

A link goes from the columns that hold a value to the columns it identifies. Its origin is always shown:

- **Declared:** a foreign key of the database. These are used without doing anything.
- **Suggested, accepted:** **Suggest links…** compares names and types, and gives its reason for each. None
  is used until you accept it, and a dismissed one doesn't come back.
- **Added:** made by you with **New link…**, with one or several columns. A link can have a fixed condition,
  for a table that points at several kinds of thing: only where `EntityType` is `Order`.

**Check this link** looks up as many as 100 values and says how many are found. *May be slow* means that a
column has no index, so the server may have to read the whole table.

## Starting points

How an investigation begins: by a key, by several columns that together find a row, or by a query of your
own that returns the key columns of the table, with `@name` for each box. A box may be left empty if you
allow it, and can be a drop-down filled from a table.

## Another database

A table that isn't there under the same schema is looked for by its name, and used when there is only one.
What a database doesn't have is marked with the reason, and only what uses it is off.
