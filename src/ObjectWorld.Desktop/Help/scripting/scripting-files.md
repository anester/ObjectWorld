---
id: scripting/files
path: Scripting
keywords: files, folder, read, write, text, stream, path, FilesChanged, filesAccess, owtable
order: 96
---
# Files from scripts

`Files` is the files kept in the world, by path. Paths start with `/` and never mean the files of
your computer.

```csharp
Files.CreateFolder("/Notes");
Files.WriteText("/Notes/todo.md", "Buy bread");
Files.AppendText("/Notes/todo.md", "\nCall Kim");
Print(Files.ReadText("/Notes/todo.md"));
foreach (var file in Files.List("/Notes", "*.md", recursive: true))
    Print($"{file.Path} {file.Size}");
```

- **Finding:** `Exists`, `Get`, `List` and `Find`. A `WorldFile` has `Id`, `Path`, `Name`, `Type`,
  `Size`, `Modified` and `ReadOnly`.
- **Reading:** `ReadText`, `ReadBytes`, `ReadTable` and `OpenRead` (dispose the stream).
- **Writing:** `WriteText`, `AppendText`, `WriteBytes`, `WriteTable`, `CreateFolder`, `Move`, `Rename`,
  `Copy` and `Delete`, which moves to the recycle bin. Writing needs a trusted world.
- `ReadTextAsync`, `ReadBytesAsync`, `WriteTextAsync`, `WriteBytesAsync` and `WriteAsync` (from a
  stream) take a cancellation token.
- Read-only on a file stops people, not scripts. An error says the path and the reason.

## When files change

**FilesChanged** on the world fires at most every 100 ms. `Event.Data` has the first change's `path`,
`change` (`created`, `written`, `renamed`, `moved`, `deleted` and so on), `oldPath`, `isFolder` and
`by` (`user` or `script`), and `count` and `changes` for all of them. Writing files in the handler
raises it again, but such a chain is stopped after a few rounds.

A binding `{file:/Notes/todo.md}` shows a text file and follows its changes. It goes by path, so after
a rename it says that the file is gone.

The code editor and the **Bind…** prompt offer the paths there are.

## In an app

`Files` in an app is the files of the world the app is in. The App object's `filesAccess` says how far:
`full`, `read` or `none`. It applies at once, also to apps that are open.

The app's own files are `App.Files`. They travel with the app. In a running app, changes to them last
until it closes; keep what should last in `Files` or `App.Store`.
