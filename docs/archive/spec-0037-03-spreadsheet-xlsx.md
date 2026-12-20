# Spec 37, part 3: Spreadsheet extension, xlsx and open formats

**Status:** agreed 2026-12-19. Part of [Spec 37](spec-0037-00-spreadsheet-grid.md). Needs parts 0 and 1 (and 2 for the import dialog's look).
**Idea:** open and save the open standard people already use, with formulas, and be honest about what is and isn't carried over.

The format is **xlsx** (ECMA-376, also ISO/IEC 29500): a zip of XML files. It is read and written with .NET's own `System.IO.Compression`
and `System.Xml`; **no new package**. Only the part of the standard our sheet can show is read or written. Anything else is skipped, and
import says what was skipped. We don't claim full Excel compatibility.

| Task | State |
|---|---|
| 37.3.1 Reader: the zip, safety limits, workbook, sheets, shared strings | Done (parts are read into memory one at a time rather than streamed from the zip) |
| 37.3.2 Reader: cells, formulas, styles and number formats | Done (no borders; fonts: bold, italic, underline, strike, size, colour; fill; alignment) |
| 37.3.3 Writer, and the round trip | Done (built in memory, not streamed; not written to a temporary file because the API gives bytes) |
| 37.3.4 Open, Save as, Import and Export in the app, the import report | Partly: script `ImportXlsx`/`ExportXlsx` and the report text; no menu or dialog in the view |
| 37.3.5 fods (flat OpenDocument) as a text export | Not done (optional) |
| 37.3.6 Help, checks, sample files | Partly: help and tests (files are generated in the tests, none checked in) |

## 1. What is carried over

| Part | Import (xlsx → workbook) | Export (workbook → xlsx) |
|---|---|---|
| Sheets: names, order, hidden, tab colour | Yes | Yes |
| Cell values: number, text, boolean, error, date | Yes (dates by the cell's number format, 1900 system; the 1904 system is converted) | Yes |
| Formulas | Yes, when every function is in part 01's list; otherwise see §2 | Yes, with the cached result |
| Number formats | Built-in format ids and custom patterns of part 0 §7 | Yes |
| Font: bold, italic, underline, strike, size, colour; fill; borders; alignment, wrap, indent | Yes | Yes |
| Column widths, row heights, hidden rows and columns | Yes | Yes |
| Freeze panes | Yes | Yes |
| Defined names (cell and range names) | Yes | Yes |
| Shared strings, rich text inside a cell | Shared strings yes; rich text becomes its plain text | Plain |
| Merged cells | Skipped, with a note (the top-left value is kept) | Not applicable |
| Conditional formatting, data validation, filters, tables, pivots | Skipped | Not written |
| Charts, images, shapes, comments, hyperlinks | Skipped (hyperlink text is kept as text) | Not written |
| Macros (`.xlsm`, vbaProject), external links, embedded objects, ActiveX | **Never loaded or run.** A `.xlsm` is refused with the reason. | Not written |
| Array and shared formulas | Shared formulas are expanded to one formula per cell; array formulas are skipped (cached value kept as a plain value) | Not written |

## 2. Formulas that aren't ours

xlsx stores a formula without the `=`, in English function names with `,` separators, which is the language of part 01. So:

- A formula using only part 01's functions, references and operators is kept as a formula.
- A formula with a function we don't have (`XLOOKUP`, `SUMIFS`, …) is kept as a **text-and-value cell**: the cached value is shown as a plain value,
  the cell has a small mark, and its tooltip says "Formula not supported: `=XLOOKUP(…)`". The original formula text is **kept in the cell** (`"x": "XLOOKUP(…)"` in the workbook JSON, an extra
  key that older builds keep as in part 0 §1) so that **exporting writes it back unchanged** with its cached value. Nothing is lost by a round trip through us
  when a later version adds the function, the formula comes alive.
- References to other workbooks (`[1]Sheet1!A1`) are the same kind of cell: value kept, formula text kept, not evaluated.
- Defined names that are formulas or point at other workbooks are skipped, with a note.

## 3. Reading safely (37.3.1)

An xlsx is data from outside, so the reader assumes the worst:

- **Zip:** at most 200 entries; each entry at most 100 MB unzipped, and all together at most 500 MB, counted while reading (a declared size isn't trusted);
  a compression ratio over 100:1 on an entry is refused; entry names with `..`, a drive, or a leading `/` are ignored; nothing is ever written to disk.
- **XML:** DTDs are prohibited and external entities are never resolved (`DtdProcessing.Prohibit`, no `XmlResolver`); read with a streaming `XmlReader`, not loaded
  whole, so a big sheet doesn't need its XML in memory at once. Element depth is capped.
- **Limits of §9 in part 0 apply as the file is read:** past the filled-cell or size limit, import stops, says where, and offers to import only what fits
  (the first N sheets), not a partial sheet silently.
- **Dimensions:** cells outside the grid are an error for the file ("not a valid sheet"); a huge `<dimension>` is not trusted, and empty-but-styled rows
  and columns past the used range are bounded to the first 10,000 so a style-only sheet doesn't create millions of entries.
- **Nothing is executed, fetched or opened:** no macros, no links followed (external links and hyperlink targets are dropped; only the text stays),
  no embedded files extracted, no images decoded.
- Text taken from a file is plain text in a cell. It never runs and never becomes a formula unless it was stored as a formula (`<f>`).
- Errors in a file (a truncated zip, a missing part, bad XML) show one clear message with the part's name; the open fails as a whole and changes nothing.

## 4. Writing (37.3.3)

- The writer produces the minimal valid package: `[Content_Types].xml`, `_rels/.rels`, `xl/workbook.xml`, `xl/_rels/workbook.xml.rels`, `xl/styles.xml`,
  `xl/sharedStrings.xml`, one `xl/worksheets/sheetN.xml` per sheet, and `docProps` with the app's name only (no user name, machine, or path).
- Cells are written in row order; formulas as `<f>` with the cached `<v>`; styles deduplicated; number formats as custom formats when not built in;
  dates as day counts with a date format; booleans, errors and strings with the right type attribute. Writes stream, so 250,000 cells don't need the file in memory.
- The file is written to a temporary name next to the target and then moved over it, so a failed export never destroys an existing file.
- A **text cell that starts with `=`, `+`, `-` or `@`** is written as a string (and in CSV export, as text with a leading `'`, an option on by default),
  so an exported file never turns typed text into a formula in someone else's Excel.
- Export keeps the workbook's cached values; it doesn't recalculate with another program's rules.

**Round trip tests (37.3.3):** workbook → xlsx → workbook is equal for everything in §1's "carried over" rows, and an imported file written back out keeps the
parts we don't understand *in the cells that held them* (§2), and drops the parts in §1's skipped rows (that is the stated behaviour).
Some xlsx files are checked in as small hand-written samples under `tests/…/TestFiles`, each a few KB made up for the test (no one's real data):
a plain sheet, number formats and dates, styles, shared formulas, merged cells, an unsupported function, a zip with a `../` entry, a very compressed entry, and a macro-enabled file.

## 5. In the app (37.3.4)

- **File menu of the Spreadsheet view:** *Import…* (xlsx, csv, tsv, fods) adds the sheets to the open workbook or replaces it (asked); *Export…* writes the whole
  workbook or the current sheet. The app's native format stays the world's JSON (part 0 §1); xlsx is for exchange.
- A **Spreadsheet** can also be made *from a file* in the Add menu ("Spreadsheet from file…"), which imports the file's sheets into a new object.
- Files are picked and written only through the file picker the person uses, as in the other import and export commands. Nothing reads or writes a file on its own.
- **Import report:** after an import a dialog lists what was imported (sheets, cells, formulas), what was kept as a plain value (§2), and what was skipped (§1),
  with counts, and can be copied. A file with nothing skipped says so in one line.
- A script can import and export: `s.ImportXlsx(bytes)` and `s.ExportXlsx()` (bytes, no file access; the script gets bytes from the Files extension or from
  `Docs` if the world already has some). Failures throw with the same message as the app shows.
- **Size:** an xlsx is bytes; a spreadsheet's content still follows the limits of part 0 §9. The xlsx itself is never stored in the world.

## 6. fods, flat OpenDocument (37.3.5, optional)

If time allows, **export and import of `.fods`** (a single XML file, ISO/IEC 26300) for the cells, values, formulas, number formats and sheet names only.
It opens in LibreOffice, and it is plain text that a source control can diff. Formulas are translated between our syntax and OpenDocument's
(`of:=SUM([.A1:.A3])`) for our function list only; anything else is kept as a value, as in §2. The same safety rules as §3 apply (no DTD, no external entities).
`.ods` (the zipped form) isn't included; adding it later is mostly packaging.

## 7. Limits

| What | Limit |
|---|---|
| Entries in a zip | 200 |
| One entry unzipped; all entries together | 100 MB; 500 MB |
| Compression ratio of one entry | 100:1 |
| Style-only rows and columns beyond the used range | the first 10,000 |
| Time to read a file | 60 s, cancellable; the open can be cancelled at any point and changes nothing |

## 8. Checks

- The reader and writer are tested with the hand-written files above and a round trip (§4), including every refusal (zip traversal, bomb, DTD, macro file, cell off the grid,
  truncated zip, wrong content types), each with its message.
- A DTD with an external entity pointing at a file in `%TEMP%` is **not** resolved (a test makes the file and checks that nothing is read from it).
- Excel isn't on this computer, so the files are checked against the standard's rules by reading them back with our own reader and by a structural check of the
  zip and XML (parts, relationships, content types, required attributes); the user's hand check opens exported files in Excel or LibreOffice and is listed in the summary.
- A 250,000-cell sheet exports and re-imports without needing the whole file in memory (a test that measures nothing time-bound, only that it finishes and is equal).
- Dates: the 1900 leap-year quirk (day 60) and the 1904 system convert as Excel does, with tests.

## 9. Not included

`.ods` (zipped), `.xlsb`, `.xls` (the old binary format) and `.numbers`; macros in any form; charts and images in files; password-protected or encrypted workbooks
(refused with a message); linking to a file so that the world reads it live (the Files extension, Spec 7, and a script can do that using `ImportXlsx`).
