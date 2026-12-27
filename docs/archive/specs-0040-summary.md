# Specs 36 to 40: done

This file ends the scheduled runs. Everything below was built unattended, in small commits, each group pushed and
waited on until the CI build was green. The details of each step are in `docs/autopilot-log.md`; the task table of the
last spec is in `docs/archive/spec-0040-00-leftovers.md`.

## What was built

- **Spec 36, scripted containers**, **Spec 37, the spreadsheet** (grid, formulas, in the world, xlsx) and **Spec 39, the
  explorer sections** were finished earlier (see their summaries in `docs/archive/`).
- **Spec 40, leftovers**, in groups:
  - **A. Tests.** The flaky shared-folder tests now use their own scratch folders, with a guard test.
  - **B. The spreadsheet in the world.** A `Sheets` global in scripts and behaviors; a `Changed` event on a sheet
    (batched, with sheet, range, who and how many); `{sheet:Book!Name}` bindings through a new binding-source hook in
    Core; a `spreadsheet.range` data source that charts and grids read; "Insert chart from selection"; the CSV
    import dialog and conversion to and from table documents; `samples/spreadsheet.oworld.json`.
  - **C. The spreadsheet in the app.** Formula point mode with Shift+arrow, dialogs (Paste special, column width and
    row height, Format cells, multi-column Sort, delete-sheet confirmation), defined names that follow inserted and
    deleted rows and columns, light and dark grid colours, selection and scroll kept per sheet, a timer that keeps
    scrolling while a drag is held past the edge, xlsx borders, Import… and Export… in the Data menu with a report
    dialog, and a write through a temporary name.
  - **D. Explorer.** `explorerTabs` in extension manifests (and a test that no registered type lands in Other by
    accident), Collapse all and Expand all per tab (also from a right-click on a tab), open groups in crowded tabs
    remembered per world, an icons-only tab strip when the explorer is short, and a 5,000-object test.
  - **E. Charts.** New kinds `scatter`, `bubble`, `histogram`, `gauge` and `stat` (drawn by hand, no new package),
    `showValues` on column and bar charts, and `samples/charts.oworld.json` with one chart of each of 12 kinds.
  - **F. Menus.** An extension command API (`WithCommand`) for the right-click menu of an object, used by the chart
    ("Show as column, bar, line, pie, scatter, stat"); a drop highlight on the ribbon while a tool is dragged over it.
  - **G. State, documents, forms.** Key completion for `{state:Object.key}` in the Bind… dialog (a state table as a
    source already worked and is now tested); table documents can import CSV, copy and paste ranges (tab separated,
    all or nothing), rename and reorder columns and freeze the first column; forms have a Fields… editor, a
    `Validate` event answered through a new `invalid` property, and Escape to reset.
  - **H.** The explorer UI Automation walk was re-run and repaired.

## Deferred, and why

- **40.10:** "Spreadsheet from file…" in the shell's Add menu (importing into an existing spreadsheet covers it); checked-in
  binary xlsx test files (the rejects — a `../` entry, a compression bomb, a macro file — are tested with files built in
  memory instead). Streaming reads were not needed: a 250,000-cell round trip is fine.
- **40.11 (optional):** `.fods` export and import.
- **40.15:** the Tools panel shortcuts per chart kind, and the chart right-click actions Copy as image and Clear selection.
- **40.16:** browser Back, Forward and Reload, behavior Run now, chart Copy as image, spreadsheet Insert chart and Export
  as commands. A command only gets the object's handle (as a script would) and these need the live view. Commands are not
  yet listed in the help or the completion.
- **40.19:** the table document's CSV import has no preview dialog (the Spreadsheet's dialog lives in the extension,
  which the Desktop can't use); there is no cell selection in that grid, so range copy is a method and the Export CSV
  button.
- **40.20:** the prompt when closing a form with unsaved changes. (Switching rows with unsaved changes already refuses
  with a message.)
- **40.21:** new real-app UI Automation walks for Specs 33, 34, 35 and 37 were not written; only the explorer walk was
  run and repaired.
- The scatter, bubble, histogram, gauge and stat charts don't raise `PointSelected`.

## Deviations from the spec

- Gauge bands are one or two thresholds (green, amber, red), not arbitrary coloured ranges.
- The answer to a form's `Validate` is a property the behavior sets (`invalid`), not a return value, so Submit uses the
  answer to the values it saw last.
- `ObjectTypeDefinition.ExplorerTab` is now settable (it was init-only) so the catalog can apply the manifest's tab.
- Expanded groups in crowded explorer tabs are stored as `open:group:…` entries beside the collapsed keys, so the
  storage format didn't change.
- Where a spec left a detail open the simplest choice was taken and written in the log.

## Observed, not fixed

- The explorer rebuilds on every structural change, so creating 5,000 objects one at a time takes about 20 seconds
  (quadratic); one rebuild after a bulk load is quick. Coalescing the rebuilds would fix it.

## What to check by hand

Everything here was tested against fakes or headless (the headless renderer keeps no pixels), so the real window needs a look:

- **Spreadsheet:** Paste special (Ctrl+Alt+V), Column width…, Row height…, Format cells (Ctrl+1), the Sort dialog, deleting a
  sheet that has data; typing a formula and pointing with the mouse and Shift+arrows (reference colours); dark theme grid
  colours; dragging a selection past the edge (it should keep scrolling); selection remembered when switching sheets;
  names after inserting and deleting rows and columns.
- **Files:** Data ▸ Import… with a real xlsx, csv and tsv file through the file picker (add sheets and replace; the
  report and its Copy button); Export workbook and Export this sheet, opened in a real spreadsheet program; borders
  surviving the round trip.
- **Charts:** every new kind drawing (scatter, bubble sizes, histogram bars and edge labels, the gauge arc and its colour
  bands, the stat number and trend) in light and dark; `showValues` labels; "Show as…" in the right-click menu;
  `samples/charts.oworld.json` opened as a whole.
- **Explorer:** Collapse all and Expand all on each tab; right-click on a tab button; the icons-only strip when the
  window is short; open groups remembered after restarting.
- **Documents and forms:** Import CSV in a table document (file picker), pasting a range from a spreadsheet with Ctrl+V into a
  cell, renaming and moving a column from its right-click menu, the frozen first column lining up with the rows; the
  Fields… dialog; a Validate behavior refusing Submit; Escape in a form.
- **Ribbon:** the accent frame while dragging a tool over it.
- **Never tested against the real thing:** nothing in this spec talks to a network service. The spreadsheet, charts,
  documents and forms are all local.
