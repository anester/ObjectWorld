# Spec 40: Finishing what earlier specs left out

**Status:** agreed 2026-12-20. Collects the parts that Specs 28 to 39 deferred or built in a smaller form, plus one flaky test, so autopilot can finish them in order.
**Idea:** no new features. Each task below names the spec that left it out and what is missing. Do the groups in order; inside a group, in order. A task that turns out to need a design decision the spec doesn't make takes the simplest choice and says so in the log.

How to read the table: **Where** is the spec the gap came from (the status tables are in `docs/archive/` and for Spec 38 and 40 in `docs/`).
Some Spec 37 grid items said "comes with part 01" or "with 37.0.x"; **check the code first**, and if it is already there, mark the task Done with a test and move on.

| Task | State |
|---|---|
| **A. Tests and tooling** | |
| 40.1 The flaky shared-folder test, and the same pattern elsewhere | Done |
| **B. The spreadsheet in the world (Spec 37.2)** | |
| 40.2 `Sheets` global and the `Changed` event | Done |
| 40.3 `{sheet:…}` bindings, a binding hook in Core, and range data sources | Done |
| 40.4 Charts from a range | Done |
| 40.5 CSV import dialog, table-document conversion | Done |
| 40.6 Sample world, and a Spreadsheet kind in the document workspace sample | Done |
| **C. The spreadsheet in the app (Specs 37.0, 37.3)** | |
| 40.7 Formula editing: point mode, reference colours, F4, syntax check | Done |
| 40.8 Dialogs: Paste Special, Width/Height, Format cells, multi-column sort, delete-sheet confirm | Done |
| 40.9 Smaller grid items: names on insert/delete, theme colours, selection per sheet | Done |
| 40.10 xlsx in the view: Import and Export menu, report dialog, borders, temp-file write, checked-in sample files | Done (see log: Add menu entry and checked-in files deferred) |
| 40.11 fods export and import (optional) | Skipped (optional) |
| **D. Explorer (Spec 39)** | |
| 40.12 `explorerTab` in extension manifests, a test for unmapped types | Done |
| 40.13 Collapse/Expand all per tab, remember expanded groups, icons-only when short, 5,000-object test | Done |
| **E. Charts (Spec 31)** | |
| 40.14 Scatter and bubble, histogram, gauge and stat | Done |
| 40.15 Chart sample world, Tools panel shortcuts per kind, `showValues` | Partly done: sample and showValues; Tools panel shortcuts and the chart right-click actions are with 40.16 |
| **F. Menus (Specs 30, 33)** | |
| 40.16 An extension command API, then the menu actions that need it | Partly done: the command API and the chart kind commands; browser, Run now, Copy as image and spreadsheet commands need more than a handle can do and are deferred |
| 40.17 Tools panel row menu (Create here), drag highlight on ribbon sections | Done: "Create here" already existed (and is tested); the ribbon now shows an accent frame while a tool is dragged over it (hand check) |
| **G. State, documents, forms (Specs 29, 32, 34, 35)** | |
| 40.18 State: key completion in Bind…, a state table as a grid or chart `source` | Done |
| 40.19 Table documents: import dialog, cell copy and paste, column rename and reorder, freeze | Done (the import has no preview dialog; see log) |
| 40.20 Forms: a Fields… editor, a Validate event, Escape to reset, an unsaved-changes prompt | Done (the close-form prompt is deferred) |
| **H. Checks** | |
| 40.21 UI Automation walks for Specs 33 to 35, 37 and 39 | Partly done: the explorer walk was re-run and repaired; no new walks for 33, 34, 35 and 37 (see docs/SPECS-DONE.md) |

## A. Tests and tooling

**40.1 The flaky test.** On 2026-12-19 one CI run failed with `DirectoryNotFoundException` in `DocumentTests.Imports_AreUntrusted_UntilTrustedOnce_WhichIsRemembered`
(it wrote `…\Temp\objectworld-tests\library\<id>.oworld.json`); the next run passed unchanged. The likely cause is a test sharing a folder that another test deletes.
- Find why the folder was gone (what in the suite deletes `objectworld-tests\library` or its parent), and give that test its **own unique folder** like the other tests
  (`Path.Combine(Path.GetTempPath(), "objectworld-tests", "<area>", Guid.NewGuid().ToString("N"))`).
- Search every test for the same pattern (a fixed, shared folder under `%TEMP%`, a cleanup that deletes a parent folder, a static path) and fix each.
- Add a test (or a small analyzer check in the tests project) that fails if a test uses a fixed folder name under the shared test folder, so it can't come back.
- Run the Desktop tests 5 times in a row, and once with `CI=true` on two cores, all green.
- A build-failure log can now be read (`scripts/wait-for-build.ps1` prints it). Use it if a build fails while working on anything below.

## B. The spreadsheet in the world (Spec 37 part 02)

Read `docs/archive/spec-0037-02-spreadsheet-in-the-world.md` and the log lines for 37.2; the design is there.

- **40.2** The `Sheets` script global (`Sheets["Budget"]`) beside `Docs`, and the `Changed` event on the Spreadsheet object (sheet, range, `user` or `script`, batched
  to one per 100 ms, no re-entry, a 20-round loop stop). Keep `World.Find<SpreadsheetObject>` working.
- **40.3** The binding hook that 37.2.2 was waiting for, in Core: a binding source type that extensions can register, so `{sheet:Name!Sheet1!B2}` and `{sheet:Name!Total}`
  work (read-only, like `{doc:…}` and `{state:…}`). Then the Spreadsheet data source (a range, header row or not, typed columns, updates as cells change), and the object itself
  as a data source of the first sheet's used range. A binding to a deleted sheet shows `#REF!` and recovers. Tests, and an apps-can't-reach-it test (island rule).
- **40.4** Charts read a spreadsheet range as a source (the Charts extension), and "Insert chart from selection" in the cell menu makes a chart bound to the selection.
- **40.5** The CSV/tab import dialog (separator, header row, quote, text columns, a 50-row preview, encoding) and "Make a table document from this range" / "Fill from a table document".
- **40.6** `samples/spreadsheet.oworld.json` (made-up budget: two sheets, formulas, formats, a name, a chart bound to a range, a button that adds generated rows) with a generator test like
  the other samples; and a Spreadsheet kind in the document workspace sample's New list.

## C. The spreadsheet in the app (Spec 37 parts 00 and 03)

- **40.7** While a formula is being edited: clicking or arrowing to a cell inserts its address (point mode), dragging inserts a range, referenced cells are outlined in matching colours,
  F4 cycles `A1 → $A$1 → A$1 → $A1`, and an invalid formula is refused with the position and stays in edit mode. (Part 01's parser exists now. Check what is done.)
- **40.8** Real dialogs where the first version took a shortcut: Paste Special (values, formulas, formats, transpose; Ctrl+Alt+V), Column Width and Row Height, Format cells
  (number, font, fill, border, alignment in one place; the toolbar stays), a multi-column sort dialog replacing the `B, C desc` box, and a confirmation dialog when deleting a sheet that has data.
- **40.9** Defined names follow insert and delete of rows and columns; default cell colours come from the app theme (light and dark); each sheet remembers its selection when you switch back.
  Drag-scroll while selecting past the edge repeats on a timer.
- **40.10** In the Spreadsheet view's File menu: Import… (xlsx, csv, tsv) adding sheets or replacing, Export… (whole workbook or the current sheet), "Spreadsheet from file…" in the Add menu, and the
  import report dialog (what was imported, kept as plain values, skipped, with counts and a Copy button). Also: borders in xlsx (read and write), the file written to a temporary name and moved over the target,
  and a few small hand-made xlsx files checked in under the tests (each a few KB of made-up data, with the rejects: a `../` entry, a very compressed entry, a macro file).
  Streaming reads and writes are done only if a 250,000-cell test shows memory is a problem; otherwise leave them.
- **40.11 (optional, last in this group)** `.fods` export and import for cells, values, formulas, number formats and sheet names, under the same safety rules (no DTD, no external entities).

## D. Explorer (Spec 39)

- **40.12** `explorerTab` as a key in the extension manifest (data, documents, logic, apps), read for the extension's own types; a test that fails for any registered type with no tab that isn't deliberately Other.
- **40.13** Collapse all and Expand all for the current tab (a menu on the tab's strip and the header buttons act on the tab, not on everything), remembering expanded groups per world between runs
  (also for crowded tabs), an icons-only strip when the explorer is too short (names as tooltips, still real named buttons), and the 5,000-object test.

## E. Charts (Spec 31)

- **40.14** Chart kinds `scatter` (x and y columns), `bubble` (a size column), `histogram` (bins), `gauge` (value, min, max, bands) and `stat` (one big value with a label and optional trend), drawn by hand in `ChartPlot` like the others
  (no new package). Tests of the model (bins, scales, clipping) and a render that must not throw. Nothing renders headless, so the user's hand check is listed in the summary.
- **40.15** `samples/charts.oworld.json` with one of each kind from made-up data; Tools panel shortcuts per kind; the `showValues` property; the chart right-click actions (Copy as image, Change kind, Clear selection).

## F. Menus (Specs 30 and 33)

- **40.16** The extension command API deferred by 30.4: an extension registers commands for its types (id, label, icon, when it applies, what it does), shown in the object menu after the built-in ones, and found by the help and
  the completion. Then use it for what was waiting: browser Back, Forward and Reload; behavior Run now; chart Copy as image and Clear selection; spreadsheet commands (Insert chart, Export…).
  A command can't do more than a script can; it runs through the same handles.
- **40.17** The Tools panel row's menu gets "Create here" (adds the tool at the selected container or the canvas); dropping a tool on a ribbon section highlights the target while dragging. (The real drag needs the user's hand check.)

## G. State, documents and forms (Specs 29, 32, 34, 35)

- **40.18** The Bind… dialog completes `state:` keys from the world's state; a state table can be a grid's or chart's `source` (read-only, as the bindings are).
  Writable state bindings are **not** in this spec (bindings are one-way by design; that is a larger decision).
- **40.19** Table documents: a CSV import dialog (reusing 40.5's), copy and paste of cells and ranges (tab-separated), rename and reorder columns, and freeze the first column.
- **40.20** Forms: a Fields… editor (add, remove, reorder fields, type, label, required, choices, a default) replacing hand-written JSON, a `Validate` event (answered with a message or none), Escape resets the form, and a prompt
  when closing a form or switching rows with unsaved changes.

## H. Checks

**40.21** Real-app UI Automation walks for the specs that never had one (no walk was possible while an app was running, so the first thing to do is check whether the user's published copy is the only one running and carry on if so):
- 33: add a ribbon section, drop a tool in it, right-click the canvas.
- 34 and 35: open a document in the editor, edit a table cell, fill a form and submit.
- 37: type into cells, move with arrows, sheet tabs, find, an xlsx round trip.
- 39: invoke each tab button, change tabs, expand a group.
Each walk is a script under `scripts/` that starts the app under `%TEMP%` as the prompt's safety rules say, uses only UI Automation, and stops the process it started. A step that can't be done through
UI Automation (the rotated labels, the grid's drawing) is listed in `docs/SPECS-DONE.md` for the user's hand check.

## Order, limits, and what a finished run looks like

- Groups A to H in order. After each group: commit, push, wait for a green build (the usual rule), then go on.
- A task that is much bigger than its description (40.3 and 40.16 are the likeliest) can be split by writing the split in the log and doing the first part; never leave a half-built feature on `master`
  (everything committed builds, tests green, and anything unfinished is not reachable from the UI).
- The finished summary lists every task Deferred with the reason, everything only checked against fakes, and every visual change for a hand check.

## Not included

Writable state bindings, App-scoped state with tables, raw SQL on state, `.ods`, per-tab custom tabs, Spec 38's storage change, and the Spec 21 bash scripts (not agreed).
