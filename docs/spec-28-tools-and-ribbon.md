# Spec 28: Tools panel and configurable ribbon

**Status:** agreed 2026-12-15. Follows Spec 27 (same left dock).
**Idea:** one place with every tool, and a ribbon you build yourself.

| Task | State |
|---|---|
| 28.1 Tools panel with a categorized tree | Not started |
| 28.2 Swap places with the explorer | Not started |
| 28.3 Configurable ribbon (drag from the tree) | Not started |
| 28.4 World, Mode, Edit and Tools move to the menu | Not started |
| 28.5 Default layout, reset, help | Not started |

## 1. Tools panel

- A tree of every creatable type, by category: Controls, Time & logic, Data views, Connections, Queries, Files, then extension categories, then Other. Same grouping rule as the ribbon today (`RibbonGroups.For`).
- A search box on top. Double click, or Enter, creates the object where the ribbon's commands do.
- Each row has the type's icon and name, and its description as a tooltip.
- Compact rows, the same as Spec 27.

## 2. Swapping with the explorer

- The left dock shows the Explorer or the Tools panel, never both. A switch at the top of the dock (Explorer | Tools) changes it, and so does `Ctrl+D1` (Explorer) and `Ctrl+D2` (Tools).
- The choice is remembered.
- Dragging a tool from the panel onto the canvas creates it where it is dropped.

## 3. Configurable ribbon

- The ribbon holds what you put on it: single tools, whole categories (shown as a dropdown, as today), and separators.
- Drag a tool or category from the Tools panel onto the ribbon to add it. Drag within the ribbon to reorder. Drag off, or use the context menu, to remove.
- Right-click the ribbon: Reset to default, Show labels or icons only.
- The layout is saved in settings, not in the world. (Per-world ribbons are not included.)
- A tool that no longer exists (extension turned off) is hidden and comes back when it returns; it isn't dropped from the saved layout.

## 4. The menu

- **World**, **Mode** and **Edit** commands become menus; their commands, shortcuts and enabled rules are unchanged.
- **Tools** (arrange, panels and the rest of what is in that ribbon group) becomes a menu.
- These groups are no longer on the ribbon, and can't be added back.

## 5. Default layout

Controls, Time & logic, Data views, Connections, Queries, then the extension categories, in the order they have today. Existing users get this the first time it runs.

## 6. Not included

Per-world ribbons, user-made groups with their own icon, ribbon import/export.

## 7. Checks

- Ribbon edits survive a restart; Reset restores the default.
- Every command that was on the old ribbon is reachable from the menu or the tools tree.
- Keyboard: tools tree is fully reachable and creates with Enter.
- UI Automation walk: swap panels, drag a category to the ribbon, remove it, reset.
