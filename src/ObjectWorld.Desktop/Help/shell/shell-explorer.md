---
id: shell/explorer
path: The shell
keywords: explorer, tree, collapse, search, drag, reorder, rename
order: 30
---
# The explorer

The explorer lists every object, grouped under **Screen** (visual objects, nested in their panels),
**Connections**, **Queries** and **Other**.

- **Collapse** a heading or a container with ▸/▾. A collapsed row shows how many objects it hides,
  e.g. `Orders panel (12)`. The header's buttons collapse or expand everything. Collapsing is only a
  view: it doesn't change the world, and it's remembered per world in your settings.
- **Keyboard:** → expands (or moves to the first child), ← collapses (or moves to the parent), and
  keypad * expands everything under the row.
- **Search:** type in the box to get a flat list matched on name, type or ID. Clear it to get the
  tree back.
- **Drag** a visual object's row onto a panel (or Screen) to move it inside, or near the top or bottom
  edge of a row to reorder it among that row's siblings. It's one undo step.
- **Right-click** a row for Rename, Delete, Bring to front and Send to back.

Selecting an object on the canvas expands its row's ancestors and scrolls it into view.
