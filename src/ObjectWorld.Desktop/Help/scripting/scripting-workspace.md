---
id: scripting/workspace
path: Scripting
keywords: workspace, repl, run, selected, ctrl+enter, print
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
