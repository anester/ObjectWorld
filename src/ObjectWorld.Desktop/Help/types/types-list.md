---
id: types/list
types: list
path: Built-in types
keywords: list, list box, rows, data, select
order: 160
---
# List

Shows the values of one `column` of its `source` (the first column by default). When the user
picks one, it's stored as text in `selected`, and **SelectionChanged** fires with the whole row as a
map in `Event.Data`.

```csharp
// On SelectionChanged:
if (Event.Data is MapValue row)
    World.Find<LabelObject>("Details").Text = string.Join(", ", row.Entries.Select(e => $"{e.Key}: {e.Value}"));
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
