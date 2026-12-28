---
id: types/documenteditor
types: documenteditor
path: Built-in types
keywords: document editor, markdown preview, html preview, xml, grid, csv, spreadsheet
order: 171
---
# Document editor

Edits the document its `document` reference points at; several editors can show one document. Without a document, `file` shows one of the world's files directly, in
the editor for its type; in an app that can be one of the app's files or, as far as the app's `filesAccess`
allows, one of the world's.

- **Text, XML:** the source with highlighting. XML shows an error line when it isn't well-formed, and
  **Format** re-indents it.
- **Markdown, HTML:** the source beside a preview (`mode`: edit, split or preview). The HTML preview is
  made from a safe subset, shown as Markdown: scripts, styles, frames and plugins are dropped, images show
  their alt text and nothing is loaded from the network. Only `http` and `https` links open, and only
  when you click them in interact mode. A page that has to run scripts belongs in the Browser extension.
- **Table:** a grid. Edit a cell in place; a value that doesn't fit its column (a word in a number
  column) is refused with a message. **+ Row**, **+ Column**, **×** removes a row; click a column title
  to sort and use the filter box to narrow what's shown (the view only, not the data). The grid draws
  the first 200 matching rows. **Export CSV** gives the table as CSV.

Typing is stored when it pauses and when focus leaves. If a limit refuses it, the message stays on the
editor and the document is unchanged.
