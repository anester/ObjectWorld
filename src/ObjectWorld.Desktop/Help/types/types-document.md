---
id: types/document
types: document
path: Built-in types
keywords: document, file, text, markdown, html, xml, table, csv, spreadsheet, notes
order: 170
---
# Document

Text, Markdown, HTML, XML or a table, kept in one of the **world's files**. A new document makes its file in
`/Documents`; export, Duplicate and the history carry it. Show and edit it with a **Document editor**
(right-click a document and choose **Open in editor**), or open its file in the **Files** pane: both show the
same text.

Not the Files extension (which points at files outside the world) and not state (local, doesn't travel).

| Property | Meaning |
|---|---|
| `file` | The file it shows. **Choose…** picks another one; clearing it makes a new file with the same text. |
| `kind` | `text`, `markdown`, `html`, `xml` or `table`. Changing it changes the file's extension. |
| `content` | The text. For a table, its rows as CSV (no header row). |
| `columns` | Tables only: one line per column, `name:type`, where type is `text`, `number`, `bool`, `date` or `choice`. A choice lists its values: `owner:choice:Ann\|Bo`. |
| `readOnly` | Stops edits by people in the editor; scripts can still write. It is the file's own read-only mark. |
| `fileStatus` | Why the file can't be read (missing, or not text). Until then it is empty. The document can't be changed while it says something, so nothing is overwritten. |

**Deleting** a document leaves its file, and says where it is. **Copying** one copies its file, so the two are
independent. Renaming the document doesn't rename the file. In an app a document uses the app's own files.

**Worlds from before files** are converted when they are opened. The world as it was is kept: see
**File → Restore an earlier version…**, "Before files".

**Limits:** 2 MB per document and 20 MB of documents per world; a table has at most 50,000 rows and 100
columns. Past a limit an edit is refused with a message and nothing is cut.

**Documents carry no secrets.** Anyone who gets the world gets its documents; keep keys and passwords in
the Secrets store. The editor warns when text looks like one.

**As data.** A table document is a data source: set a grid's, chart's or list's `source` to it. A label
can follow a text document with the binding `{doc:Notes.content}`.

**From scripts** (writes need a trusted world; apps can't reach documents):

```csharp
var tasks = Docs.Table("Tasks");
tasks.Add(new { task = "Ship it", owner = "Ann", hours = 2, done = false, due = "2026-04-01" });
tasks.Update(new { done = true }, new { task = "Ship it" });
Docs.Set("Notes", "# Changed by a script");
```
