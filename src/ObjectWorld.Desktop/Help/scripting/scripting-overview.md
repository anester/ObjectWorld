---
id: scripting/overview
path: Scripting
keywords: script, c#, behavior, workspace, code
order: 0
---
# Scripting

ObjectWorld runs C# in two places:

- **Behaviors** belong to an object and run when one of its slots fires: a button's `Click`, a text
  box's `Changed`, a clock's `Tick`. Edit them in the inspector under **Behaviors**.
- The **workspace** (developer tools) runs whatever you type against the open world, once, when you
  press Ctrl+Enter. Use it to try things, build objects in bulk, or inspect data.

Both are C# statements, with no class or method around them. `System`, `System.Linq`,
`System.Threading.Tasks` and the ObjectWorld namespaces are imported for you.

```csharp
var name = World.Find<TextBoxObject>("Name").Text;
World.Find<LabelObject>("Greeting").Text = $"Hello, {name}!";
```

Scripts run with your full user permissions; see [Trust and safe mode](help:shell/trust).

Read on:

- [Globals](help:scripting/globals): `World`, `Self`, `Event`, `Secrets` and friends.
- [Handles](help:scripting/handles): finding, creating and changing objects.
- [Values](help:scripting/values): what properties and event data hold.
- [Events and slots](help:scripting/events)
- [Async and cancellation](help:scripting/async)
- [The workspace](help:scripting/workspace)
- [Recipes](help:scripting/recipes)
- [Limits](help:scripting/limits)
