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
Editing, the formula bar and the rest come in the next tasks of Spec 37.
