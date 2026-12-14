---
id: types/sourceeditor
types: sourceeditor
path: Built-in types
keywords: source editor, code editor, syntax highlighting, json, yaml, script
order: 92
---
# Source editor

Shows and edits source text with syntax highlighting.

- `language`: `text`, `csharp`, `sql`, `json`, `yaml`, `xml`, `html`, `css`, `javascript`,
  `powershell`, `python` or `markdown`.
- `readOnly`, `lineNumbers` and `wordWrap` do what they say. A bound `text` is read-only too.
- There is no completion or error checking inside the control.

**Changed** fires when you stop typing for a moment and when you leave the editor, with the text in
`Event.Data`. Ctrl+Enter fires **Submitted**, so a query or script can be run from it. A script
setting `Text` fires neither.

```csharp
var editor = World.Find<SourceEditorObject>("Query text");
editor.Language = "sql";
editor.Text = "select 1";
Print(editor.SelectedText.Length > 0 ? editor.SelectedText : editor.Text);
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
