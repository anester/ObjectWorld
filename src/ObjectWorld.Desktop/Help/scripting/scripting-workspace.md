---
id: scripting/workspace
path: Scripting
keywords: workspace, repl, run, selected, ctrl+enter, print, completion, intellisense, ctrl+space
order: 60
---
# The workspace

The workspace is the C# box in the developer tools (Ctrl+`). Type statements or a single expression
and press **Ctrl+Enter** or **Run**. The result of an expression is shown below it.

- `Selected` is the object selected in the shell, or null.
- Each run starts fresh: variables don't survive between runs. Keep anything lasting in objects.
- **Cancel** asks a running script to stop (see [Async](help:scripting/async)).
- The workspace text is saved with the world.
- Workspace runs still work in safe mode, because you start them yourself.

## Completion

The workspace and behavior editors complete as you type: `.` or **Ctrl+Space** lists members, `(`
shows the parameters, and errors are underlined. Inside the quotes of some calls the list holds
names from the world instead:

| Call | Offers |
|---|---|
| `World.Find("…")`, `World.Find<LabelObject>("…")`, `World.FindAll("…")` | object names (only labels for `Find<LabelObject>`) |
| `obj.GetProperty("…")`, `obj.SetProperty("…", value)` | the object's property keys, with kind and description |
| `Secrets.Get("…")`, `Secrets.Has("…")` | secret names (never values) |
| `query.SetParameter("…", value)` | the query's parameter names, when `query` comes from a `Find` with a literal name |

In a behavior, `Self` is known, so `Self.GetProperty("` lists that object's keys.

```csharp workspace
// List every object with its type.
foreach (var obj in World.ListObjects())
    Print($"{obj.Name} ({obj.TypeKey})");
```

```csharp workspace
// Line up every button under the selected object.
if (Selected is VisualObject anchor)
{
    var y = anchor.Y + anchor.Height + 8;
    foreach (var button in World.ListObjects().OfType<ButtonObject>())
    {
        button.X = anchor.X;
        button.Y = y;
        y += button.Height + 8;
    }
}
```
