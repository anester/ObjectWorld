# Spec 37, part 0: Spreadsheet extension, the grid

**Status:** agreed 2026-12-19. Parts: 00 the grid (this file), [01 formulas](spec-0037-01-spreadsheet-formulas.md), [02 in the world](spec-0037-02-spreadsheet-in-the-world.md), [03 xlsx](spec-0037-03-spreadsheet-xlsx.md).
**Idea:** a real spreadsheet, as its own extension. The grid is the main thing, and it should feel like Excel: you never add rows or columns, you just keep typing or scrolling.

Spec 34's table document stays. It is a typed list of records (a table with a header and column types), good for data
that scripts and forms use. A spreadsheet is free-form cells with formulas and formatting, for people working with numbers.
The two convert into each other (part 02).

| Task | State |
|---|---|
| 37.0.1 Extension, Spreadsheet object, storage and limits | Done |
| 37.0.2 The grid control: drawing, scrolling, headers, selection | Done (Ctrl+End and keyboard movement come with 37.0.3; drag-scroll is per pointer move, not on a timer) |
| 37.0.3 Keyboard and editing: cell edit, formula bar, name box | Done (not yet: point mode and reference colours while editing a formula, F4 cycling and the formula syntax check, which come with part 01; Ctrl+Z/Y with 37.0.4; Ctrl+F/H with 37.0.8) |
| 37.0.4 Clipboard, fill, undo and redo | Done (not yet: a Paste Special dialog, Ctrl+Alt+V pastes values only, `PasteText` takes every mode; references in formulas are adjusted by a text scan until the parser of part 01; the ants and the fill drag are tested through the model only, not by UI Automation) |
| 37.0.5 Rows and columns: size, insert, delete, hide, freeze | Done (not yet: the Width…/Height… dialogs; Ctrl+Plus/Minus on plain cells act on whole rows; defined names aren't rewritten on insert and delete; the self-drawn panes are tested through the model only, not by UI Automation) |
| 37.0.6 Sheets (tabs) | Done (not yet: the confirm for deleting a sheet with data is a second Delete, not a dialog; each sheet's selection starts at A1 when you switch back; no UI Automation walk) |
| 37.0.7 Formatting and number formats | Done (not yet: the Format cells… dialog (the toolbar has every option, and a box for a custom pattern); the default colours are fixed white and black, not taken from the theme; the drawing is checked only by a headless render that must not throw, not by UI Automation) |
| 37.0.8 Sort, find and replace | Done (the multi-column sort is a small box taking `B, C desc` in the toolbar's Sort… flyout, not a dialog; Find All lists the first 500 results; no UI Automation walk) |

## 1. The extension and the object

- A new extension, `extensions/ObjectWorld.Extensions.Spreadsheet`, with its own help, tests and `objectworld-extension.json`.
  It draws the grid itself (it does not use the Avalonia DataGrid, which can't select ranges, fill or edit like a sheet).
  No new package.
- **Spreadsheet** (nonvisual, listed in the Explorer's Other tab) holds a **workbook**: up to 32 sheets, each a sparse set of cells.
  **Spreadsheet view** (visual control) shows one workbook in a window, like the Document editor shows a document.
  Several views can show the same workbook, each with its own selection and scroll position.
- A cell holds a **value** (number, text, true or false, date, error) or a **formula** (part 01) and its **format** (§7).
  Only cells that hold something are stored.
- The workbook is saved in the world file, like documents, so export, library, Duplicate and history carry it.
  Opening it in an older build refuses with a clear message, as Spec 34 does.

### How a workbook is saved in the world

The world file is JSON, so the workbook is JSON too: one string property, `workbook`, on the Spreadsheet object, holding this document.
(Not a binary blob and not an embedded xlsx: JSON diffs, shows in history, needs no zip in the core, and loads with the rest of the world.)

```json
{
  "format": "objectworld-workbook", "version": 1,
  "names": { "Tax": "Sheet1!$B$1" },
  "styles": [ {}, { "bold": true }, { "numFmt": "0.00", "fill": "#FFF2CC" } ],
  "sheets": [
    {
      "name": "Sheet1", "tab": "#3B7DD8", "hidden": false,
      "frozen": { "rows": 1, "cols": 0 },
      "cols": { "A": { "w": 120 }, "C": { "hidden": true } },
      "rows": { "1": { "h": 28 } },
      "cells": {
        "A1": { "v": "Item" },
        "B1": { "v": 12.5, "s": 2 },
        "B2": { "f": "SUM(B3:B9)", "v": 40, "s": 2 },
        "C1": { "v": true },
        "D1": { "v": 46022, "s": 3 },
        "E1": { "v": "#DIV/0!", "e": true }
      }
    }
  ]
}
```

- **Sparse and shared:** only filled cells appear. A style is written once in `styles` and cells point at it by number (`s`), so ten thousand
  bold cells cost a number each. Whole-row and whole-column formats live under `rows` and `cols`.
- **A cell** has `v` (its value: number, text, boolean, an error text with `"e": true`, a date as the Excel day count with a date format),
  optionally `f` (the formula without the `=`, part 01 §1) with `v` as its cached result, and optionally `s`.
  The formula is stored as typed after parsing, with the references in their normal `A1` form.
- **Written in a fixed order** (sheets in tab order, cells by row then column) with no run-time ids, so the same workbook always gives the
  same text, and a world diff or history comparison shows only real changes.
- **Versioned.** `version` is bumped for any change that older builds can't read. A newer file in an older build is refused with a message and
  never rewritten; unknown extra keys are kept and written back unchanged.
- **Checked on load:** a cell outside the grid, a bad address, a duplicate sheet name, a style number that doesn't exist, or a size past the limits
  (§9) makes the load fail for this one object with the reason (the rest of the world loads, and the object keeps its text untouched), instead of guessing.
  Cached results aren't trusted: they're shown until the first calculation ends, which then replaces them.
- **Size:** about 25 to 40 bytes per plain cell. The 25 MB limit is on this text. Autosave (3 s after a change) writes the whole world as now,
  so very large workbooks save slower; a later spec could split a big workbook into its own file next to the world if that becomes a problem.
- Not in the world file: undo history, the selection, scroll position and column widths of a particular *view* (those are in state, Spec 29, per world,
  so they don't go along with a shared world). Sheet-level sizes and frozen panes are in the workbook because they belong to the sheet.

## 2. No adding rows and columns

This is the main rule. The grid is as big as Excel's, always there, and you never press anything to get more:

- **1,048,576 rows by 16,384 columns** (`A` to `XFD`), the same as Excel. Because only filled cells are stored, this costs nothing.
- Scrolling goes all the way to the last row and column. The scrollbar thumb is sized by the *used range* plus a screenful, as in Excel, so it is usable;
  dragging it or moving past the edge reaches the rest. Ctrl+End goes to the last used cell.
- Typing into any cell just works. There is no "add row" or "add column" button anywhere.
- Inserting and deleting rows and columns (§5) is a different thing: it shifts existing data, as in Excel.

## 3. The grid

- Column headers (`A`, `B`, …) and row headers (`1`, `2`, …) stay in view; gridlines can be switched off.
- Drawn on a virtual surface: only the visible cells are laid out, so 10,000 filled cells scroll as smoothly as ten.
  Smooth pixel scrolling with the wheel (Shift+wheel sideways), scrollbars, and drag-scroll when selecting past the edge.
- Selection as in Excel: one active cell, plus one or more ranges (Ctrl+click adds a range). The active cell is outlined thick, ranges are shaded.
  Click a column or row header to select all of it, drag across headers to select several, click the corner to select everything.
- **Name box** (top left) shows the active cell or range, and takes `B7`, `B7:D20`, `A:A`, `3:3` or a name (part 01) to jump there.
- **Formula bar** shows the active cell's contents (the formula, not its result) and edits it, tall enough to grow for long text.
- **Status bar** shows Sum, Average and Count of the numeric cells in the selection (a right-click on it picks which).
- Long text overflows into empty cells to its right, as in Excel; numbers that don't fit show `####`. Wrapped text and row autofit (§5).
- Cell text is plain text; it never runs anything. A cell that begins with `=` is a formula and only then.

## 4. Keyboard and editing (37.0.3)

As close to Excel as practical. All of these work, and each one has a test:

| Keys | Does |
|---|---|
| Arrows | Move the active cell. |
| Ctrl+Arrow | Jump to the edge of the data block, or to the next filled cell. |
| Shift+Arrow, Shift+Ctrl+Arrow | Extend the selection. |
| Home, Ctrl+Home, End then arrow, Ctrl+End | Row start, A1, edge of data, last used cell. |
| Page Up, Page Down, Alt+Page Up/Down | One screen up, down, left, right. |
| Ctrl+A | Select the used range; again selects everything. |
| Ctrl+Space, Shift+Space | Select the column, the row. |
| Just start typing | Replaces the cell's contents and enters edit mode. |
| F2, double-click | Edit in place, caret at the end. |
| Enter, Shift+Enter | Commit and move down, up. After Tab-ing along a row, Enter returns to where you started, as Excel does. |
| Tab, Shift+Tab | Commit and move right, left. |
| Esc | Cancel the edit. |
| Delete | Clear the contents of the selection (keeps the format). Backspace clears the active cell and starts editing. |
| Alt+Enter | New line inside the cell. |
| Ctrl+Enter | Commit and fill the typed value into the whole selection. |
| Ctrl+; and Ctrl+Shift+; | Enter today's date, the time. |
| Ctrl+B, I, U | Bold, italic, underline. |
| Ctrl+Z, Ctrl+Y | Undo, redo. |
| Ctrl+F, Ctrl+H | Find, find and replace. |
| F4 (while editing a reference) | Cycle `A1`, `$A$1`, `A$1`, `$A1`. |

**Typing is understood:** `12`, `-3.5`, `1,234`, `12%`, `$5.00` are numbers (with the matching format, §7), `3/4/2026` a date,
`TRUE` a boolean, `=…` a formula, and anything else text. A leading `'` forces text and isn't shown. Numbers stay as typed
in the edit box. `Ctrl+Z` undoes the whole edit.

**While a formula is being edited,** clicking or arrowing to a cell inserts its address ("point mode"), dragging inserts a range,
and referenced cells are outlined in the same colours as the matching parts of the formula. An invalid formula is refused with the
position of the problem, and the cell stays in edit mode instead of losing what you typed.

## 5. Rows and columns (37.0.5)

- Drag a header border to resize; double-click it to autofit; resizing with several headers selected sizes them all.
- Right-click a header: **Insert** (before), **Delete**, **Hide**, **Unhide**, **Width…/Height…**, **Autofit**.
  Insert and delete shift the data, and formulas follow (part 01 §5, which says how references move).
- **Freeze panes:** rows above and columns left of the active cell, or just the top row or first column (View menu and context menu).
- Default width 64 px, height 20 px, as Excel. A row grows to fit wrapped text until its height has been set by hand.
- Row and column sizes, hidden state and freeze panes are saved per sheet.

## 6. Clipboard, fill, undo (37.0.4)

- **Copy, cut, paste** of a range. The clipboard gets the cells as **tab-separated text** (rows by newline), so it pastes into Excel,
  Notepad and the other direction. Pasting tab-separated text from anywhere fills cells from the active one. Inside the app the copy
  also carries formulas and formats, and pasting formulas adjusts relative references like Excel. Cut moves (references to the moved cells follow).
  A marching-ants outline shows what is copied until Esc or an edit.
- **Paste Special** (Ctrl+Alt+V): values only, formulas, formats, transpose.
- **Fill handle:** drag the little square at the active range's corner to copy down, up, left or right. A series is continued when the cells
  look like one (`1, 2` → `3, 4…`, dates, `Mon`, `Jan`, `Item 1`), and Ctrl while dragging toggles copy and series.
  Double-click the handle fills down as far as the column to its left has data. Ctrl+D, Ctrl+R fill down and right.
- **Undo and redo** keep at least 100 steps per workbook, each step one user action (a paste, a fill, a typed cell).
  Scripts' changes are one step each too and can be undone. Undo isn't kept across closing the world.
- Paste into more cells than the limits allow is refused whole, with the reason, and nothing changes.

## 7. Sheets, formatting and number formats

**Sheets (37.0.6).** Tabs along the bottom. Click to switch, double-click to rename, right-click for Insert, Delete, Rename, Move left and right,
Tab colour, Hide, Unhide. The `+` after the last tab adds a sheet (this is the only add button; sheets aren't rows). Drag a tab to reorder.
Sheet names are unique (case-insensitive), at most 31 characters, without `: \ / ? * [ ]`. Ctrl+Page Up and Page Down switch sheets.
Deleting a sheet asks first unless it's empty.

**Formatting (37.0.7).** A toolbar and the cell menu **Format cells…**:
- **Font:** bold, italic, underline, strikethrough, size, colour. The font family is one of the app's, not a free choice.
- **Fill colour,** **borders** (outline, all, none, and per side, thin and thick), **alignment** (left, centre, right, top, middle, bottom,
  indent), **wrap text**.
- **Number formats:** General, Number (decimals, thousands separator), Currency, Percent, Date, Time, Date and time, Scientific, Text,
  and a custom pattern with `0`, `#`, `,`, `.`, `%`, quoted text and the date letters `yyyy mm dd hh ss`.
  Negative numbers in red or in brackets are options. The format changes how a value is shown, never the value.
- Formats apply to cells, rows and columns (a format set on a whole column applies to cells typed there later).
- **Format painter** (copy the format of the active cell to the next click or range).
- A cell's colours and fonts are the control's own, taken from the app theme for the default (works in light and dark).
- Not included: conditional formatting, cell styles, themes, merged cells (see §9).

## 8. Sort, find and replace (37.0.8)

- **Sort A to Z / Z to A** on the selection or on the used range around the active cell. A header row is detected and kept.
  Sort by several columns in a dialog. The sort is stable, numbers come before text, and empty cells go last. Formulas move with
  their row, with relative references adjusted as Excel does.
- **Find and replace:** within the sheet or the workbook, match case, whole cell, in values or in formulas, Find Next, Find All (a list
  that jumps to the cell), Replace, Replace All with a count. Ctrl+F opens it; it is non-modal.

## 9. Limits

| What | Limit |
|---|---|
| Rows, columns | 1,048,576 by 16,384 (Excel's) |
| Sheets per workbook | 32 |
| Filled cells | 250,000 per sheet, 1,000,000 per workbook |
| One cell's text | 32,000 characters; a formula 8,192 |
| Workbook saved size | 25 MB each, 50 MB of workbooks per world (on top of Spec 34's document limit, not shared with it) |
| Undo | 100 steps at least, and no more than 20 MB of undo data |

Past a limit, the edit is refused with a message saying which limit and how far over, and nothing is cut. A paste, fill or sort is all or nothing.
The numbers are my choice and can be changed in one place (`SpreadsheetLimits`).

## 10. Not included (for now)

Merged cells, conditional formatting, data validation lists, filters (AutoFilter), tables with banded styles, pivot tables, charts inside the
sheet (the Charts extension can plot a range, part 02), images, comments and notes, cell protection and sheet locking, named views,
`.ods` and other formats (`.xlsx` is part 03; CSV and tab-separated are in part 02), printing, macros, and
multi-person editing. Several of these (filters, validation, `.xlsx`) are the natural next specs.

## 11. Checks

- Headless tests of the grid model: selection moves, Ctrl+Arrow edges, Enter/Tab return, fill series, paste adjusting, insert and delete,
  undo and redo, every limit's refusal. Drawing and keyboard handling are tested with raised events on the control after layout.
- Scrolling to row 1,048,576 and column XFD, typing in the last cell, and saving and reloading, all work and stay fast
  (no time limits tighter than the CI rule in the autopilot prompt).
- 100,000 filled cells: open, scroll, select all, copy, and sort all complete.
- Drive the real app only through UI Automation: type into cells, move with arrows, resize, switch sheets.
  Nothing renders headless, so the user's hand check of the drawing is listed in the summary.
