# Spec 37, part 2: Spreadsheet extension, in the world

**Status:** agreed 2026-12-19. Part of [Spec 37](spec-0037-00-spreadsheet-grid.md). Needs part 0 and 1.
**Idea:** a spreadsheet is a part of the world like a document: scripts read and write it, bindings show it, and charts and grids use it as data.

| Task | State |
|---|---|
| 37.2.1 Scripting: `Sheets`, cells, ranges, events | Partly: handle with sheets, cells, ranges, values, fill, clear, format; no `Sheets` global (use `World.Find<SpreadsheetObject>`), no `Changed` event |
| 37.2.2 Bindings and data sources | Deferred (needs a binding hook in Core) |
| 37.2.3 Import and export: CSV, tab-separated, table documents | Partly: CSV and tab in and out for scripts (`CsvFormat`, `ImportCsv`, `ExportCsv`); no dialog, no table-document conversion |
| 37.2.4 Charts from a range | Deferred (depends on 37.2.2) |
| 37.2.5 Sample world, help, checks | Partly: help topic and tests; no sample world |

## 1. Scripting (37.2.1)

A script global **`Sheets`** (like `Docs`, Spec 34), and the `Spreadsheet` handle:

```csharp
var s = Sheets["Budget"];                 // the Spreadsheet object by name
s.Sheet("Q1").Get("B2");                  // a value: double, string, bool, DateTime or an error text
s.Sheet("Q1").Set("B2", 42);              // a value or "=SUM(B3:B9)"
var r = s.Sheet("Q1").Range("A1:C10");    // a range
r.Values;                                 // object[,] of values
r.Values = grid;                          // object[,]; bigger than the limits is refused
r.Clear(); r.Fill(0); r.Format = "0.00";
s.Sheet("Q1").UsedRange;                  // "A1:C10"
s.AddSheet("Q2");  s.RemoveSheet("Q2");
```

- Writes from scripts are validated like typing (limits, formulas that don't parse throw with the position), are one undo step each,
  and recalculate dependents. A script writing many cells at once should use a range, which is one recalculation.
- Event **`Changed`** on the Spreadsheet object, with the sheet, the range and who changed it (`user` or `script`), batched to at most
  one event every 100 ms. A script that writes inside its own `Changed` doesn't re-enter; the second round of events is sent
  after the script finishes, and a loop of more than 20 rounds stops with a message in the log.
- Scripts can't reach another world's workbook, and apps (Spec 12) can't reach any of this (the island rule).

## 2. Bindings and data sources (37.2.2)

- **`{sheet:Name!Sheet1!B2}`** in a binding shows a cell's displayed text and updates when it changes; **`{sheet:Name!Total}`** reads a defined name.
  Read-only, like `{doc:…}`. A range in a text binding isn't allowed; use a data source.
- **Spreadsheet data source** (as Spec 34's table data source): a range, the first row as the header or not, a header row number.
  Columns are typed by what the cells hold. The grid control, lists and charts can use it, and it updates as the cells change.
- The Spreadsheet object itself is a data source of its used range on the first sheet, for the simple case.
- Recalculating a cell that others bind to refreshes them without a loop (a binding can't write back into the sheet it reads).

## 3. Import and export (37.2.3)

- **CSV and tab-separated, in and out,** with an import dialog (separator, header row, quote character, which columns are text, a preview of
  the first 50 rows, encoding UTF-8 with or without a BOM). Imported numbers and dates follow the dialog, not the computer's region.
  Export writes the displayed text or the raw values (a choice), one sheet or the used range.
- **To and from a Spec 34 table document:** "Make a table document from this range" (types are guessed from the cells, a header row is
  used for names) and "Fill from a table document". Formulas become their values.
- Paste from Excel works through the clipboard (part 0 §6). `.xlsx` is part 03.

## 4. Charts from a range (37.2.4)

The Charts extension (Spec 31) reads a spreadsheet range as a data source (§2). A chart's property page offers the spreadsheet source as
one of the choices, and **Insert chart from selection** in the cell menu creates a chart next to the view, bound to the selected range.
Charts live in the world, not inside the sheet, so they're not moved by inserting rows (the range reference follows as in part 1 §5).

## 5. Sample, help, checks (37.2.5)

- **Sample `samples/spreadsheet.oworld.json`:** a made-up budget with two sheets, formulas, formats, a name, a chart bound to a range, and a
  script that adds a row of generated numbers when a button is clicked. (No real data or names.)
- **Document workspace** (Spec 36's sample) gets a "Spreadsheet" kind in its New list that makes a spreadsheet and a window with a view, to
  show that windows made from a template can hold a spreadsheet as well as a document.
- **Help:** a topic for the object, the view, the keyboard table (part 0 §4), the formula language and function list (part 1), the limits,
  and scripting; help search finds them; the script editor completes `Sheets`, the handle members and the function names.
- **Checks:** every script member has a test, a script change updates a bound cell, a binding to a deleted sheet shows `#REF!` and recovers,
  an apps-can't-reach-it test (the island rule), a 100,000-cell range read and write through a script completes, and a
  CSV round trip (including quotes, commas, newlines in cells, and a BOM) is lossless.

## 6. Not included

`.ods`, links between workbooks, writing a spreadsheet into state (Spec 29), a Form (Spec 35) that submits to a sheet row
(the table document is for that; a script can do it), live sharing of a workbook between people, and real-time collaboration.
