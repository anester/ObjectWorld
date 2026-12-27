# Spec 42: Mounted folders

**Status:** agreed 2026-12-27. Depends on Spec 41.
**Idea:** folders on the computer can be seen from inside a world, read-only. A world or app can ask for one by name ("Music"), and each computer says where it is. A world may need a mount to **exist**, but must not rely on **what is in it**.

| Task | State |
|---|---|
| 42.1 Mount source and safe reading | Not started |
| 42.2 Personal mounts in the Files pane | Not started |
| 42.3 Declared mounts and where they are kept | Not started |
| 42.4 Required mounts: asking, and refusing to open | Not started |
| 42.5 The `Mounts` API and saved references | Not started |
| 42.6 Test mounts | Not started |
| 42.7 The "Depends on this computer" note | Not started |
| 42.8 Sample, help, completion, UI Automation walk | Not started |

## 1. Two kinds

| | Personal | Declared |
|---|---|---|
| Made by | The user, for browsing | The author, in the world's or an app's settings |
| Shown | Files pane, **On this computer** | Files pane, **Mounts**, and the File browser control |
| Scripts, bindings, behaviors, apps | **Can't see it**, or that it exists | Only the world or app that declared it |
| Saved in the world | Nothing | Name, purpose, file types, required |
| The folder's real path | This computer only | This computer only |

It works like secrets: the name travels, the value doesn't.

## 2. Reading safely (42.1)

- One `IMountSource` interface: list, search, open, watch. Used by both kinds, and by the test versions (§6).
- **Read-only.** There is no write, rename or delete in the interface at all.
- Nothing outside the folder can be reached: every path is relative, checked, resolved, and checked again to be inside. Links and junctions are skipped, and so are
  hidden and system files, alternate data streams and device names.
- Listing is in the background, in pages, with Cancel. A slow or dead network drive never blocks the window. Changes are watched where Windows allows it, with a Refresh.
- Files are opened so that other programs can still write, rename or delete them. Any read can fail at any time, and callers must show that.
- **Refused as a mount:** ObjectWorld's own library, data, settings and secrets folders, anything inside them, **and any folder that contains them**. A drive root or a whole user profile gets a
  warning when it isn't refused by that rule.

## 3. Personal mounts (42.2)

- **Add folder…** under **On this computer**: a name and a folder, the same in every world on this computer. Rename and Remove (which never touches the folder).
- Browse, search, and open with the viewers of Spec 41. **Copy into world**, by menu or by dragging. Show in Windows Explorer.
- Nothing about them reaches a script: no event, no selection, no path, no `Files` or `Mounts` entry. The File browser control never shows them. A viewer window opened from one belongs to
  the app, not the world. Dropping one on a property or the canvas offers Copy into world and does nothing else.

## 4. Declared mounts (42.3)

- **World settings → Mounts** (and the same in the app editor): `name` (an identifier), a purpose shown to the user, `fileTypes` (such as `mp3; ogg`; empty means all; others
  aren't listed), and `required`. Edited through commands, undoable, saved in the world or app document.
- Each computer's choice of folder is kept in the **data folder** (`--data`), not in the library, which may be synced between computers. It is stored by world, app and mount name, and never exported, copied
  to history, logged, or shown to scripts. Duplicating a world on the same computer copies the choices. Deleting a world for good removes them.
- The folder dialog says who is asking, why, and that **code in that world or app will be able to read those files**. The user can change or clear the folder later, in the same settings.
- The choice belongs to the one that declared it: an app isn't given the world's mount of the same name, though the dialog suggests that folder.
- `--mount <name>=<folder>` sets a world's mount for one run without saving it, for checks and automation.

## 5. Required means required (42.4)

- **A world with a required mount doesn't open until every one has a folder that exists.** Before anything is loaded into the window or run, a dialog lists the required mounts with
  their purpose, **Choose folder…** for each, **Open** (off until all are set) and **Cancel**. Cancel leaves the current world as it is, or shows the library when starting up.
- The same dialog appears when a folder was chosen but is gone, such as an unplugged drive, with **Try again**.
- This holds for every way in: Open, Recent, startup, `--run`, safe mode, samples, import and restoring a version (an import is still added to the library).
- **There is no lockout.** Any folder is accepted, even an empty one, since a world can't demand contents. Rename, Duplicate, Export and Delete in the library work without opening.
- **For an app** the rule applies when it is launched: the world opens, but the app doesn't start until its required mounts are set. `Launch()` from a script fails with a clear message, and
  never shows the dialog; a user's click on the launcher does.
- Declaring a required mount in an open world asks for its folder right then; cancelling leaves the mount not required.
- An **optional** mount never asks. Its place in the Files pane shows **Choose folder…**.
- If a folder disappears while the world is open, the world keeps running and the mount becomes unavailable. It comes back when the folder does.

## 6. The guards: no relying on contents

**The API (42.5).** Code finds files by looking, or by the user picking. It can't name one:

```csharp
var music = Mounts["Music"];
if (!music.IsAvailable) { … }
await foreach (var item in music.SearchAsync("queen")) Print(item.Name);
string saved = item.Reference;                       // to keep in App.Store or state
if (Mounts.TryResolve(saved, out var again) && again.TryOpenRead(out var stream)) { … }
```

- `Mount`: `Name`, `IsAvailable`, `ListAsync`, `SearchAsync`, `PickAsync` (asks the user) and `Changed`. `MountItem`: `Name`, `Extension`, `Size`, `Modified`, `IsFolder`, `ListAsync` for a folder, `Reference`, and
  `TryOpenRead`, `TryReadText`, `TryReadBytes`.
- **There is no way to open or ask for something by a typed path**, no `Exists(path)`, and no property holding the real path. Every opening is a `Try…`, so code has to handle "not there".
- Messages and exceptions never contain the real path either.
- **References can be saved.** A reference is an encoded text of mount name and relative path. It may point at nothing later, on another computer or after the user tidies up; `TryResolve` then says no.
  It only resolves for the world or app that declared that mount.
- References go in `App.Store` or state. **A property that is saved with the world refuses one**, with a message that says where to put it, because a saved world must not depend on a mounted file. `Copy into world` is the way to
  make it part of the world.
- Untrusted worlds run no code, so nothing reaches a mount from them.

**Test mounts (42.6).** **Run → Test mounts** runs the world, or the app being edited, with stand-ins instead of the real folders:

| Choice | What the code sees |
|---|---|
| Missing | `IsAvailable` is false |
| Empty | A folder with nothing in it |
| Scrambled | Made-up names and folders of the right file types, over the real contents, in a new order each time |
| Vanishing | Files that are listed, then fail to open |

- Nothing is copied and the real folder isn't touched. Scrambled with no folder set uses small made-up text files. It runs as run mode does, on a copy that isn't saved, with state and `App.Store` that aren't kept.
- A bar shows which choice is on, with the number of script errors and a link to the log.
- Help for authors says to try all four before sharing.

**What this can't stop:** scripts aren't sandboxed (`System.IO` still works), and code can compare a listed name with a text of its own. The guards stop accidents, and Scrambled shows the rest. The help says this plainly.

## 7. "Depends on this computer" (42.7)

The older Files extension (Spec 7) and an Image `path` can still point at `C:\…`. They stay, as the open way to do that, and get a note: in the inspector, and in a list in the Export dialog ("3 objects use files
on this computer that won't travel"). Export is never blocked. Declared mounts are listed there too, as what the receiver will be asked for.

## 8. Not included

Writing to mounts, bindings to mounted files, using a mounted file in an Image or grid without copying it, mounts of anything but folders (FTP, cloud, SSH), and searching inside files.

## 9. Checks

- Nothing outside the folder can be reached: `..`, absolute paths, streams, a junction, an edited reference, and a reference from another world or app.
- A personal mount is invisible to scripts through every API, event and control.
- Real paths don't appear in the saved world, export, history, state, log or any exception (search the bytes for the folder's name).
- A required mount: each way of opening in §5, unset, set, and gone; Cancel leaves the open world as it was; an empty folder is enough. An app doesn't launch, by click and by script.
- A saved property refuses a reference; `App.Store` and state keep one across a restart; it fails quietly once the file is gone.
- All four test mounts, with an app that has a hidden assumption: Scrambled shows it.
- A 50,000-file folder lists in the background and can be cancelled. No tight time limits.
- Tests use folders under `%TEMP%` only. Junction tests make their own there.
- `samples/mounts.oworld.json`: an optional mount "Pictures" and a browser over it. The required case is made in tests, so that no sample stops at a dialog.
- UI Automation walk (`scripts/uia-check-mounts.ps1`): with `--mount`, open and browse; without it, the dialog appears and Cancel works.
