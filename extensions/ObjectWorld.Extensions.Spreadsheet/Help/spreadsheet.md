---
id: objectworld.spreadsheet/spreadsheet
types: spreadsheet.spreadsheet
keywords: spreadsheet, workbook, file, owsheet, xlsx, limits, cells, json
order: 10
---
# Spreadsheet

Holds a workbook: sheets, sparse cells, a shared style table and defined names. It is kept in one of the **world's files**, an
`.owsheet` in `/Spreadsheets`, as JSON (`objectworld-workbook`, version 1); the `workbook` property reads and writes that file.
The same workbook always gives the same text.

- `file` is the file. **Choose…** picks another one; clearing it makes a new file with the same workbook. `fileStatus` says why a file
  can't be read; until it can, the workbook can't be changed, so nothing is overwritten.
- Double-click an `.owsheet` in the **Files** pane to edit it in a window. An `.xlsx` there offers **Import as a spreadsheet**, which
  makes an `.owsheet` beside it.
- Deleting the object leaves the file; copying the object copies the file. In an app it uses the app's own files.

- Empty `workbook` is a new workbook with one empty sheet.
- A workbook that can't be read (a cell outside the grid, a bad address, a duplicate sheet name, a style that doesn't
  exist, a limit passed) fails for this object only, with the reason; its text is left untouched. A workbook from a newer
  build is refused and never rewritten.
- `readOnly` stops edits made by people in a view; scripts can still write. It is the file's own read-only mark.

## Limits

| What | Limit |
|---|---|
| Rows, columns | 1,048,576 by 16,384 |
| Sheets | 32 |
| Filled cells | 250,000 per sheet, 1,000,000 per workbook |
| One cell's text, a formula | 32,000, 8,192 characters |
| Saved size | 25 MB per workbook, 50 MB per world |

Past a limit an edit is refused with a message and nothing is cut.
