---
id: scripting/globals
path: Scripting
keywords: globals, world, self, event, secrets, print, cancellationtoken, selected
order: 10
---
# Globals

These names are available in every behavior:

| Name | What it is |
|---|---|
| `World` | The open world: find, get, create and delete objects. |
| `Self` | The object whose behavior is running, as an `ObjectHandle`. |
| `Event` | What happened: `Slot`, `SourceId`, `Timestamp` (UTC), `Text`, `Data` and `Depth`. |
| `Secrets` | Your secrets by name: `Get`, `Has` and `Names`. Only in trusted worlds. |
| `Print(value)` | Writes a line to Diagnostics. |
| `CancellationToken` | Signalled when the behavior should stop; see [Async](help:scripting/async). |

The workspace has `World`, `Secrets`, `Print` and `CancellationToken` too, plus `Selected`: the
object selected in the shell, or null. It has no `Self` or `Event`.

```csharp
Print($"{Event.Slot} on {Self.Name} at {Event.Timestamp:t}");
if (Event.Data is { } data)
    Print($"New value: {data}");
```

`World` is an `IWorldRuntime`. Its most used members:

| Member | Does |
|---|---|
| `Find<T>(name)` | The one object with this name, as `T`; throws if there are none or several. |
| `FindAll(name)` | Every object with this name. |
| `Get<T>(id)` | The object with this ID, as `T`. |
| `Create<T>(name)` | A new object. Visual objects go on the desktop. |
| `Delete(id)` | Deletes an object and its children. |
| `ListObjects()` | Every object in the world. |
| `Root`, `Desktop` | The world itself and the desktop. |
