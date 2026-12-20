# Specs 36, 37 and 39: done

## Built
- **Spec 36, scripted containers:** `World.Create(..., parent)`, `MoveTo`, `World.Clone` with children and behaviors; the document workspace sample rebuilt without its pool of windows; help, completion and checks.
- **Spec 37, spreadsheet extension** (`extensions/ObjectWorld.Extensions.Spreadsheet`): workbook storage and a self-drawn grid (selection, editing, clipboard, fill, undo, rows/columns, sheets, formatting, sort, find); formula language with 58 functions and a dependency-ordered engine; script handles (`SpreadsheetObject`, sheets, ranges), CSV in and out; xlsx reader and writer with safety limits (`System.IO.Compression` and `System.Xml` only).
- **Spec 39, explorer sections:** types name their tab (`ExplorerTab`), tabs Objects, Data, Documents, Logic, Apps, Other (hidden while empty), a vertical strip with rotated labels, type groups inside tabs, search counts.

## Deferred
- Spec 37.2: `{sheet:...}` bindings, data sources and charts from a range, `Sheets` global and `Changed` event, CSV import dialog, table-document conversion, sample world, Document workspace kind.
- Spec 37.3: menu and dialogs for xlsx in the view, fods (optional), borders in xlsx, checked-in sample files, streaming.
- Spec 39: per-tab Collapse/Expand all, remembering expanded groups, icons-only mode, 5,000-object test.

## Deviations (simplest choice taken)
See `docs/autopilot-log.md` per step: e.g. no Width/Height dialogs, multi-column sort as a text box, synchronous recalculation, Ctrl+Alt+V pastes values.

## Check by hand
- The grid's drawing, toolbar, tabs, find panel and the explorer's rotated tab labels (nothing renders headless; the rotation is checked by eye only).
- Open an exported xlsx in Excel or LibreOffice, and import one.
- Spec 39 was not walked through UI Automation (an app was already running).
- Everything tested only against fakes.
