# Spec 34: Documents in the world

**Status:** agreed 2026-12-17.
**Idea:** text, markdown, HTML, XML and table documents that live inside the world, travel with it, and anyone can edit.

Not the Files extension (Spec 7), which points at files outside the world and never writes. Not state
(Spec 29), which is local and doesn't travel. A document is authored content that is part of the world.

| Task | State |
|---|---|
| 34.1 Document object, storage and limits | Done |
| 34.2 Text, XML and Markdown editing, with preview | Done |
| 34.3 HTML editing and a sandboxed preview | Done (preview is a safe subset shown as Markdown) |
| 34.4 Table documents: typed columns, editable grid, CSV | Done (CSV import is in DocumentText.ImportCsv with type guessing, no import dialog; no copy/paste of cells, column rename or reorder, freeze) |
| 34.5 Documents as data: bindings, scripts, table as a source | Done |
| 34.6 Import, export, sample, help, checks | Done (Explorer double-click replaced by the menu item Open in editor) |

## 1. The Document object

- One type, **Document**, a nonvisual object (listed in the explorer's Other tab) with a `kind`:
  `text`, `markdown`, `html`, `xml`, `table`. A document's content is saved in the world file with the
  object. The world's history (every five minutes) is its version history.
- Properties: `name` (the object's name), `kind`, `content` (text kinds) or `columns` and `rows` (table),
  and `readOnly` (stops edits by people, not by scripts).
- **Limits:** 2 MB per document, 20 MB of documents per world. Past a limit, edits are refused with a
  clear message, and nothing is cut. A table is limited to 50,000 rows and 100 columns.
- Documents are saved as part of the world, so exporting a world exports its documents, and the
  library, Duplicate and history all carry them. They don't go into state (Spec 29).
- The world file format gets a version note so older builds refuse a world with documents with a clear
  message instead of losing them.

## 2. Editors

A **Document editor** control (visual) shows one document, with two modes, switched on its toolbar:

- **Text, XML:** the source editor control (Spec 22) with highlighting for the kind. No completion.
  XML shows an error line when it isn't well-formed, and "Format" re-indents it.
- **Markdown:** the editor beside a rendered preview (a split you can drag, or editor-only and
  preview-only). The preview supports headings, emphasis, lists, links (opened only on click, and only
  http and https), code blocks, block quotes, tables and images that are in the world.
- **HTML:** the editor beside a preview. The preview is sandboxed: no scripts, no forms that post, no
  network loads, no plugins. Links don't navigate the preview. (A page that must run scripts belongs in
  the Browser extension, not here.)
- Undo and redo per document, find and replace, word wrap and the editor's usual keys.
- The editor control binds to a document by a reference, like any control that uses a source, so
  several editors can show one document.
- Opening a document from the Explorer opens it in an editor window (double click), without having to
  build a screen first.

## 3. Table documents (spreadsheets)

- Columns have a name and a type: text, number, true/false, date, choice (with its list). Rows are
  typed by their column; a value that doesn't fit is refused in the cell with a message.
- The editable grid: edit a cell in place, add and remove rows and columns, rename a column, reorder
  columns, sort and filter (the view only, not the data), resize and freeze the first column.
  Select, copy and paste cells and rows (tab-separated, as spreadsheets do).
- **CSV import** (with a preview of the first rows and a header and delimiter choice) and **CSV export**.
- No formulas, no merged cells, no styles in this version.
- No .xlsx in this version. (Later, if a licence-suitable package exists.)

## 4. Documents as data

- **Table as a source:** a table document is a data source, like a query: grids, charts, lists and
  drop-downs use it as `source`, with the same column rules. It refreshes when the table changes.
- **Bindings:** a text document's `content` binds like a property: `doc:<name>.content`. A label, a
  note or a markdown view follows it.
- **Scripts:** `Docs.Get(name)` returns the text or the table; `Docs.Set(name, text)`;
  `Docs.Table(name)` has `Rows`, `Add`, `Update`, `Remove` and `Find`, parameterized and checked the
  way state tables are (Spec 29 §3). Writes need a trusted world and follow the limits above.
  Every write raises the usual change notice.
- **The island rule:** documents are part of the world. Apps can't reach them (tested).
- Documents carry no secrets: the editor warns when text looks like a key or a password, and the help
  says to keep secrets in the Secrets store.

## 5. Not included

Real-time editing by several people at once, comments and tracked changes, formulas, charts inside a
document, images pasted into text (images the world already has can be linked), external files kept in
sync (Files extension), word-processor formatting (bold and fonts in a rich-text editor), and spell check.

## 6. Checks

- A 2 MB limit and a 20 MB total are enforced and leave data untouched.
- Save, reload, Duplicate and export a world with each kind: content matches exactly, including line
  endings (the same rule as the world file, not the checkout).
- Markdown renders each supported element; HTML preview doesn't run a script or load from the network
  (tested with a script tag and an image on 127.0.0.1 that must not be requested).
- Table: type errors are refused; CSV round-trips with commas, quotes, newlines and Unicode.
- A grid and a chart show a table document; editing a cell refreshes them once.
- A script writes a document and a bound label follows it; an untrusted world refuses the write.
- UI Automation walk: create a document of each kind, edit it, see the preview and the grid, import a CSV.
