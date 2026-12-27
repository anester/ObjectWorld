# Spec 38: Storing large content outside the world's JSON

**Status:** replaced 2026-12-27 by `docs/spec-0041-00-world-files.md`, which stores contents by hash beside the world. Never built; kept for its reasoning. **Don't build it.**
**Idea:** keep a world as readable JSON, but let big content (a large workbook, big documents) be saved and loaded in sections, so a small edit doesn't rewrite everything.

## 1. The problem, and why it isn't one yet

A save serializes the whole world to JSON on a background thread, writes a temporary file and moves it over the old one (`WorldFileStore`,
`AppLibrary`). Autosave runs about 3 s after a change. The sample worlds are 7 to 41 KB, so a save costs milliseconds.

It could cost real time once worlds hold a lot: Spec 37 allows a 25 MB workbook, Spec 34 allows 20 MB of documents. Typing in a large workbook would then
rewrite tens of MB every few seconds, and loading would read all of it at startup. No one has hit this, and the worst case is a slow save, never lost data.

A binary format for the whole world was considered and rejected for now: it loses readable diffs in the public repo and hand repair of a bad file, it
needs a journal to be as crash-safe as today's temp-file-and-move, and it touches persistence, export and import, history, the library and Duplicate.

| Task | State |
|---|---|
| 38.1 Measure: save and load time at the limits | Not started |
| 38.2 Decide the container (§3) with the numbers | Not started |
| 38.3 A section store behind one interface | Not started |
| 38.4 Move workbooks and big documents into it | Not started |
| 38.5 Export, import, library, history, Duplicate, checks | Not started |

## 2. Measure first (38.1)

Nothing else starts until these numbers exist, written into this spec:

- Time and memory to save and load: the largest sample world; a world with one 250,000-cell workbook (Spec 37, once it exists); a world with 20 MB of
  documents; both together. On the CI runner's two cores as well as this computer.
- How much of that is serializing, writing, and the temp-file move; and what the autosave does to typing while it runs.
- A decision line: "worth it above N MB" or "not worth it". If the numbers say not worth it, this spec is closed with that note.

## 3. The shape, if it is worth it

The world stays a JSON document. Large content moves into **sections** stored next to it, and the JSON holds a small reference instead of the text
(`"workbook": {"section": "…id…", "bytes": 1048576, "hash": "…"}`). Candidates for the container:

| Option | Reads a section | Writes a section | Crash safety | Notes |
|---|---|---|---|---|
| **SQLite file** (one table: id, bytes) | Yes | Yes, small row updates | Built in (journal) | Already used for state (Spec 29) and the bus. Not diffable, but only the big content is in it. |
| **Zip container** (`world.json` plus one entry per section, like xlsx) | Yes | Copies unchanged entries, rewrites changed ones | Temp-file-and-move as now | Simple, uses what .NET has. Still rewrites the whole zip file, though cheaply. |
| Sidecar folder of files | Yes | Yes | Per-file move | Easy to inspect; many files, and the world is no longer one file to copy around. |

My leaning, to be tested by 38.1: **zip first** when the single-file world and copy-anywhere matter most; **SQLite** if the numbers show whole-file
rewrites are still too slow. Either sits behind one interface (`ISectionStore`: `Read(id)`, `Write(id, bytes)`, `Delete(id)`, `Ids`), so the choice can be
swapped. Content small enough (say under 256 KB, to be set from 38.1) stays inline in the JSON, so small worlds are unchanged and still diffable.

## 4. Rules that must hold whichever container

- **One world is still one thing to the user:** a library entry, one file to copy, share and export, with sections inside it or travelling with it.
- **No data loss on a crash** at any point of a save, proved by tests that stop a save half-way.
- **History (every five minutes) and Duplicate** carry sections; history doesn't store a full copy of an unchanged section (references by hash).
- **Older builds refuse** a world with sections with a clear message (the version rule of Specs 34 and 37), and never rewrite it.
- **A reference that points at nothing** (a lost section) fails that one object with a reason, keeps its reference, and the rest of the world loads.
- **Hashes** check a section on load, so a damaged one is reported, not used.
- **Public sample worlds stay plain JSON**, inline, so they diff and read in the repo.
- **Scripts, bindings and apps see no change.** A section is storage, not an object, and the island rule (Spec 12 §6) is unaffected.

## 5. Not included

A binary format for the whole world, streaming content while it is edited (loading a window of rows from a section), compression tuning, encryption of
sections, and sharing a section between worlds.

## 6. Open questions (why this is not agreed)

1. Is the single-file world important enough to rule out the sidecar folder? (Sharing a world by one file is the current model.)
2. Zip or SQLite, once 38.1 has numbers? Does the library already want one SQLite file per world for state, so a section store could share it? State
   deliberately doesn't travel with the world (Spec 29 §4), and sections must, so they can't simply share the state database.
3. What size is "large" enough to leave inline (a number from 38.1)?
4. Does history keep sections per version, or share them by hash, and how long is a section kept after the object that held it is deleted?
5. Should Spec 34's documents and Spec 37's workbooks both move, or only workbooks to begin with?
6. Is a partial load (open the sheet, load the rows you see) wanted later, since it would change the section format?
