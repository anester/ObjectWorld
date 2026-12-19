---
id: objectworld.spreadsheet/spreadsheet
types: spreadsheet.spreadsheet
keywords: spreadsheet, workbook, limits, cells, json
order: 10
---
# Spreadsheet

Holds a workbook in its `workbook` property as JSON (`objectworld-workbook`, version 1): sheets, sparse cells,
a shared style table and defined names. The same workbook always gives the same text.

- Empty `workbook` is a new workbook with one empty sheet.
- A workbook that can't be read (a cell outside the grid, a bad address, a duplicate sheet name, a style that doesn't
  exist, a limit passed) fails for this object only, with the reason; its text is left untouched. A workbook from a newer
  build is refused and never rewritten.
- `readOnly` stops edits made by people in a view; scripts can still write.

## Limits

| What | Limit |
|---|---|
| Rows, columns | 1,048,576 by 16,384 |
| Sheets | 32 |
| Filled cells | 250,000 per sheet, 1,000,000 per workbook |
| One cell's text, a formula | 32,000, 8,192 characters |
| Saved size | 25 MB per workbook, 50 MB per world |

Past a limit an edit is refused with a message and nothing is cut.
