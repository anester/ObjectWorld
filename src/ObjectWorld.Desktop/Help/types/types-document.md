---
id: types/document
types: document
path: Built-in types
keywords: document, text, markdown, html, xml, table, csv, spreadsheet, notes
order: 170
---
# Document

Text, Markdown, HTML, XML or a table that lives **inside the world**. It is saved with the world, so
export, Duplicate and the history carry it. Show and edit it with a **Document editor**; right-click a
document and choose **Open in editor** to make one.

Not the Files extension (which points at files outside the world) and not state (local, doesn't travel).

| Property | Meaning |
|---|---|
| `kind` | `text`, `markdown`, `html`, `xml` or `table`. |
| `content` | The text. For a table, its rows as CSV (no header row). |
| `columns` | Tables only: one line per column, `name:type`, where type is `text`, `number`, `bool`, `date` or `choice`. A choice lists its values: `owner:choice:Ann\|Bo`. |
| `readOnly` | Stops edits by people in the editor; scripts can still write. |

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
