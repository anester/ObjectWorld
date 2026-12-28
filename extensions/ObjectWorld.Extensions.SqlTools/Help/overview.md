---
id: objectworld.sqltools/overview
keywords: sql, schema, tables, columns, test connections, tools
order: 0
---
# SQL tools

Helpers for SQL Server and PostgreSQL connections. It needs no permissions of its own (`uses` is empty);
it works through your connections.

- **[Data pages](help:objectworld.sqltools/data-page)**: File → New data page… makes a page for an investigation or
  one table, with grids for its sections and one drop-down to switch between databases.
- **[Record explorer](help:objectworld.sqltools/record-explorer)**: start from an ID and see everything the
  database knows about it, with the help of a [data map](help:objectworld.sqltools/data-map).
- **View → SQL schema** opens a panel listing the tables of a connection, with their columns, keys, indexes and links (foreign keys)
  to and from other tables. What couldn't be read is said above the list. Double-click a
  table to create a query for it.
- **Tools → Test all SQL connections** connects to every SQL Server and PostgreSQL connection in the
  world and reports which work.

See also [SQL Server](help:objectworld.mssql/overview) and
[PostgreSQL](help:objectworld.postgres/overview).
