# Spec 1b: World library

**Status:** implemented 2026-12-04.

Implemented in:

- `WorldLibrary` (Persistence);
- `DocumentViewModel` and `LibraryViewModel` / `LibraryWindow` (Desktop);
- the File menu and World ribbon group in `MainWindow`;
- `--library` in `Program`.

Tests are in `Persistence.Tests/WorldLibraryTests`, `Desktop.Tests/DocumentTests` and
`Desktop.Tests/LibraryDialogTests`.

A drive root is refused as a library folder. The only built-in sample so far is the counter.
**Idea:** the app keeps all your worlds in one library folder. You never choose where to save:
worlds are created there, save themselves, and come and go through import and export. Loose files
are no longer opened directly.

## 1. Decisions

| # | Question | Decision |
|---|---|---|
| 1 | Where does the library live? | `Documents\ObjectWorld`: visible in Explorer and covered by OneDrive or File History backups. A setting can move it. |
| 2 | Trust | Each library world's trust is stored, so you never re-trust your own worlds. Worlds you create are trusted. Imported worlds start untrusted until you trust them once. |
| 3 | Delete | Deleting moves a world to a **Trash** you can restore from. Trash also offers **Delete permanently** and **Empty trash**. |
| 4 | Loose files | Not opened directly any more. **Import** brings a file into the library (untrusted), and **Export** writes a copy out. |
| 5 | Samples | "Open sample world" opens the library's copy of that sample, creating it the first time. A new copy is made only if you renamed the existing one. |

## 2. Layout on disk

```
Documents\ObjectWorld\
  library.json                     index: titles, dates, trust, origin (rebuilt from the files if lost)
  Worlds\<world id>.oworld.json    one file per world, in the normal world format
  History\<world id>\<utc>.oworld.json   earlier versions, up to 10 per world
  Trash\<world id>.oworld.json     deleted worlds, restorable
```

- **Files are named by world ID, not title.** Renaming never moves or breaks a file, and two worlds
  can share a title. The library shows and searches titles, and Export names its file after the
  title.
- **The title** is the world root's `title` property. It's edited in the inspector (world settings)
  or with Rename in the library dialog.
- **`library.json`** holds, per world: ID, title (cached), created, last opened, last saved, origin
  (`created`, `imported`, `sample:<name>` or `duplicate`), trusted, the behavior hash at trust time,
  and whether it's in the trash.
  - The index is a cache, not the truth. A missing or corrupt index is rebuilt from the world files,
    with everything untrusted, and the rebuild is logged.
- **Moving the library:** the setting is `libraryPath` in `settings.json`. Changing it takes effect
  on restart, and nothing is moved automatically.

## 3. Lifecycle

- **New world** (File → New, Ctrl+N) creates "Untitled world" (then "Untitled world 2", …) in the
  library, saves it at once, trusts it and opens it.
  - **Empty worlds are discarded:** a world that is still untitled and empty when you leave it, by
    switching worlds or closing the app, is removed permanently. Trying New doesn't litter the
    library.
- **Startup** reopens the world you used last. When the library is empty, it creates a new world.
- **Autosave:**
  - A change that would be saved (not runtime-only status) starts a 3-second countdown. Further
    changes restart it, and when it ends the world is written.
  - Leaving a world (switching, closing the app) saves at once.
  - **Ctrl+S** saves now. Mostly reassurance.
  - Saving writes to a temporary file and then replaces the original, so a crash never leaves half
    a file.
  - A failed save (disk full, file locked) keeps the change in memory, shows an error in the status
    bar and retries on the next change or on Ctrl+S.
- **No more unsaved-changes prompts.** The window title shows the world's title, and the status bar
  shows "Saved", "Saving…" or "Not saved: <reason>".
- **History:** before a save overwrites the file, the previous version is copied to `History` if the
  newest history entry is more than 5 minutes old. Only the latest 10 are kept.
  - **Restore an earlier version…** (File menu) lists them by time and opens the chosen one as the
    current version. The version being replaced goes into History too.
  - Undo covers mistakes within a session; history covers "what did this look like this morning".
- **The old recovery autosave files** (`DocumentOptions.RecoveryDirectory`) are no longer needed and
  are removed. Autosave replaces them.

## 4. Trust

- **Created, duplicated and sample worlds** are trusted. Trust is stored in the index with a hash of
  all behavior source code at that moment.
- **Imported worlds** are untrusted. The banner offers **Trust this world**; once trusted, it stays
  trusted.
- **Opening a world:** it is trusted when its stored trust is set and the current behavior hash
  matches the stored one.
  - **Edits in the app** refresh the stored hash on each save while the world is trusted, so your
    own changes never cost trust.
  - **Edits outside the app** change behavior code the app didn't write, so the world opens
    untrusted again. The banner says why: "Its behavior code changed outside ObjectWorld."
- **Safe mode** works as today. Trust is no longer per session for library worlds.

## 5. Menus and dialogs

**File menu:**

| Item | |
|---|---|
| New world (Ctrl+N) | §3 |
| Open world… (Ctrl+O) | The library dialog |
| Recent worlds ▸ | The last 10 opened, newest first, excluding the current one |
| Duplicate world | A copy named "<title> copy", trusted if the original is, which then opens |
| Rename world… | Edits the title |
| Restore an earlier version… | §3 |
| Import world… | Picks a `.oworld.json` file, copies it into the library untrusted, and opens it |
| Export world… | Saves a copy of the current world to a file named after its title |
| Open sample world ▸ | Samples, §6 |
| Save now (Ctrl+S) | §3 |
| Exit | |

"Open…", "Save as…", "Open in safe mode…", "Open backup" and "Open recovery file" are removed.
Safe mode stays in the Mode group and the `--safe-mode` flag.

**The library dialog (Open world…):**

```
┌ Worlds ─────────────────────────────────────────────────────────────┐
│ [Search worlds…                    ]          [Worlds] [Trash (3)]  │
├─────────────────────────────────────────────────────────────────────┤
│ Orders dashboard          opened 10 min ago · 14 objects · trusted   │
│ Redis monitor             opened yesterday  · 6 objects  · trusted   │
│ Vendor report (imported)  opened 3 days ago · 9 objects  · untrusted │
├─────────────────────────────────────────────────────────────────────┤
│ [Open] [Rename] [Duplicate] [Export…] [Delete]        [Import…]     │
└─────────────────────────────────────────────────────────────────────┘
```

- **Search** matches title, case-insensitively, as you type. The list is sorted by last opened.
- **Opening:** double-click or Enter opens the selected world.
- **Delete** moves the world to Trash. Deleting the currently open world switches to the most recent
  other world, or a new one.
- **The Trash tab** lists deleted worlds with their deletion time and offers **Restore**, **Delete
  permanently** (with a confirmation) and **Empty trash** (with a confirmation).
  - Restoring puts the world back with its trust as it was.

## 6. Samples

- Each sample has a key (`counter`, `orders`) and a title.
- "Open sample world ▸ Orders" looks for a library world with origin `sample:orders`:
  - **found, and its title is still the sample's title** (even if trashed, which restores it): open
    it;
  - **otherwise** (never created, or you renamed it): create a fresh copy from the built-in sample,
    trusted, and open it.

## 7. Command line

- `ObjectWorld.Desktop <file>.oworld.json` imports the file into the library (untrusted) and opens
  it, instead of opening it loose.
- `--safe-mode` is unchanged.
- `--library <dir>` uses a different library folder, for tests and experiments. `run.bat` doesn't
  pass it.
- Spec 3's `--run` will take a library world's title or ID, or a file (which it imports).

## 8. Out of scope

- Several ObjectWorld instances on the same library at once. The last save wins, and saving notices
  a file that changed underneath it and logs a warning.
- Folders or tags inside the library.
- Syncing or sharing beyond what the folder's own backup does.
- Encrypting world files. Secrets are already never stored in them.

## 9. Implementation

1. **`WorldLibrary`** (Persistence):
   - paths and the index (load, rebuild, save);
   - list, create, save (atomic, with history), rename, duplicate;
   - trash, restore, delete permanently, empty trash;
   - import, export;
   - behavior hashing and trust;
   - unit tests against a temporary folder.
2. **Documents:** `DocumentViewModel` reworked around a library entry.
   - The current world has a library ID.
   - An autosave timer (`TimeProvider`, so tests control it) and save on leave.
   - Startup reopens the last world.
   - Discard the empty untitled world.
   - Samples by key.
   - Trust taken from the library.
3. **UI:** the File menu, recent worlds, the library dialog with search and trash, Restore an
   earlier version, and the "Saved / Saving… / Not saved" status.
4. **Docs, tests, and a check in the running app** through UI Automation, against a temporary
   library (`--library`), never your real one.
