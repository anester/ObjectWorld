---
id: types/world
types: world
path: Built-in types
keywords: world, title, runscale, settings
order: 0
---
# World settings

The world itself. Select nothing to see its settings in the inspector.

- `title`: the world's name, shown in the window title and the library.
- `runScale`: how [run mode](help:shell/run-mode) fits the desktop to the window: `none`, `fit` or
  `fill-width`.

```csharp
var world = World.Get<WorldObject>(World.Root.Id);
Print($"{world.Title} uses run scale {world.RunScale}");
```
