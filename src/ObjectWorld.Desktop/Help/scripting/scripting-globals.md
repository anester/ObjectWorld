---
id: scripting/globals
path: Scripting
keywords: globals, world, self, event, vars, variables, bus, secrets, print, cancellationtoken, selected, app
order: 10
---
# Globals

These names are available in every behavior:

| Name | What it is |
|---|---|
| `World` | The open world: find, get, create and delete objects. |
| `Self` | The object whose behavior is running, as an `ObjectHandle`. |
| `Event` | What happened: `Slot`, `SourceId`, `Timestamp` (UTC), `Text`, `Data` and `Depth`. |
| `Vars` | The world's [variables](help:types/variable) by name: `Vars["CurrentUser"].Value`. |
| `Bus` | The message bus: `Bus.Publish(queue, data)` and `Bus.Subscribe(queue, handler)`; see [Queue](help:types/queue). |
| `App` | Inside an [app](help:types/app): this instance and its window. `App.Store` keeps values between runs, also in the world; see [Queue](help:types/queue). |
| `Secrets` | Your secrets by name: `Get`, `Has` and `Names`. Only in trusted worlds. |
| `Help` | Read-only help: `Help.Search(query, max)` and `Help.Get(id)`. |
| `Print(value)` | Writes a line to Diagnostics. |
| `CancellationToken` | Signalled when the behavior should stop; see [Async](help:scripting/async). |

The workspace has `World`, `Vars`, `Bus`, `App`, `Secrets`, `Help`, `Print` and `CancellationToken` too, plus `Selected`: the
object selected in the shell, or null. It has no `Self` or `Event`.

```csharp
Print($"{Event.Slot} on {Self.Name} at {Event.Timestamp:t}");
if (Event.Data is { } data)
    Print($"New value: {data}");
```

`Help` lets a world build its own help panel. `Search` returns hits with `Id`, `Title` and a short
`Snippet`; `Get` returns a topic's Markdown, or null:

```csharp
// On a text box's Changed: list matching help topics in a label.
var hits = Help.Search(Event.Text ?? "", 5);
World.Find<LabelObject>("Results").Text = string.Join(Environment.NewLine, hits.Select(h => $"{h.Title}: {h.Snippet}"));
```

## App

In an app's scripts, `World` is the instance's own world: nothing outside it can be found or
changed. `App` is the instance itself:

| Member | Does |
|---|---|
| `InstanceId` | An ID that differs for every launch. |
| `Title` | The window's title; set it to rename the window. |
| `Close()` | Closes the instance. A `Closing` behavior on the app's world may cancel. |
| `Minimize()`, `Maximize()` | The instance's window. |
| `IsAvailable` | False in a world's own scripts, where the other members throw. |

```csharp
App.Title = $"Notes ({DateTime.Now:t})";
```

To ask before closing, bind `Closing` on the app's world (open the app editor and select nothing):

```csharp
Event.Cancel = World.Find<CounterObject>("Unsaved").Value > 0;
```

## World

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
