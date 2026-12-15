---
id: shell/explorer
path: The shell
keywords: explorer, tree, collapse, search, drag, reorder, rename
order: 30
---
# The explorer

The explorer lists every object in three tabs, each with a count: **Objects** (visual objects, nested in
their panels), **Queries** (connections, then queries) and **Other** (everything else, and the shared
code files). Selecting an object on the canvas, or creating one, switches to its tab.

- **Collapse** a container with ▸/▾. A collapsed row shows how many objects it hides,
  e.g. `Orders panel (12)`. The header's buttons collapse or expand everything. Collapsing is only a
  view: it doesn't change the world, and it's remembered per world in your settings.
- **Keyboard:** → expands (or moves to the first child), ← collapses (or moves to the parent), and
  keypad * expands everything under the row.
- **Search:** type in the box to get a flat list in the current tab, matched on name, type or ID. The
  tab labels then show how many matches each tab has. Clear it to get the tree back.
- **Drag** a visual object's row onto a panel (or the empty part of the Objects tab) to move it inside, or near the top or bottom
  edge of a row to reorder it among that row's siblings. It's one undo step.
- **Right-click** a row for Rename, Delete, Bring to front and Send to back.

Selecting an object on the canvas expands its row's ancestors and scrolls it into view.

Rows are compact by default: about 20 px high, the type dimmer on the same line. **View → Comfortable
explorer rows** switches to the taller rows with the type on the right.
