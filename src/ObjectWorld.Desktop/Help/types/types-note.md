---
id: types/note
types: note
path: Built-in types
keywords: note, sticky, comment, text
order: 70
---
# Note

A sticky note for comments and instructions. In interact mode you can type into it. It has no
slots.

```csharp
World.Find<NoteObject>("Todo").Text += "\n- check the totals";
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
