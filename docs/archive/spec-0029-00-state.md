# Spec 29: Stateful data

**Status:** agreed 2026-12-15.
**Idea:** scripts and objects can keep values between runs, in a SQLite file next to the world.

| Task | State |
|---|---|
| 29.1 The state database | Done |
| 29.2 Key/value state for scripts | Done (bindings `state:<object>.<key>` Deferred: not built, scripts read keys) |
| 29.3 Tables for scripts | Done (a table as a grid/chart `source` Deferred: not built) |
| 29.4 Objects and extensions use it (remembered UI state) | Deferred: optional per §5; settings keep working |
| 29.5 Viewing, clearing, size limits | Done (World state… dialog with Clear all; no per-table clear; no "Export with state" in the export dialog) |

## 1. The database

- One SQLite file per world, in a `state` subfolder of the world library (`state/<world id>.db`), created on first use. A world that never uses state has no file. Nothing is written next to where a world was imported from.
- Kept apart from the world file, so the world file stays small, clean and safe to share. A normal world export doesn't include it.
- The file follows the world: Duplicate copies it, Move to trash keeps it, Empty trash and Delete forever remove it. A world imported under a new ID starts with no state (or gets the imported state, see §4).
- Uses `Microsoft.Data.Sqlite`, already in the product. WAL mode, one writer, readers don't block.
- Opened only for the world that is open, and closed with it.

## 2. Key/value state

For behaviors and scripts:

- `state.get(key, default)`, `state.set(key, value)`, `state.remove(key)`, `state.keys(prefix)`.
- Values are what a world value can be: text, number, true/false, a list or an object. Stored as JSON.
- Keys are scoped to the object that wrote them; `state.shared` is a world-wide space for all objects.
- Bindings can read a key: `state:<object>.<key>`. A change in a key raises the same change notice a property does.

## 3. Tables

- `state.table(name)` returns a table with `insert`, `update`, `delete` and `query` (a parameterized `select`), with columns made from the first row's fields.
- Only the scripts' own tables can be touched; the world's internal tables can't be reached by name.
- Every query is parameterized; table and column names are checked as plain identifiers.
- A table is a data source, so a grid or chart can show it with `source`.

## 4. Taking state along

- **Export state** (world menu): writes the world's state to a file you choose (`.oworld-state`, a copy of the database, checked and compacted first).
- **Import state** into a world: replaces its state after a confirmation that shows the size and when it was exported. A way to merge is not included.
- **Export with state**: an option in the world export dialog that writes the world file and the state file side by side. Importing both together attaches the state to the new world, even if it got a new ID.
- State from an untrusted source is data only: it can't run anything, and values are checked on import the same as on write (size, limits, table names).

## 5. Remembered by the app

The state database is the place for what the app should remember per world, replacing scattered settings:
explorer tab, expanded nodes and scroll (Spec 27), the left dock choice, query history, last-used values of inputs.
Moving these is optional per item and done only when it is easy; settings keep working.

## 6. Limits and care

- A size cap per world (default 50 MB). Past it, writes fail with a clear message, and nothing is deleted.
- A single value is limited to 1 MB.
- Untrusted worlds can't read or write state.
- A State settings page: size, a table list with row counts, Clear one table, Clear all (confirmed), and Open folder.
- Secrets are not stored here. Values given a secret type are refused.

## 7. Not included

Sync between machines, encryption of the file, SQL typed by the user against the state file directly, and history or audit trails for alerts (a later spec on top of this).

## 8. Decided

- A world copied to another machine doesn't take its state by default; export and import of state (§4) is how to take it.
- The file lives in the library's `state` subfolder, not beside an imported file.

## 9. Checks

- Values round-trip across a restart for each kind of value.
- Two objects with the same key don't collide; `shared` does.
- Table names with quotes, spaces or SQL in them are refused.
- The cap holds and leaves data intact.
- An untrusted world gets a clear refusal.
- Export state, then import it on a copy of the library: values and tables match.
- Duplicate a world: the copy has the state; deleting forever removes the file.
- Import world with state under a new ID: the state is attached.
