---
id: shell/library
path: The shell
keywords: library, trash, versions, history, restore, import, export, duplicate, recent, samples
order: 60
---
# The library

All worlds live in `Documents\ObjectWorld`. Each one is a JSON file, `Worlds\<world id>.oworld.json`.

- **Open world…** (Ctrl+O) lists your worlds with search. Open, Rename, Duplicate, Export and Delete
  are available from the list. **File → Recent worlds** lists the last 10.
- **Trash:** Delete moves a world to the Trash tab, where you can restore it, delete it for good, or
  empty the trash.
- **Versions:** up to 10 earlier versions per world are kept, at least 5 minutes apart. Get one back
  with **File → Restore an earlier version…**. A world from before version 6 of the format, whose documents
  became files, also has **Before files**: the world exactly as it was. That one is never replaced by newer ones.
- **Import world…** copies a `.oworld.json` file into the library; imported worlds start untrusted.
  **Export world…** writes a copy anywhere you like. Loose files are never opened in place.
- **Samples:** File → Open sample world opens the library's copy of a sample. A fresh copy is only
  made if you renamed yours.

Saves are atomic, and opening a world never runs code. Types and properties from a newer version are
kept read-only and saved back unchanged.
