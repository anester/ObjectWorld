# Specs 27 to 31: done

All five specs are built, pushed and their builds were green on GitHub (Spec 27 f0e346a, 28 e2c203b, 29 bc7448f, 30 and 31 a959738). Every task is `Done` or `Deferred` with a reason in its spec's table. Spec 21 (bash scripts) was not agreed and was not built.

## What was built

- **27 Explorer redesign**: Objects / Queries / Other tabs, compact rows with a comfortable-rows option, tab, scroll and expanded state remembered per world (in settings).
- **28 Tools and ribbon**: a Tools panel (tree of every creatable type, search, drag onto the canvas), a configurable single-row ribbon (tools, category dropdowns, separators, saved in settings), Mode / Arrange / App library moved into menus, Ctrl+1 / 2 / 3 for Explorer / Tools / Inspector.
- **29 State**: a per-world SQLite database in the library's `state` folder, the `State` script global (keys per object, shared, tables with parameterized queries), size caps (50 MB, 1 MB per value), copy on Duplicate, removal on Delete forever, World menu: World state… (size, tables, Clear all), Export state…, Import state…. Apps cannot reach state (island rule, tested).
- **30 Right-click menus**: one shared `ObjectMenu` (actions, then Select / Rename / Duplicate / Delete / order / Copy name) shown on the canvas in design mode and in the Explorer; Click, Check / Uncheck / Toggle, Set text / Clear / Copy text, Set value, and window Restore / Minimize / Maximize / Close; window title-bar buttons and title-bar menu work in every mode.
- **31 More charts**: `area`, `stackedColumn`, `stackedBar`, `stackedArea`, `pie`, `donut` kinds in the existing chart, drawn directly (no new package); slices after the 11th fold into Other; negative or all-zero pies say so on the chart.

## Deferred (all listed in the spec tables)

- 29: bindings `state:<object>.<key>`; a state table as a grid/chart `source`; 29.4 remembered UI state moved into the state database (optional; settings still work); per-table Clear, Open folder, and "Export with state" in the world export dialog.
- 30: extension commands (30.4, needs an extension command API); actions for dropdown, chart, grid, browser, timer; Tools panel row menu; the canvas menu in interact mode; a Properties item; labelling events as caused by "menu".
- 31: scatter, bubble, histogram, gauge, stat and their properties; Tools panel shortcut per chart kind; a charts sample world; chart right-click actions (Copy as image, Change kind); image-comparison tests.
- 28: dragging an item off the ribbon to remove it (use the context menu).

## Deviations from the specs

- The State "page" is a confirm dialog (size, keys, table rows, Clear all), not a settings page.
- Specs 30 and 31 were pushed together in one push, each committed separately.

## What to check by hand

Anything only tested against fakes or headless, and every visual change:

- Spec 27/28: drag and drop of tools onto the canvas and the ribbon, and reordering ribbon items (only unit tested); the Tools tree order (Files comes after Queries); compact vs comfortable rows.
- Spec 29: the World menu items World state…, Export state…, Import state… with real file pickers; Duplicate and Delete forever with a world that has state.
- Spec 30: right-click menus in the real app (design mode canvas, Explorer, window title bar); the title-bar buttons in design mode; Click on a button with a behavior, Toggle on a check box.
- Spec 31: how each new chart kind actually looks (colours, slice percentages, stacked negatives, area fill); hover tooltips on slices. Headless tests do not render, so the drawing has no automated check beyond not failing.
- The UI Automation scripts for Specs 27 and 28 passed against my own instance; none was written for Specs 29 to 31.
