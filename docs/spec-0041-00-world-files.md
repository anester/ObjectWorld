# Spec 41: World files

**Status:** agreed 2026-12-27. Replaces draft Spec 38 (its questions are answered here).
**Idea:** every world has its own file system: folders and files of any supported type, shown in a file explorer inside the world, open to scripts and apps, and extendable by extensions. Everything that is a document today becomes a file.

Mounted folders from the computer are **Spec 42**; the music extension is **Spec 43**. Nothing in this spec reads or
writes outside the world's own storage, except an import, export or edit the user starts.

| Task | State |
|---|---|
| **A. Storage** | |
| 41.1 The content store | Done |
| 41.2 The file tree in the world, commands and undo | Done (the inspector's Choose… button comes with the file picker of 41.8) |
| 41.3 Saving, history, Duplicate, trash and clean-up | Done |
| 41.4 Export and import with files, for worlds and apps | Done |
| 41.5 Limits and the settings page | Done |
| **B. File types** | |
| 41.6 File type registry and the extension API | Done |
| 41.7 Built-in types, viewers and editors | Done |
| **C. The explorer** | |
| 41.8 The Files pane | Done |
| 41.9 Edit in another program, Export folder | Done |
| 41.10 The File browser control | Done |
| **D. Scripts and apps** | |
| 41.11 The `Files` API and change events | Done |
| 41.12 App access and an app's own files | Done |
| **E. Everything becomes a file** | |
| 41.13 Documents and table documents | Done (dragging a table file to the canvas comes with the images of 41.14) |
| 41.14 Spreadsheets and images | Not started |
| 41.15 Converting existing worlds and apps | In progress (the converter and the kept original; spreadsheets come with 41.14) |
| **F. Finish** | |
| 41.16 Samples, help, completion, UI Automation walk | Not started |

## 1. The content store (41.1)

- Contents are stored under their SHA-256 hash, in the library: `Files/<world id>/<first two characters>/<hash>`. The names and
  folders live in the world (§2). The same contents are stored once per world. A stored file is **never modified**.
- Writing: stream to a temporary file in the same folder, hashing on the way; flush; move into place. If the hash is already
  there, drop the temporary file.
- Reading: a seekable read-only stream (big media must not be loaded whole). The size is checked on open. The full hash is checked
  on import, by a **Check files** command, and when contents of up to 2 MB are read whole. A mismatch is reported, never used.
- The store sits behind one interface (`IContentStore`: open, add, exists, delete, list), with an in-memory version for tests.
- **A world path never becomes a Windows path.** Only a checked, 64-character hash does.

## 2. The file tree (41.2)

- The world snapshot gains an immutable tree of entries: ID, parent ID, name, folder or file, type ID, hash, size, created,
  modified, read-only, and deleted-at (for the recycle bin). The ID never changes on a rename or move.
- Every change is a world command (create, write, rename, move, copy, delete, restore, set read-only), so undo, the dirty state and
  autosave work as for objects. User edits are undoable; script writes are not, as with other script changes.
- **Paths** start with `/` and use `/`. Names keep their case and compare without it. Refused in a name: empty, `.`, `..`, `/`, `\`,
  control characters, `< > : " | ? *`, a trailing dot or space, Windows' reserved names (`CON`, `NUL`, …), and over 255 characters.
  At most 32 folders deep. (So every file can also be exported to Windows.)
- A name that is taken is refused; the explorer's copy, paste and import offer "name (2)", Replace or Skip.
- Files are **not objects**: they aren't in the object explorer and have no behaviors.
- **References:** a property can hold a file (`PropertyDefinition` gets a file hint, optionally limited to types). It is stored as
  `file:<id>`, so it survives a rename or move, and shown as the path with a **Choose…** button. A missing file shows a status, keeps
  its reference, and never stops the world from loading.

## 3. Saving, history and clean-up (41.3)

- Contents are written and flushed **before** the world JSON that names them is saved. A crash at any point leaves the old version
  whole; at worst there is an unused content file. Tests stop a save at each step.
- History versions stay JSON only, since they name hashes. Restoring one brings its files back.
- After each save, `Files/<world id>/index.json` gets a copy of the tree, so names survive the loss of the world file.
  **Recover files…** in the library window exports from such an index into a folder the user picks.
- **Duplicate** gives the copy its own folder, using hard links where possible and copies otherwise (with progress and Cancel).
  Moving a world to the trash leaves its contents alone; deleting it for good removes them.
- **Recycle bin:** deleting moves an entry there, with Restore, Delete for good and Empty. It is never emptied on its own, and it
  counts towards the size.
- **Clean-up** deletes a content file only if nothing names it: the current world, its apps, its recycle bin, **every** history
  version and kept original (§10), undo, and running app instances; and it is over 24 hours old. It runs when the world closes, and
  from the settings page. **If any of those can't be read, it deletes nothing** and says why.

## 4. Export and import (41.4)

- A world with no files exports as `.oworld.json`, as today. One with files exports as `.oworld.zip`: `world.json` and
  `files/<hash>`, streamed, already compressed media stored as is. The recycle bin and history are left out. State works as in Spec 32.
- App files do the same: `.oapp.json`, or `.oapp.zip` when the app has its own files (§9). The app library stores either.
- Import checks everything before anything is added: only the expected entry names, declared against actual sizes, a total cap and an
  entry count (as the xlsx reader does), every hash, and that every named content is present. A bad file is refused with the reason
  and leaves nothing behind. Imported worlds arrive untrusted, as now.
- An import over the limits is refused, and the message says which setting to raise.
- **Inline contents:** a file entry in the JSON may carry its contents (text, or base64) up to 256 KB. Import moves them to the store.
  Only samples and tests write this, so public samples stay plain, readable JSON.
- The world format becomes **version 6**. Older builds refuse it with the usual message. The app file format version goes up too.

## 5. Limits (41.5)

| Limit | Default |
|---|---|
| One file | 500 MB |
| One world (contents of the current tree and recycle bin) | 5 GB |
| Warning in the status bar and Files pane | 1 GB |
| Entries in a world | 20,000 |
| Opening in a text or table editor | 2 MB; larger files open read-only, first 2 MB shown |

- All are configurable in **Settings → World files**, for this computer. Defaults and allowed ranges are in one `WorldFileLimits` class.
- Past a limit, the write is refused with a clear message and nothing changes. A world already over a limit still opens; only
  additions are refused.
- The page also shows the open world's size, its largest files, the space used by old versions, **Clean up** and **Check files**.
- Full disk: the same rule. The write fails, the old contents stay, and the world is not marked saved.

## 6. File types (41.6)

An extension adds types with `builder.AddFileType(new FileTypeDefinition(…))`: a namespaced ID, a name, file extensions, an icon, and
optional parts:

- **New:** a template, which puts the type in the New menu.
- **Viewer** and **editor**, registered through the Avalonia SDK package like renderers.
- **Thumbnail**, made in the background and allowed to fail.

A viewer gets an `IFileContext`: name, type, size, a stream, read-only, and `Save` when writable. It never gets a path on the
computer. Spec 42 uses the same viewers for mounted files.

- The manifest lists `fileTypes` (ID, name, extensions), so a world can say "Needs the Music extension" without it. The SDK minor version goes up.
- The entry keeps its type ID. **A file whose extension is missing or switched off is kept unchanged**: it can be renamed, moved, copied and
  exported, and opening it says what is needed.
- When several types claim one file extension, a built-in type wins, then the first by ID. **Open with…** offers the others and can
  remember the choice.
- A viewer that throws shows an error in its place and never brings down the app.

## 7. Built-in types (41.7)

| Group | File extensions | Support |
|---|---|---|
| Text | txt, log, ini | Create, edit |
| Markdown | md | Create, edit, preview |
| Web | html, xml | Create, edit, today's safe preview for HTML |
| Data | json, yaml, yml, csv | Create, edit, JSON check and format; csv has **Open as table** (makes a table file) |
| Code | cs, sql, ps1, sh, css, js | Create, edit with highlighting where there is one. **Never run by opening** |
| Table | owtable | Today's typed table: create, edit |
| Images | png, jpg, jpeg, gif, bmp, webp | View with zoom and fit, thumbnail |
| Spreadsheet | owsheet | From the Spreadsheet extension; xlsx offers Import |
| Anything else | any | Store, move, copy, export |

- The editors are Spec 34's, moved to work on a file. Encoding (UTF-8, with or without a BOM; UTF-16) and line endings are kept.
- A file has **one** open model per world, shared by every editor and script, so two views never fight. Edits are written after a
  one-second pause, when the editor loses focus, and before a save. If a script changes a file that has unwritten typing, the editor asks
  **Load the new version** or **Keep mine**.
- The secret warning of Spec 34 applies to text files.

## 8. The explorer

**The Files pane (41.8)** is a dockable pane beside the object explorer:

- a folder tree, and a list or icons with name, type, size and modified, sortable; a path bar, Back, Forward and Up; search by name;
- New (folder and each type with a template), Rename, Cut, Copy, Paste, Duplicate, Delete, Recycle bin, Properties, multiple selection,
  and the usual keys (F2, Delete, Ctrl+C, Ctrl+X, Ctrl+V, Enter, Backspace);
- drag to move, Ctrl+drag to copy; **drag files and folders in from Windows** to import, or Import files… and Import folder…, with
  progress and Cancel. Import skips links and junctions and lists what it skipped. A cancelled import adds nothing;
- double-click opens the viewer or editor in a window, in every mode. Dragging an image or table file to the canvas adds an Image, or a
  Document with a grid, that uses it;
- the folder, view, sorting and widths are remembered per world, in state, like the object explorer. It stays quick with 20,000 files (virtualized).

The Files **extension** (Spec 7) keeps its ID and types, but its group is now shown as **Computer files**, so the two aren't mixed up.

**Edit in another program (41.9)**, for a file in the world:

- Writes a temporary copy, opens it in Windows' program for it, and brings each save back as a new version, until the user picks
  Finish editing or the world closes. A last change is picked up at closing. If the file also changed in the world, it asks which to keep.
- Only from a click, never from a script or behavior. **Refused for programs, scripts and shortcuts** (exe, com, bat, cmd, ps1, vbs, js, msi,
  lnk, url, hta, scr and the like, one list with a test). In an imported world it asks first, and the copy carries Windows' "from the internet" mark.
- Temporary copies are removed at closing, and leftovers at the next start.

**Export** writes files or whole folders with their real names to a folder the user picks, and never overwrites without asking.

**The File browser control (41.10)** puts the same view on a desktop or in an app: `folder` (where it starts and the highest it goes),
`view`, `allowEdit`, `fileTypes`, and events `SelectionChanged` and `FileOpened` with the file. It shares the pane's view model.

## 9. Scripts and apps

**The `Files` global (41.11)**, in the workspace and behaviors:

```csharp
Files.WriteText("/Notes/todo.md", "…");
var text = Files.ReadText("/Notes/todo.md");
foreach (var f in Files.List("/Notes", "*.md", recursive: true)) Print(f.Path);
Files.CreateFolder("/Reports"); Files.Move("/a.txt", "/Reports/a.txt"); Files.Delete("/old.txt");
using var stream = Files.OpenRead("/Music/song.mp3");
```

- Also `Exists`, `Get`, `Find`, `Copy`, `Rename`, `ReadBytes`, `WriteBytes`, `AppendText`, `ReadTable` and `WriteTable`, and async versions with a
  cancellation token. `WorldFile` has `Id`, `Path`, `Name`, `Type`, `Size`, `Modified` and `ReadOnly`. Errors say the path and the reason.
- Read-only on a file stops people, not scripts, as Spec 34 has it. Writes need a trusted world. Deleting goes to the recycle bin.
- **Events:** `FilesChanged` on the world root, with the paths, what happened, and `user` or `script`; batched to one per 100 ms. A
  handler's own writes don't raise it again without end: the 20-round stop of `Sheets` applies.
- **Bindings:** `{file:/Notes/todo.md}` shows a text file and follows changes. It is by path, so a rename breaks it, and it then says so.
  Completion offers paths in bindings and in `Files` calls.

**Apps (41.12).** This is a deliberate exception to the island rule (Spec 12 §6):

- `Files` in an app is **the world's** files. The App object's `filesAccess` is `full` (default), `read` or `none`. It is enforced in the object
  handed to the instance, not only in the UI, and covers the API, bindings, events, viewers and the File browser control.
- Changing it applies to running instances at once. It is shown in the App's inspector, when adding an app from the library or a file, and
  where an imported app's behaviors are turned on.
- **The app's own files** are stored in its app document and travel with it: its images, templates and documents. Scripts reach them as `App.Files`, and
  objects in an app can use files from either place (the reference says which). In a running instance, changes to them last until it
  closes, as with every object in an instance; lasting data goes in the world's files or `App.Store`.
- `Docs` in an app keeps meaning the app's own documents.
- Everything else about the island rule holds: no other objects, state or bindings cross. The tests that say so stay; new ones cover each access level.

## 10. Everything becomes a file

**Order within group E:** the kept original, its restore and the converter come first (tested on their own), then each kind of object switches over in the same commit as its
conversion. No commit may leave a build that opens an old world without its documents.

**Documents (41.13).** The Document object stays as a **link to a file**, so references, behaviors, forms, grids, charts and bindings keep working:

- It has a `file` reference. Its `content`, `columns` and `kind` are read from and written to the file, and are no longer saved in the object. They raise the
  same change notices as before, whoever changed the file. Table rows and column types are both kept in an `owtable` file.
- `Docs.Get`, `Docs.Set`, `Docs.Table`, `{doc:name.content}`, Clone and the Document editor work as before. The editor can also take a file directly.
- Creating a Document creates its file in `/Documents`. Deleting the object leaves the file and says so.
- Duplicating or cloning a Document copies its file, so the copy is independent, as it is today.

**Spreadsheets and images (41.14).** The Spreadsheet object links to an `owsheet` file (the same JSON as its `workbook` property) in the same way; `Sheets`, `{sheet:…}`,
ranges, charts and undo keep working. The old 25 MB cap stays. The Image control gets a `file` reference beside `path`. An existing `path` to the computer is
**not** converted by itself, as that would read the computer unasked; the object menu gets **Copy into world**.

**Existing worlds (41.15).**

- Opening a version 5 or older world converts it: documents to `/Documents/<name>`, workbooks to `/Spreadsheets/<name>`, clashes numbered. In apps, they become the app's own files.
- **The untouched original is kept first**, outside the ten rotating versions (`History/<world id>/original/`), and offered in Restore an earlier version as "Before files". If it
  can't be written, the world isn't converted and doesn't open, with the reason.
- Converting runs no code and doesn't change trust. It happens in memory and is saved in one go, so a crash means it simply runs again.
- Importing an old file, restoring an old version, and adding an old app convert the same way.

Objects, behaviors, shared code, workspace text, state, secrets and app definitions are not files.

## 11. Not included

Mounted folders (Spec 42), audio (Spec 43), per-folder app permissions, sharing contents between worlds, encryption, sync, searching
inside files, version history of single files, zip files as folders, PDF and Office viewers, and programs run from world files.

## 12. Checks

- Bytes in equal bytes out for every type, through save, reload, Duplicate, history, export and import.
- Stopping a save at each step loses nothing. Clean-up never removes anything still named, by each of the places in §3; a damaged history file stops it.
- Every bad name in §2 is refused; a zip with `../`, a wrong hash, a missing content or a bomb is refused whole.
- Limits, one byte under and over, leave data unchanged. A 100 MB file imports without being held in memory.
- Convert every sample and a world of each document kind: contents are identical, references, behaviors and bindings work, and "Before files" restores.
- App access: `full`, `read` and `none`, through each way in. `App.Files` changes don't outlive the instance or change the app.
- A fake extension's type: create, view, save; then without the extension: kept, exported, and back again.
- `samples/files.oworld.json`: folders with one of each built-in type and an app that keeps notes in the world's files.
- UI Automation walk (`scripts/uia-check-world-files.ps1`): create a folder and a file, edit, rename, delete, restore, reopen the world.
