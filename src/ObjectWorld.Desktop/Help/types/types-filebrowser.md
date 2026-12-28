---
id: types/filebrowser
types: filebrowser
path: Built-in types
keywords: files, folder, file browser, explorer, open file, pick a file
order: 92
---
# File browser

Shows files kept in the world, as the Files pane does, on a desktop or in an app. It never shows the
files of your computer.

- `folder` is where it starts and the highest it goes, like `/Reports`. Nothing above it can be
  reached. When the folder doesn't exist, the control says so and shows nothing.
- `view` is `list` (the default) or `icons`.
- `allowEdit` (off by default) lets people make, rename, move, import and delete files, and change the
  files they open.
- `fileTypes` shows only some file extensions, such as `txt, md`. Folders are always shown.
- `selected` is the path of the file picked, or empty. It isn't saved.

**SelectionChanged** fires when a file or folder is picked, and **FileOpened** when a file is opened
with a double-click or Enter; it also opens in its own window. `Event.Data` has `id`, `path`, `name`,
`type`, `size` and `isFolder`. When nothing, or more than one, is picked, `SelectionChanged` has no
data.

```csharp
// FileOpened
if (Event.Data is MapValue file)
    World.Find<LabelObject>("Last opened").Text = file.Entries["path"].AsString();
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
