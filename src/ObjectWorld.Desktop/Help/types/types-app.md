---
id: types/app
types: app
path: Built-in types
keywords: app, apps, instance, launch, mini app
order: 22
---
# App

A small, self-contained world stored inside your world. An app has its own desktop, objects,
behaviors and workspace, and nothing in it can reach the world around it. Add one from
**Apps → + App** on the ribbon; it starts with an empty desktop.

An app isn't drawn on the canvas. Select it in the explorer to change its settings, and use
**Edit app…** (or double-click it there) to design what's inside. **Back to world** above the canvas
returns. Saving the world saves its apps.

- `title`: the app's name.
- `icon` (a name from the ribbon's icon set) and `iconPath` (a picture used instead).
- `windowWidth`, `windowHeight`: the size the app is designed at and its window opens at. While
  editing the app, drag the bottom-right corner of its frame to change them.
- `minWindowWidth`, `minWindowHeight`: the smallest its window can be resized to. The app's desktop
  always fills the window, so anchor or dock controls that should follow its size.
- `filesAccess`: what the app may do with the world's files: `full`, `read` or `none`. It applies to
  open apps at once. See [Files from scripts](help:scripting/files).
- `maxInstances`: how many copies may run at once, 1 to 16.
- `singleInstance`: launching again brings the running copy to the front.
- `launchTarget`: the container its windows open in; empty means the desktop.

**Slots:** `Launched` and `InstanceClosed`.

```csharp
var notes = World.Find<AppObject>("App");
notes.Title = "Notes";
notes.WindowWidth = 480;
Print($"{notes.Title} has {notes.ObjectCount} objects");
```
