---
id: objectworld.spreadsheet/spreadsheet-view
types: spreadsheet.view
keywords: spreadsheet, grid, view, selection, scroll, name box
order: 20
---
# Spreadsheet view

Shows the first sheet of the Spreadsheet in its `workbook` reference, as a grid the size of Excel's
(1,048,576 rows by 16,384 columns, `A` to `XFD`). You never add rows or columns: scroll as far as you like.

- Click a cell to select it, drag to select a range, Ctrl+click to add a range, Shift+click to extend.
- Click a column or row header to select all of it, drag across headers for several, click the corner for everything.
- The **name box** (top left) shows the selection and jumps to `B7`, `B7:D20`, `A:A` or `3:3` when you type one and press Enter.
- The status bar shows Average, Count and Sum of the numbers in the selection.
- The mouse wheel scrolls; Shift+wheel scrolls sideways. Dragging a selection past the edge scrolls.
- Long text flows into empty cells on its right; numbers that don't fit show `####`.

The selection and scroll position belong to the view, not the workbook, so several views of one Spreadsheet don't disturb each other.
## Keyboard and editing

- Arrows move; Ctrl+Arrow jumps to the edge of a block of data; Shift extends; Home, Ctrl+Home, Ctrl+End, Page Up/Down (Alt for sideways), Ctrl+A, Ctrl+Space and Shift+Space select as in Excel.
- Just type to replace a cell; F2 or double-click edits in place. Enter and Shift+Enter commit and move down and up, Tab and Shift+Tab right and left (Enter then returns to where the row started), Esc cancels, Alt+Enter adds a line, Ctrl+Enter fills the selection.
- Delete clears the contents and keeps the format; Backspace clears and starts editing. Ctrl+; enters today's date, Ctrl+Shift+; the time; Ctrl+B, I, U change the font.
- Typing is understood: `12`, `1,234`, `12%`, `$5.00` are numbers (with a matching format), `3/4/2026` a date, `TRUE` a boolean, `=...` a formula, a leading `'` forces text.
- The **formula bar** next to the name box shows the cell as you would edit it; Enter stores what you typed in it.
- A change that breaks a limit is refused with the reason shown above the grid, and the cell stays in edit mode.
- A Spreadsheet with `readOnly` set can be looked at but not edited.

## Clipboard, fill and undo

- Ctrl+C, Ctrl+X and Ctrl+V copy, cut and paste a range. The system clipboard gets tab-separated text (it pastes into Excel and Notepad, and tab-separated text from anywhere pastes here). Inside the app a copy also carries formulas and formats; pasting adjusts relative references like Excel, and cutting makes references to the moved cells follow. A dashed outline marks what is copied until Esc.
- Ctrl+Alt+V (or **Paste special…** in the cell menu) asks what to paste: everything, values only, formulas only or formats only, and whether to transpose (rows become columns). A paste that doesn't fit the grid or the limits is refused whole, with the reason, and nothing changes.
- Drag the small square at the corner of the selection to fill. A series is continued (`1, 2` gives `3, 4`, `Mon`, `Jan`, `Item 1`); hold Ctrl to swap copy and series. Double-click the square to fill down beside the neighbouring column's data. Ctrl+D and Ctrl+R fill down and right.
- Ctrl+Z and Ctrl+Y undo and redo (at least 100 steps; each paste, fill or typed cell is one step). Undo isn't kept after the world is closed.

## Rows and columns

- Drag a header border to resize (with several headers selected, all of them); double-click the border to autofit.
- Right-click a header for Insert, Delete, Hide, Unhide and Autofit. Ctrl+Plus and Ctrl+Minus insert and delete the selected rows or columns, Ctrl+9 and Ctrl+0 hide rows and columns (add Shift to unhide). Formulas follow inserts and deletes; a reference to a deleted row or column becomes `#REF!` and a range shrinks.
- **Freeze panes** (right-click menu): the rows above and the columns left of the active cell stay in place while the rest scrolls. Freeze top row, freeze first column and unfreeze are there too.
- Every one of these is one undo step, and sizes, hidden lines and frozen panes are saved with the sheet.

## Sheets

- Tabs run along the bottom. Click to switch, double-click to rename, drag a tab to move it. Right-click a tab for Insert, Delete, Rename, Move left and right, Tab colour, Hide and Unhide. The **+** after the last tab adds a sheet. Ctrl+Page Up and Ctrl+Page Down switch sheets.
- Sheet names are unique (capital letters don't matter), at most 31 characters, without `: \ / ? * [ ]`. A workbook has up to 32 sheets and at least one that is shown.
- Renaming a sheet changes the formulas and names that use it. Deleting a sheet turns references to it into `#REF!`; a sheet with data asks you to choose Delete a second time. Every one of these is an undo step.

## Formatting

- The toolbar above the formula bar: bold, italic, underline, strikethrough, font size, text and fill colour, borders (outline, thick outline, all, none, one side), alignment (left, centre, right, top, middle, bottom, indent), wrap text, number format, format painter and clear format. Ctrl+B, Ctrl+I, Ctrl+U and Ctrl+5 work in the grid.
- **Number formats** change how a value is shown, never the value: General, Number, Currency, Percent, Date, Time, Date and time, Scientific and Text, or your own pattern in the *Custom number format* box. A pattern uses `0`, `#`, `,`, `.`, `%`, quoted text, the date letters `yyyy mm dd hh ss` and `AM/PM`; give `positive;negative;zero` sections, and `[Red]` for a colour (`$#,##0.00;[Red]($#,##0.00)`).
- Select whole columns or rows to format them: cells typed there later get the format. Wrapped rows grow to fit.
- The **Painter** button takes the active cell's format and puts it on the next selection you make.

## Sort, find and replace

- **Sort A-Z** and **Sort Z-A** sort the selection, or the block of filled cells around the active cell, by the active cell's column. A first row of titles is detected and stays. **Sort…** opens a dialog with up to three columns (each A to Z or Z to A) and a box for whether the first row is titles. Numbers come before text, then true and false; empty cells go last; equal rows keep their order; formulas move with their row.
- **Ctrl+F** opens the find panel, **Ctrl+H** the find and replace panel; neither blocks the grid. Options: match case, whole cell, in formulas, whole workbook. *Find all* lists the cells, and clicking one jumps to it. *Replace all* is one undo step and says how many cells changed. Replaced text is read as if typed, so replacing `1` with `42` makes a number.

See [Formulas](help:objectworld.spreadsheet/formulas).

## Insert chart from selection

Right-click a selection and choose **Insert chart from selection**. It makes a [Spreadsheet range](help:objectworld.spreadsheet/spreadsheet-range)
for the cells (the first row is the header when it is all text) and a column chart next to the view that reads it, so the chart follows the cells.
It needs the Charts extension and at least one column of numbers.

## The Data menu

- **Import…** picks a file. An **xlsx** file asks whether to add its sheets (a name already taken gets " (2)") or replace the workbook, then shows a report you can copy: sheets, cells, formulas, formulas kept as plain values and what was skipped. Macros are never loaded. **Export workbook (xlsx)…** and **Export this sheet (xlsx)…** write through a temporary name, so a failure never leaves half a file. For a **CSV, TSV or text** file: it asks then asks for the encoding (UTF-8, UTF-16 or Western European), the separator (detected, comma, semicolon, tab or bar),
  the quote, whether the first row is titles, and which columns stay text (`1, C`), with a preview of the first 50 rows. The text goes in at the active cell as one undo step.
  Numbers, true/false and dates become values; a field that starts with `=` stays text, because a CSV file never makes a formula. A file over 20 MB or one that doesn't fit is refused whole.
- **Make table document from selection** makes a table document (typed columns: number, true/false, date or text) from the selected cells, or from the used range when one cell is selected.
- **Fill from table document** puts a table document's column names (bold) and rows at the active cell, as one undo step.

## Dialogs

- **Column width…** and **Row height…** (right-click a column or row header) take a number of pixels; the same size is set for every selected column or row.
- **Format cells…** (Ctrl+1, or the cell menu) sets number format, font, colour, fill, borders and alignment in one place, as one undo step. The toolbar stays for quick changes. Borders left on "Leave as they are" are not touched.
- **Delete** on a sheet tab asks first when the sheet has data, saying how many filled cells go with it. Undo brings the sheet back.

## Small things

- Defined names follow inserted and deleted rows and columns like formulas do (a name whose row is deleted shows `#REF!`).
- The grid uses light or dark colours with the app's theme; colours you set on cells stay as set.
- Each sheet remembers its selection and scroll position when you switch back to it.
- Holding the mouse button past the edge while selecting keeps scrolling, even when you don't move the mouse.

