# Spec 44: Data pages

**Status:** agreed 2026-12-27. Depends on Spec 41 (the data map is a world file). View only.
**Idea:** start from an ID, or from a few values that identify something, and see everything the database knows about it, across many normalized tables, without writing joins by hand. For SQL Server and PostgreSQL, through one shared layer that another database can join later.

| Task | State |
|---|---|
| **A. The shared layer** | |
| 44.1 Read-only that can't be escaped | Not started |
| 44.2 Catalog: keys, indexes, foreign keys | Not started |
| 44.3 Query builder and exact key values | Not started |
| 44.4 Conformance tests for any dialect | Not started |
| **B. The data map** | |
| 44.5 The map: tables, links, labels, starting points | Not started |
| 44.6 The map editor and suggested links | Not started |
| **C. Investigating** | |
| 44.7 Starting points and lookup | Not started |
| 44.8 The Record explorer control | Not started |
| 44.9 Sections through several tables | Not started |
| 44.10 Find a value | Not started |
| 44.11 Compare before and after | Not started |
| **D. Pages** | |
| 44.12 New data page: an investigation | Not started |
| 44.13 New data page: one table | Not started |
| 44.14 Switching between databases | Not started |
| **E. Finish** | |
| 44.15 Sample, help, completion, checks | Not started |

**Examples here and everywhere in the repository are made up:** a shop with `Orders`, `OrderLines`, `Customers`, `Shipments` and `Statuses`. A typical session: someone reports order `A-1042`; type it in, see the order with its status *name* and customer,
its lines, shipments and import messages; follow a shipment to its carrier; go back.

## 1. The shared layer

Everything lives in `ObjectWorld.Extensibility.Sql` and the SQL tools extension, and **works only through the shared types**. Neither the map, the explorer nor the page wizard may name a database or test for one.
What differs goes in `SqlDialect`; a connector extension supplies its dialect and nothing else. A new database is then a new dialect that passes §1.4.

**Read-only that can't be escaped (44.1).** Today a read-only query runs in a transaction that is rolled back (SQL Server) or marked read-only (PostgreSQL). Text with its own `COMMIT` ends that transaction, and what follows can write. Fix this first, for every existing query too:

- Before a read-only query runs, a small tokenizer (which knows strings, comments and quoted names, per dialect) checks the text. Allowed: statements that begin with `SELECT`, `WITH`, `VALUES`, `DECLARE` or `SET @variable`, and `EXPLAIN` without `ANALYZE`. Refused:
  transaction control, any writing statement, also inside `WITH`, `SELECT … INTO`, and calling procedures. What it doesn't recognize is refused. The message names the word and says how to go on.
- A connection gets `allowProcedures` (default off), since a procedure can commit by itself; the inspector says so. Existing worlds that call procedures through a read-only connection get this message, and the change is in the release notes.
- The transaction stays as a second guard. After the query, if the transaction is no longer open, it is reported as an error.
- Help says plainly that functions the server lets a `SELECT` call are beyond this check, and that a **login that can only read** is the real protection.

**Catalog (44.2).** `SqlSchema` grows, read with catalog queries per dialect: columns with type, length, nullable and computed; primary key; unique keys and indexes (columns in order); foreign keys (several columns, names, across schemas).
Anything the login may not see is left out with a note, and the rest works. Loaded on request, in the background, cached per connection until Refresh. The existing schema panel shows keys and links too.

**Query builder (44.3).** A small model (table, columns, joins, conditions on parameters, order, row limit) that a dialect turns into text. Every name is quoted by the dialect, every value is a parameter. No text from the user or the database is ever put into SQL.

- **Exact key values:** keys are kept as the driver gave them, with their column type, not as converted world values, which lose decimals, binary values and date precision. Shown as text; used as they are.
- **Parameters are typed from the column** (type and length), so an index is used: a Unicode parameter against a non-Unicode SQL Server column would scan the table. Text typed by the user is converted to the column's type, and refused with a message if it doesn't fit.
- **Being a good guest:** a row limit on every query, the connection's time limit, a lock wait of at most 5 seconds, at most 4 queries at once per connection, and Cancel that stops the query on the server.

**Conformance (44.4).** One abstract test class with the behavior every dialect must have: quoting odd names, each key type there and back, catalog contents, multi-column keys, limits, cancelling, and the read-only cases. The tests' SQLite dialect passes it on every build, without a server; SQL Server and PostgreSQL run the
same class in the integration tests, which skip when there is no server. A help page for extension authors lists what a dialect must provide.

## 2. The data map

What the database doesn't say, the user says once. A **data map** is a world file (`owdatamap`, readable JSON), so it can be copied to another world, exported, and compared. It holds names only, never rows or secrets.

**Contents (44.5):**

- **Tables** in use, each with a friendly name, a **label** (the column or columns that name a row, such as `Name`), and columns to hide or show first.
- **Links:** from columns to columns, one or several, with a name for each direction ("Customer", "Orders"). Three origins, always shown: **declared** (a foreign key), **added** (by the user), **suggested** (not used until accepted).
  Foreign keys are used where they exist, but nothing requires them. A link may have a fixed condition (`EntityType = 'Order'`), for tables that point at several kinds of thing.
- **Key columns** for tables and views with no primary key. Without any, rows are shown but can't be opened or compared.
- **Starting points** (§3) and **sections** (§4).
- The map names no connection, so it works for any database with the same tables. Tables or columns that a connection doesn't have are marked, and only what uses them is off.

**Editor (44.6).** Opening the file shows tables, links, starting points and sections, as lists with search (a schema can have thousands of tables). **Add tables…** offers a table and those it links to, a chosen number of steps out.

- **Suggest links** compares names and types: `CustomerId` with `Customers.Id` or `Customers.CustomerId`, the same name as another table's key, with usual prefixes and endings handled. Each suggestion gives its reason. Accept or dismiss, one or many; a dismissed one doesn't come back.
- **Check a link** (on request): looks up a sample of 100 values and says how many match ("97 of 100 found").
- A new link to a column with no index gets a "may be slow" mark.

## 3. Starting points (44.7)

A starting point says how an investigation begins:

- **By key:** one box, such as *Order ID*.
- **By unique values:** several boxes that together find the row, such as *Store*, *Order number* and *Year*. A box can be optional, or a drop-down filled from a table.
- **By query:** the user's own `SELECT`, with `@name` parameters as boxes, that returns the key columns of the root table. For lookups that go through several tables.

Each has a name, a root table, and boxes with a label and a type. Unique keys in the catalog are offered as ready-made starting points.

- One row found: it opens. **Several:** a list to pick from. **None:** a message with what was searched for, and which connection.
- Pasted text is trimmed. **Paste a list:** several IDs, one per line (up to 100), open as a list to step through.
- Recent lookups are kept in memory until the world closes, never saved.

## 4. Looking around

**The Record explorer control (44.8)**, `sqltools.record`, takes a `connection` and a `map`:

- **At the top:** the starting points and their boxes.
- **The record:** one row as a list of names and values. A link to one row shows its **label beside the raw value**: `StatusId: 3 (Failed)`, `CustomerId: 42 (Example Ltd)`. This turns normalized rows into something readable, done with joins in the same query, not one query per value.
  Empty values can be hidden. JSON and XML can be shown formatted, long text opened, any value copied. Binary data shows its size.
- **Sections below:** the rows that point at this one, one section per link, each a grid with labels filled in the same way, and a count.
- **Follow any link** by click: that row becomes the record. A trail shows the way (`Order A-1042 › Shipment 77 › Carrier 5`), with Back and Forward. **Open beside** shows two records next to each other.
- **Show SQL** on the record and every section gives the statement and its parameters, ready to paste into a query tool. **Make a query object** adds it to the world.
- Sections load when opened, or all at once by a setting. Each has its own progress, error, Cancel and Refresh, so a slow table doesn't hold up the rest. A count over its time limit shows "many".
- Properties: `connection`, `map`, `startingPoint`, `sections`, `loadAll`. Runtime-only, for bindings: `table`, `key`, `row`. Events `RecordOpened`, `NotFound` and `Failed`. Script handle: `Open(startingPoint, values)`, `OpenRecord(table, key)`, `Back`, `Refresh`.

**Sections through several tables (44.9).** In a normalized database, what matters is often two or more links away.

- A section follows a **path** of links, up to six: `Order → OrderShipments → Shipments → ShipmentEvents`. The rows of the last table are shown, plus any columns chosen on the way. Pure join tables (nothing but keys) are passed through and left out by default.
- **Add section…** lists the tables that can be reached, with their shortest paths, and lets the user pick between several ("as billing customer", "as shipping customer"). Shown as readable steps, not SQL.
- Rows that are repeated by a path are shown once, with the number of times.
- A section can instead be the user's own `SELECT` with the record's key as parameters.
- Sections are ordered, named, filtered, sorted and grouped into tabs, and saved in the map per root table, so the work of finding the way is done once.

**Find a value (44.10).** "Where does this ID appear?" Searches chosen tables' key and link columns of a fitting type, a few at a time, showing results as they come (table, column, count, Open). Indexed columns come first. Columns without an index are listed and searched only if the user says so. Cancel at any time.

**Before and after (44.11).** **Remember this** keeps the record and its sections (up to 1,000 rows each) in memory. After the process has run, **Compare** reads them again and shows what was added, removed and changed, with old and new values, matched by key. Columns can be left out, such as a modified date.
Several can be kept, with times. **Compare with another connection** shows the same record from two databases side by side. They are read at slightly different moments, and the view says so. Nothing is saved unless the user exports the comparison as text or CSV.

## 5. Pages

**World → New data page…** (and from the schema panel) makes ordinary objects that can be moved, restyled, bound and scripted like any others. They go on the desktop, in a new window, or in a new app (with its own copy of the connection object, which holds only the secret's name). One undo step removes the page.
Making it again creates a new one, and never overwrites a changed page.

- **Investigation (44.12), the main one:** choose a connection, a map (or make one now), a starting point, and sections. The result is input boxes, a Record explorer for the record, and a data grid with its own query object for each section, wired with bindings to the record's key. Then **any grid, chart or alert** can be added beside them.
  The choice "one Record explorer only" makes the compact form.
- **One table (44.13):** choose a table or view, and columns. The result is filter boxes for the chosen columns, a grid with labels for its links, paging by key, and the selected row's detail. The filters run in the database, not over the first rows only.
- The preview shows the page's parts and the SQL before anything is created.

**Switching databases (44.14).** Connections get `environment` (free text, such as *Development*) and `environmentColor`. The Record explorer and generated pages show it as a coloured bar at all times. A page has one connection drop-down for everything on it; switching clears the page, then looks up the same starting values again.
A connection marked `production` asks before **Find a value** on unindexed columns and before `loadAll`.

## 6. Care with data

- Rows, keys, lookups and comparisons are **never** written to the world file, state, history or log. Errors in the log have values removed. Only the user's own copy or export takes data out.
- View only: there is no edit, and nothing here works on a connection that isn't read-only without first saying so.
- Untrusted worlds don't query, as now.
- A data map and generated queries contain table and column names. The Export dialog says so when a world has them.

## 7. Not included

Editing rows, running procedures from pages, diagrams of the schema, saved comparisons, joining tables from two databases in one query, query plans, other databases (the layer is ready for them), and suggestions of links from the data alone.

## 8. Checks

- Read-only: `COMMIT; DELETE …`, the same hidden with comments and odd spacing, words inside strings and quoted names (allowed), writing in `WITH`, `SELECT INTO`, a procedure with and without `EXEC`, and several statements. On a real server too, in the integration tests.
- Every key type there and back: big integers, decimals of 38 digits, GUIDs, dates to the last digit, text with trailing spaces, binary, and several columns.
- Names with quotes, brackets, spaces, SQL and other alphabets, everywhere a name goes.
- The made-up shop database, in SQLite: with foreign keys, and **the same without any**, where accepted suggestions must give the same investigation.
- Paths: several ways to one table, a table linked to itself, a join table, a loop, six steps, and repeated rows.
- Lookups: one, several, none, values of the wrong type, and a pasted list.
- Comparing: added, removed, changed, no key, and more rows than the limit.
- A slow, failing or forbidden table affects only its section. Cancel reaches the server (a fake driver in the unit tests).
- After a session, the saved world, state, history and log don't contain a marker value that was in the rows.
- The shared code names no database (a test that searches it), and a made-up third dialect in the tests works in the map, explorer and wizard.
- A schema of 5,000 tables stays usable in the map editor.
- `samples/data-page.oworld.json` with `samples/data-page.sql` for both databases: the made-up shop. UI Automation walk of what works with no server: the map editor, the wizard's preview, and a clear message without a connection.
- **For the user's hand check:** both real databases, a large real schema, speed, locks, and Cancel on the server.
