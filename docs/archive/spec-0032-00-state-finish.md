# Spec 32: State, the rest

**Status:** agreed 2026-12-15. Finishes Spec 29, whose deferred parts are listed in `docs/archive/specs-0027-0031-summary.md`.
**Idea:** show stored values and tables on the canvas, and take state along with a world.

| Task | State |
|---|---|
| 32.1 State bindings | Done (read only: bindings are one-way today, so no writing from a control; the Bind… completion of keys is not built) |
| 32.2 State table as a data source | Done |
| 32.3 Export with state, attach on import | Done (a question after the file is chosen, not a checkbox) |
| 32.4 State page: per-table clear, open folder | Done (a choice dialog, not a window) |
| 32.5 Remembered explorer state moves into state | Done |

## 1. State bindings

- A property can be bound to a stored value: `state:<object>.<key>`, and `state:shared.<key>` for the world-wide space. It follows the same binding rules as an object property, in the same Bind… prompt (with completion of the keys that exist).
- When a script writes the key, bound properties change, the same as when a bound property changes.
- A missing key reads as the property's default, and says "no value yet" in the binding's tooltip.
- Writing to a bound key from a control (a text box or slider) is allowed where the binding is two-way today, and follows the same limits as `state.set` (value size, world cap, trusted world only).
- Untrusted worlds: bindings show their default, and say why.

## 2. State table as a data source

- A new nonvisual type, **State table** (category Data, in Queries), refers to one of the world's state tables by name. It has `table`, an optional `where` (parameterized, with the existing parameter rules), `orderBy` and `limit` (default 1000).
- It is a data source like any query: grids, charts, lists and drop-downs use it as `source`, and it follows the same `PointSelected` and column rules.
- It refreshes when the table is written, with a short delay so many writes make one refresh.
- Read only. Edits go through `State.table(...)`.
- Table, column and order names are checked as plain identifiers, as in Spec 29.

## 3. Export with state

- The world export dialog gets "Include state" (off by default; shown only when the world has state, with its size).
- On, it writes the world file and the `.oworld-state` file side by side, with the same base name.
- Importing a world file that has a state file with the same base name beside it asks "Import its state too?" and, if yes, attaches it to the new world even when it got a new ID.
- State from a file is checked as in Spec 29 §4 (size, limits, names), and never runs anything.

## 4. State page

The World state… dialog adds: a table list with row counts, **Clear table** per table (confirmed), and **Open folder** (shows the state folder, selecting the file). Clear all stays.

## 5. Remembered explorer state

The explorer's tab, scroll and expanded rows (Spec 27) move from settings into the state database, under a reserved `app:` key space that scripts can't read or write. Existing settings are read once and moved, then removed from settings. If the state can't be opened, the explorer works as before and forgets.

## 6. Not included

Merging state on import, sync, encryption, and moving other app settings into state.

## 7. Checks

- A bound label changes when a script sets the key, and after a restart shows the stored value.
- A grid and a chart show a state table; inserting a row refreshes them once.
- Names with quotes, spaces or SQL are refused for table, column and order.
- Export with state, import in a fresh library: values and tables match, under a new ID too.
- Per-table clear removes only that table.
- Old settings with explorer state are moved once; a library without state still opens.
- Island rule: apps can't reach state through bindings or the table source (tested).
- UI Automation walk: bind a label, edit a state value through a script, view a table in a grid, clear it.
