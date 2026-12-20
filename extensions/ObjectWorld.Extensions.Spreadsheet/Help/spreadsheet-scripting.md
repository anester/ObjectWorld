---
id: objectworld.spreadsheet/scripting
keywords: spreadsheet, script, csv, import, export, range, values
order: 30
---
# Spreadsheet scripting

A script gets a spreadsheet with `World.Find<SpreadsheetObject>("Budget")`:

The `Sheets` global finds a spreadsheet by name too: `Sheets["Budget"].Sheet("Q1").Set("B2", 42);`, `Sheets.Exists("Budget")`
and `Sheets.Names()`. It gives the same handle, but typed `dynamic` (the editor can't complete its members; use
`World.Find<SpreadsheetObject>` when you want completion).

## Changed

A Spreadsheet has a **Changed** event slot. It fires at most once every 100 ms, however many edits there were, with
`Event.Data` a map: `sheet` and `range` (the smallest range holding every cell that differs, empty when more than one sheet
changed), `by` (`user` or `script`), `count` (edits in the batch) and `changes` (the list of each edit's `sheet`, `range`, `by`).
A script that writes to the sheet inside its own `Changed` is run again for that write; a chain of more than 8 such hops stops
with a message in the log.

```csharp
var s = World.Find<SpreadsheetObject>("Budget");
var q1 = s.Sheet("Q1");                      // SheetHandle; throws when there is no such sheet
var b2 = q1.Get("B2");                       // double, string, bool, DateTime, error text like "#DIV/0!", or null
q1.Set("B2", 42);                            // a value, null, or "=SUM(B3:B9)"
var r = q1.Range("A1:C10");
var grid = new object?[,] { { 1, "a" } };
var values = r.Values;                       // object?[,]
r.Values = grid;                             // one recalculation and one undo step
r.Clear(); r.Fill(0); r.Format = "0.00";
var used = q1.UsedRange;                     // "A1:C10", or "" when empty
s.AddSheet("Q2"); s.RemoveSheet("Q2");
var names = s.SheetNames;
var text = "a,b\n1,2";
q1.ImportCsv(text, at: "A1", separator: ',', textColumns: [1]);   // numbers, true/false, yyyy-mm-dd read as values; text starting with = stays text
var csv = q1.ExportCsv("A1:C10", separator: ',', bom: false);
byte[] file = s.ExportXlsx();                 // an .xlsx as bytes (no file access)
var report = s.ImportXlsx(file);              // replaces the workbook; says what was skipped
```

Writes are checked like typing: a formula that can't be read throws with the position, and too many cells (250,000 per sheet, 1,000,000 per workbook) or too much text (32,000 characters a cell) is refused with nothing changed. A write sets the object's `workbook` property once, so open views update.

**xlsx**: `ExportXlsx()` and `ImportXlsx(bytes)` read and write the open xlsx format with .NET's own zip and XML (no package). Carried over: sheets (names, order, hidden, tab colour), values, formulas (with cached results), number formats, bold, italic, underline, strike, size, colour, fill, alignment, wrap, indent, column widths, row heights, hidden rows and columns, freeze panes, names of cells and ranges. Skipped and reported: merged cells, conditional formatting, validation, filters, charts, images, hyperlink targets, comments. A formula with a function this spreadsheet doesn't have (or one that points into another workbook) keeps its value and its formula text and is written back unchanged. Macros are never loaded: `.xlsm` is refused. Files are read with limits (200 parts, 100 MB a part, 500 MB in all, 100:1 compression) and no DTD or external entity is ever read.

Not yet: a `Sheets` global, a `Changed` event, bindings to cells, borders in xlsx and a menu for xlsx in the view.

## Bindings and data sources

- **`{sheet:Budget!Sheet1!B2}`** in a binding shows a cell's displayed text (as formatted), and **`{sheet:Budget!Total}`** the cell a defined name points at.
  They are read-only, follow the cells as they change, and show `#REF!` (no such sheet or cell) or `#NAME?` (no such name) instead of failing; the label recovers when the sheet is back.
  A range is `#VALUE!`: use a data source for ranges. Apps never see the world's spreadsheets (only the message bus crosses).
- A **Spreadsheet** is itself a data source: its first sheet's used range, with the first row as the column names.
- A **Spreadsheet range** object picks the cells: set its `workbook` reference, then `range` (`Sheet1!A1:D20`, or a defined name; empty is the first sheet's used range) and `header` (whether the first row holds the names).
  A column is numbers, true/false, dates or text when every cell in it is; a mixed column is text. Grids, charts and dropdowns take either as their `source`, and update a moment after the cells change.

