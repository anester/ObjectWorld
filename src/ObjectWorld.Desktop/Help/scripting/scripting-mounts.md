---
id: scripting/mounts
path: Scripting
keywords: Mounts, mount, test mounts, Missing, Empty, Scrambled, Vanishing, folder of the computer, SearchAsync, ListAsync, PickAsync, TryResolve, Reference, IsAvailable, read-only
order: 97
---
# Mounts from scripts

`Mounts` is the folders of this computer that the world, or the app, [asks for by name](help:shell/files).
They are read-only, and each user says where they are. What is in them is different for everyone, so code
finds files by looking, or lets the user pick one:

```csharp
var music = Mounts["Music"];
if (!music.IsAvailable)
{
    Print("Choose a folder for Music first.");
    return;
}
await foreach (var item in music.SearchAsync("queen"))
    Print($"{item.Name}, {item.Size} bytes");

var picked = await music.PickAsync();      // null when the user cancels
if (picked != null && picked.TryReadText(out var text))
    Print(text);
```

- `ListAsync()` gives what is directly in the folder. An item with `IsFolder` has a `ListAsync()` of its own.
  `SearchAsync(text)` looks for files in all of it.
- An item has `Name`, `Extension` (such as `.mp3`), `Size`, `Modified` and `IsFolder`.
- `TryOpenRead`, `TryReadText` and `TryReadBytes` say false when the file is gone or can't be read. The last
  two are for files up to 2 MB; read larger ones from the stream.
- `Changed` tells when something in the folder changed, or the folder came or went.
- `Mounts.Names` lists the mounts that are declared. Another name is an error.

There is no way to open a file by a path you type, and nothing says where the folder is.

## Remembering a file

```csharp
await foreach (var item in Mounts["Music"].SearchAsync("intro"))
{
    App.Store["song"] = item.Reference;
    break;
}

// Later, also after a restart:
if (Mounts.TryResolve(App.Store.Get("song", ""), out var song) && song.TryOpenRead(out var stream))
    using (stream)
        Print(song.Name);
```

`Reference` is a text to keep in `App.Store` or `State`. It works only in the world or app that made it, and
stops working when the file is gone. A property that is saved with the world refuses one, because the world
would then depend on a file it doesn't have. To make a file part of the world, copy it in.

## Before you share it: test mounts

Your own folder is the one folder your code surely works with. **View → Test mounts** runs a copy of the
world, or the app you are editing, with stand-ins for all its folders:

| Choice | What your code sees |
|---|---|
| Missing | `IsAvailable` is false |
| Empty | A folder with nothing in it |
| Scrambled | The real files under made-up names and folders, in a new order each time. Without a folder, small made-up text files |
| Vanishing | Files that are listed, but fail to open |

The bar says which one is on and counts the script errors; click the count for the log. Try all four before
you share a world or an app. Nothing it does to the world, to `State` or to `App.Store` is kept, and your
folder isn't changed. What it does elsewhere, such as sending a request, is done for real.

This finds accidents. It can't stop code that means to rely on your computer: scripts can still read files
with `System.IO`, and can compare a name with a text of their own.

## Who sees what

An app has only its own mounts, never those of the world it is in, and the other way round. Only trusted
worlds have any. The user's own folders under **On this computer** can't be seen by scripts at all.

The sample **Pictures of yours** counts the pictures in a folder and remembers a favourite.
