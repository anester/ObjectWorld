---
id: objectworld.files/folder
types: files.folder
keywords: folder, directory, list, files, pictures, watch
order: 20
---
# Folder

A **Folder** lists the files in a folder on this computer. It never writes, deletes or moves
anything.

## Properties

- **path**: a full path such as `%USERPROFILE%\Pictures` (with **Browse…**).
- **pattern**: which files to list; several patterns separated by `;`, e.g. `*.png;*.jpg`.
- **recursive**: include subfolders. **includeFolders**: list folders as rows too.
- **maxItems**: the listing stops here (default 5,000) and the status says so.
- **watch**: list again and run **Changed** when something in the folder changes.
- **autoRun** and **refreshSec**: list it when the world opens and on an interval.

Hidden and system files are skipped, and so are junctions, so a recursive listing can't loop.
Until you trust the world, nothing is listed.

## As a table

The columns are `name`, `path`, `folder` (relative to this folder), `extension`, `size`,
`modified` (UTC) and `isFolder`. Bind a list to it, or count files with a stat tile.

## Scripts

```csharp
var drop = World.Find<FolderObject>("Drop");
foreach (var file in drop.Files("*.csv"))
    Print($"{file.Name}: {file.Size} bytes");
var first = drop.File("orders.csv").ReadText();
```

`Files(pattern, recursive)` and `Folders()` return entries; `File(name)` reads a file inside the
folder (names can't leave it). `FolderExists` checks the folder, and `RunAsync` lists and publishes.

## Changed

With **watch** on, **Changed** runs after something in the folder changes, with `Event.Data` =
`{ path, change }`.
