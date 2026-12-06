---
id: shell/inspector
path: The shell
keywords: inspector, properties, references, behaviors, edit, browse
order: 40
---
# The inspector

The inspector shows the selected object: its name (edit it in place), its type, its actions, and
collapsible sections: **Content**, **Data** (references and auto-refresh), **Behaviors**, and, closed
at first, **Status**, **Layout** and **Advanced** (ID, type key, links). With nothing selected it shows
the world's own settings, such as `title` and `runScale`.

- **Editing:** change a value and press Enter, or move focus away, to commit. Escape reverts. An
  invalid value shows an error under the field and the object keeps its old value.
- **References**, such as a grid's `source` or a query's `connection`, are pickers that list only
  suitable objects. → selects the target.
- **Lists and maps** (query parameters, HTTP headers, dropdown items) are edited entry by entry and
  applied with Apply.
- **Long text** (SQL, request bodies) gets a multi-line box: Enter adds a line, Ctrl+Enter or clicking
  away applies.
- **Paths** (such as an Image's `path`) have a **Browse…** button.
- **Behaviors:** one editor per slot the type declares. Apply compiles first; if that fails, the
  errors appear with line and column and the previous behavior keeps working. The check box turns
  the slot on or off.

Each property's label is readable; hover over it to see its key, which is what scripts use.
