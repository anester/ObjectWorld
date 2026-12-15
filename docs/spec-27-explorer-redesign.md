# Spec 27: Explorer redesign

**Status:** agreed 2026-12-15.
**Idea:** a compact explorer with tabs, so more fits on screen.

| Task | State |
|---|---|
| 27.1 Tabs: Objects, Queries, Other | Not started |
| 27.2 Compact rows | Not started |
| 27.3 Remember the tab, scroll and expanded nodes | Not started |

## 1. Tabs

- **Objects:** the visual tree (windows, panels, controls, by z-order), as today.
- **Queries:** the nonvisual data sources, with their connections grouped above them.
- **Other:** every other nonvisual object.
- The tab strip sits at the top of the explorer. Each tab shows a count.
- Search filters the tab you are on, and shows how many matches are in the other tabs.
- Selecting an object on the canvas switches to the tab that holds it.
- A new object lands in the tab where it belongs, and that tab is shown.

## 2. Compact rows

- Row height drops from today's to about 20 px, with 2 px between rows. Indent per level is 12 px.
- One line per object: icon, name, type in a dimmer colour on the same line (not a second line).
- Group headers (Connections, Queries, Other) go away; the tabs replace them.
- Status colour stays as a dot on the icon.
- A density setting in Settings: Compact (default) and Comfortable (today's rows).

## 3. Remembered

Selected tab, expanded nodes and scroll position survive a restart, per world (kept with Spec 29 once it exists, in settings until then).

## 4. Not included

Drag between tabs, custom tabs, and tree changes inside the Objects tab beyond row size.

## 5. Checks

- A world of 500 objects scrolls without delay.
- Existing explorer tests (rename, drag to reorder, delete, select) pass against the tabbed tree.
- UI Automation walk: switch tabs, search, select on canvas, create an object.
