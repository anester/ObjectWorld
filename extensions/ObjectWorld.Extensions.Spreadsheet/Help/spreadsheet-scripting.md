---
id: objectworld.spreadsheet/scripting
keywords: spreadsheet, script, csv, import, export, range, values
order: 30
---
# Spreadsheet scripting

A script gets a spreadsheet with `World.Find<SpreadsheetObject>("Budget")`:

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
```

Writes are checked like typing: a formula that can't be read throws with the position, and too many cells (250,000 per sheet, 1,000,000 per workbook) or too much text (32,000 characters a cell) is refused with nothing changed. A write sets the object's `workbook` property once, so open views update.

Not yet: a `Sheets` global, a `Changed` event and bindings to cells.
