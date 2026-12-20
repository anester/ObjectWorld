---
id: objectworld.spreadsheet/spreadsheet-range
types: spreadsheet.range
keywords: spreadsheet, range, data source, table, chart, grid
order: 15
---
# Spreadsheet range

A data source over some cells of a [Spreadsheet](help:objectworld.spreadsheet/spreadsheet). Set its **workbook** reference, then:

- **range**: `Sheet1!A1:D20`, or a defined name. Empty is the used range of the first sheet.
- **header**: whether the first row holds the column names (otherwise the columns are `column1`, `column2` and so on).

A column is numbers, true/false, dates or text when every cell in it is; a mixed column is text. Grids, charts and dropdowns
take it as their `source` and update a moment after the cells change. A Spreadsheet is a data source too (its first sheet's
used range, with a header), so a range object is only needed for a different part of the workbook.
See [Spreadsheet scripting](help:objectworld.spreadsheet/scripting) for `{sheet:…}` bindings.
