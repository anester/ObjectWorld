# Spec 6: Collapsible explorer tree

**Status:** agreed 2026-12-06. Done first: small, and nothing else depends on it.

| Task | State |
|---|---|
| 6.1 Chevrons, collapse and expand, child counts | Not started |
| 6.2 Collapse all / Expand all, keyboard, reveal the selection | Not started |
| 6.3 Remember the expand state per world | Not started |
| 6.4 Drag to reparent and reorder (optional, see §5) | Not started |
| 6.5 UI Automation check in the running app | Not started |

## 1. Today

`ExplorerViewModel` builds a flat list of `ExplorerNode`s, indented by `Depth`, under the group
headings Screen, Connections, Queries and Other. A search term switches to a flat list of matches.

## 2. Collapsing (6.1)

- Group headings and containers (any object whose type `IsContainer` and has children: panels,
  tabs, group boxes) show a chevron: ▸ collapsed, ▾ expanded.
- Clicking the chevron toggles it. Clicking the row still selects, as today.
- A collapsed row shows its descendant count after the name, e.g. `Orders panel (12)`. A collapsed
  group heading shows its count the same way: `Queries (4)`.
- Everything starts expanded.
- **Implementation:** keep the flattened list, not Avalonia's `TreeView`; selection, keyboard and
  UI Automation code already work against the list. `ExplorerNode` gains `IsExpandable` and
  `IsExpanded`. `Rebuild` skips the descendants of collapsed nodes.
- Collapsing doesn't change the world: no command, no undo entry, no unsaved change.

## 3. Navigation (6.2)

- The pane's header gets **Collapse all** and **Expand all** buttons (icons with tooltips).
- **Keys** on the focused row:
  - **→** expands, or moves to the first child if it is already expanded;
  - **←** collapses, or moves to the parent if it is already collapsed or has no children;
  - **\*** (on the numeric keypad) expands everything under the row.
- **Reveal:** when an object is selected anywhere else (on the canvas, by a script or by undo), its
  collapsed ancestors expand and the row scrolls into view.
- **Search** keeps today's flat list of matches. The chevrons aren't shown while searching, and
  clearing the search brings the previous expand state back.

## 4. Memory (6.3)

- The collapsed nodes are remembered **per world**, in the user settings file. Like run-mode window
  sizes, they are kept by world ID, at most 200 worlds, oldest dropped first.
- **Which nodes:** group headings by name, objects by ID. IDs that no longer exist are dropped when
  the state is saved.
- **When it saves:** with the settings, never in the world file. Run mode doesn't touch it.

## 5. Drag and drop (6.4, optional)

Do this only if it fits in about two steps; otherwise record it as deferred in `SPECS-DONE.md`.

- Dragging a visual object's row onto a container's row reparents it. Dragging it between rows
  reorders it among its siblings (z-order).
- It goes through the same commands as the canvas (`ShellViewModel.Run`), so it's undoable as one
  step.
- **Refused drops** show the no-drop cursor and do nothing. These are: a nonvisual object onto
  Screen, a container into its own descendant, and anything the target's `Accepts` rejects.
- Group headings can't be dragged.

## 6. Tests

- **Headless:**
  - collapsing hides descendants and shows the count;
  - the keys move and toggle as specified;
  - selecting a hidden object reveals it;
  - search ignores and then restores the collapsed state;
  - the state round-trips through the settings file and is per world.
- **UI Automation** (`scripts/uia-check-explorer.ps1`): collapse and expand a panel in the real app
  through its UIA patterns, then check the rows that are shown.
