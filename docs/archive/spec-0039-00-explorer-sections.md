# Spec 39: Explorer sections, vertical tabs and type groups

**Status:** agreed 2026-12-19. Builds on Spec 27 (tabs, compact rows) and Spec 29 (state, where the tab is remembered).
**Idea:** the explorer's tabs were Objects, Queries and Other, and Other was whatever didn't match. Replace them with tabs that say what they hold, put the tabs in a vertical strip down the side (more room for the tree), and group each tab's objects by type under tree nodes so a crowded world stays searchable by eye.

| Task | State |
|---|---|
| 39.1 A type says which tab it belongs to | Done: `ObjectTypeDefinition.ExplorerTab`; built-in types by `ExplorerTabs.BuiltIn`; no manifest key, and no test that fails for an unmapped type (an unmapped type is Other) |
| 39.2 The new tabs and moving objects into them | Done |
| 39.3 The vertical tab strip | Done; the rotation is checked by eye only (needs your hand check); no icons-only mode when short, the strip scrolls |
| 39.4 Type groups inside each tab | Done; no per-tab Collapse all/Expand all (the header buttons act on everything); expanded groups of crowded tabs are not remembered between runs |
| 39.5 Search, remembered state, help, checks | Partly: search counts and tests done; no 5,000-object test; no UI Automation walk (an app was already running) |

## 1. The tabs (39.1, 39.2)

| Tab | Holds |
|---|---|
| **Objects** | The visual objects on the desktop, as today. Shown as the tree of containers, **not** grouped by type (the tree is the structure). |
| **Data** | Connections, queries and other data sources. What Queries held. |
| **Documents** | Document and Spreadsheet objects (Specs 34, 37), and any later content type. |
| **Logic** | The world's code files, behaviors, timers and schedules, watchers, and alert lists and rules. |
| **Apps** | Mini-apps (Spec 12) and message-bus objects. |
| **Other** | Anything that doesn't fit. **Hidden while empty**, so most worlds don't see it. |

- **A type says its own tab.** Today the explorer guesses from the ribbon group (`RibbonGroups.For`) and falls back to Other. Instead a type definition has an `explorerTab`
  value (`data`, `documents`, `logic`, `apps`, or none for Other); extensions set it on their own types in their manifest or registration. A type with no value, or an unknown one, is
  Other. The Tools panel's category (Spec 28) is a separate thing and doesn't decide the tab.
- Every built-in type gets a value (a table in `docs/architecture.md`), and a test fails when a registered type has none and isn't meant to be in Other, so a new type can't be forgotten.
- Code files are shown in Logic. Selecting one opens it in the script editor as today.
- An object lives in one tab. (A table document used as a data source stays under Documents; the data source *using* it is what Data shows.)
- Selecting an object on the canvas switches to its tab; a new object lands in its tab and that tab is shown (as Spec 27 does).
- The old `Queries` tab value saved in settings or state is read as **Data**; `Other` stays Other; an unknown value becomes Objects.

## 2. The vertical tab strip (39.3)

- The strip is a column along the **left edge of the explorer**, not a row across the top. The tree takes the rest of the width and the full height (the space the tab row used).
- The buttons are **truly vertical**: each is a tall, narrow button with its **label rotated 90°** (reading bottom to top, as the tabs of a notebook or an IDE's tool windows do), plus a small icon
  above the text. They are **not** ordinary horizontal buttons stacked in a column.
  - Narrow strip: about 28 px wide, comfortable at 100% scale and not clipped at 150%.
  - Each button shows the tab's **count** in a small badge at the top (hidden when 0; Other is hidden while empty).
  - The selected tab has a clear mark (an accent bar on the side next to the tree, and the filled background), and a hover and keyboard-focus state.
  - A button's height follows its text, so five tabs fit in a short explorer; when the panel is too short to show them all, the strip scrolls, or shows icons only with the names as tooltips.
- The strip is part of the explorer, so it follows the explorer when it swaps places with the Tools panel (Spec 28) and keeps working in both docking sides (the strip stays next to the tree, on the side away from the window edge).
- **Accessible:** every button is a real button with its plain-text name (`Documents`, not rotated glyphs) for UI Automation and screen readers, and the keyboard works:
  `Ctrl+Alt+1` … `Ctrl+Alt+6` choose the tab, Up and Down move between tab buttons when the strip has focus, Enter or Space selects.
- Drag between tabs and custom tabs are still not included (Spec 27).

## 3. Type groups inside a tab (39.4)

Inside **Data**, **Documents**, **Logic**, **Apps** and **Other**, objects are grouped under a tree node per type, so a world with many objects is browsable by kind:

```
Documents
 ▾ Spreadsheets (3)
     Budget
     Plan
     Roster
 ▾ Documents (5)
     Notes
     …
```

- A group node is named by the type's display name (plural), shows its object count, and is a plain expand and collapse node (no selection of its own, no menu except *Collapse all* and *Expand all* for the tab).
  Groups are sorted by name, and objects under a group by name. Objects nested inside another object (a table in a connection, say) stay under their parent as today.
- A group with one object is still shown as a group (so the layout doesn't jump when a second is added), unless the tab has only one type, in which case the group node is skipped and the objects are shown directly.
- **Objects** is not grouped by type; its tree is the structure of the world.
- Expand and collapse state per group is remembered per world with the other explorer memory (Spec 32 moved that into state). New groups start expanded when the tab has fewer than 30 objects, collapsed
  otherwise, so a crowded tab opens tidy.
- Dragging, rename, delete, the object menu (Spec 30) and multi-select work on objects under a group as before.
- A group's header row is as compact as the rest (Spec 27 density).

## 4. Search, memory, help, checks (39.5)

- **Search** still filters the tab you're on and tells you the match counts in the other tabs (now as the badge beside each button, with the matches highlighted). While searching, groups with no matches
  are hidden and the rest are expanded. The count badge during a search shows matches; otherwise it shows the total.
- **Remembered:** the selected tab, scroll, expanded nodes and groups are saved per world as now (Spec 27/32).
- **Help:** the explorer topic is rewritten (new tabs, the vertical strip, groups, the keyboard), and extension authors get a topic on `explorerTab`.
- **Checks:**
  - tests: every built-in type has a tab and lands there; an extension type's `explorerTab` is honored; an unset one is Other; Other is hidden when empty and appears when an object lands in it; the old `Queries`
    value loads as Data; grouping counts and sort; a one-type tab skips the group node; search results per tab and hidden empty groups; selecting on the canvas switches tab; remembered state round-trips.
  - Existing explorer tests (rename, drag to reorder, delete, select, search, density) pass against the new tree, changed only where the tree's shape changed.
  - The tab strip is tested by raised events and its automation names; the **rotated text** is the one thing that doesn't render headless, so a UI Automation walk checks that each tab button exists, is named,
    can be invoked, and that the selected one changes; the visual check of the rotation and spacing is listed for the user's hand check.
  - 5,000 objects in a tab build and scroll without the explorer freezing (no time limit tighter than the CI rule in the autopilot prompt).

## 5. Not included

User-defined tabs, reordering or hiding tabs, an object in two tabs, dragging objects between tabs, per-group colours, and showing groups in the Objects tab.
