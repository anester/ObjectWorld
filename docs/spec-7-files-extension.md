# Spec 7: Files & folders extension

**Status:** agreed 2026-12-06. **Read-only.** The main use is pointing worlds at images and data files
on the local machine.

| Task | State |
|---|---|
| 7.1 Path hints and a Browse… button in the inspector | Not started |
| 7.2 Extension project, manifest, the File type and its handle | Not started |
| 7.3 The Folder type, its handle, and the folder as a data source | Not started |
| 7.4 A CSV or JSON file as a data source | Not started |
| 7.5 Watching for changes | Not started |
| 7.6 Image control can use a File object | Not started |
| 7.7 Sample, help text, UI Automation check | Not started |

## 1. The extension

- **Project:** `extensions/ObjectWorld.Extensions.Files`, built like the other extensions, with
  `packages.lock.json`, tests in their own test project, and the same SDK version.
- **Manifest:** ID `objectworld.files`, `"uses": ["filesystem"]`, with types `files.file` and
  `files.folder`. Category *Files*. They are neither connections nor queries, so the explorer lists
  them under **Other**, and the ribbon shows them in a **Files** group (by category, through
  `RibbonGroups`).
- **Never writes, deletes or moves anything.** There are no write APIs at all in this version.

## 2. Path hints in the inspector (7.1)

- `PropertyDefinition` gains `PathHint` = `None | File | Folder` (String properties only, like
  `Multiline`), plus optional `FileFilter` (e.g. `Images|*.png;*.jpg;*.gif;*.bmp;*.webp`).
- The inspector shows a **Browse…** button next to such properties. It opens the Windows file or
  folder dialog through `IDialogService`, which gets a folder picker if it lacks one.
- The built-in Image's `path` uses `PathHint.File` with the image filter.

## 3. Paths

- **Any path on the machine** is allowed. There's no allow-list.
- **Environment variables** such as `%USERPROFILE%` and `%ONEDRIVE%` are expanded when the path is
  used, and stored as typed, so a world can move between machines.
- **Relative paths** are refused with a validation message. A library world lives in
  `Documents\ObjectWorld\Worlds`, so "relative to the world" means nothing useful.
- **Missing files and folders** aren't an error at design time. They show as a status (`Exists`
  false, a status line in the inspector).

## 4. Trust

An imported world arrives untrusted. Until it's trusted:
- the File and Folder runtimes don't touch the disk: no reads, no listing, no watching;
- the inspector shows "Not read: trust this world to read files".

This uses the same gate as the other extensions' runtimes, and safe mode blocks them the same way.

## 5. File (`files.file`) (7.2)

| Property | Kind | Notes |
|---|---|---|
| `path` | String, `PathHint.File` | |
| `encoding` | String, `OneOf("utf-8", "utf-16", "latin1", "ascii")` | default `utf-8`; BOMs win |
| `watch` | Bool | default false (§8) |
| `format` | String, `OneOf("auto", "csv", "json", "text")` | default `auto` (by extension); see §7 |
| `exists`, `size`, `modified` | runtime-only status | refreshed on open, on Refresh and on change |

**Script handle `FileObject`:**
- properties: `Path` (expanded), `Exists`, `Size`, `Modified` (UTC), `Name`, `Extension`;
- methods: `ReadText()`, `ReadLines()`, `ReadBytes()` and async versions with a cancellation token.

**Limits:**
- Each read is capped at **50 MB**; beyond that it throws with a clear message.
- **Locked files:** a file another program holds locked is read with `FileShare.ReadWrite`. If that
  still fails, it reports an error rather than hanging.

**Inspector actions:** Refresh, and **Open in Explorer**, which shows the file in Windows Explorer.
That action only runs from the user's click, never from a script.

## 6. Folder (`files.folder`) (7.3)

| Property | Kind | Notes |
|---|---|---|
| `path` | String, `PathHint.Folder` | |
| `pattern` | String | default `*`; several patterns separated by `;`, e.g. `*.png;*.jpg` |
| `recursive` | Bool | default false |
| `includeFolders` | Bool | default false |
| `maxItems` | Int | default 5,000, range 1–100,000; the listing stops there and says so |
| `watch` | Bool | default false |
| `autoRun`, `refreshSec` | the standard `DataSources.AutoRefreshProperties` | |

- It's a **data source** (`data-source` capability, `IRefreshable`). Its result has the columns
  `name`, `path`, `folder` (relative to the root), `extension`, `size`, `modified` (UTC) and
  `isFolder`. A grid, list or stat tile can show it directly ("how many CSVs are in Drop").
- **Script handle `FolderObject`:**
  - `Path`, `Exists`;
  - `Files(pattern = null, recursive = null)` and `Folders()`, which return lightweight entries;
  - `File(name)`, which returns a read-only file accessor with the same read methods as `FileObject`.
- Hidden and system files are skipped. So are reparse points (junctions), so a recursive listing
  can't loop.

## 7. A file as a data source (7.4)

A File also has the `data-source` capability. When its format (explicit, or `auto` by extension) is
**csv** or **json**, it publishes a table:

- **CSV:**
  - The first row is the header. The parser is RFC 4180 (quotes, escaped quotes, newlines inside
    quotes); write it in the extension and don't add a package.
  - Settings: the `delimiter` property (default `,`; `auto` sniffs `,`, `;` or tab) and `hasHeader`
    (default true; without one, columns are `column1…`).
  - **Types:** a column whose values all parse as numbers (invariant culture) becomes Double, and
    one that all parse as ISO dates becomes DateTime; everything else is text. Empty cells are
    null.
- **JSON:** an array of objects becomes rows. This reuses the HTTP extension's JSON-to-table rules
  if they can be shared without a dependency between the two extensions; otherwise copy the small
  part needed. An object or a scalar is shown as one row.
- **text:** a single `line` column.
- **Refresh:** it re-reads on Refresh, on open (`autoRun`) and on `refreshSec`, and on change when
  `watch` is on. The 50 MB cap applies, and so does a 100,000-row cap (it stops and says so).

## 8. Watching (7.5)

- With `watch` on (and the world trusted), a `FileSystemWatcher` watches the path. Events are
  debounced to 500 ms.
- **Then:** the status properties update, data sources re-publish, and the object's **`Changed`**
  behavior slot runs with `Event.Data` = a map `{ path, change }`. `change` is `created`, `changed`,
  `deleted` or `renamed`.
- **Limits:** at most 64 watchers per world. Beyond that, `watch` reports an error status.
- **Cleanup:** watchers are disposed with the runtime, i.e. when the object is deleted, the world
  closes, or `watch` is turned off.

## 9. Image control and File objects (7.6)

The Image control gets an optional `file` reference slot (target type `files.file`). When it's set,
the image shows that File's path and reloads when the File reports a change. Otherwise `path` works
exactly as today.

## 10. Tests and sample (7.7)

- **Unit tests:**
  - CSV parsing (quotes, embedded newlines, delimiters, type inference, the caps);
  - JSON to table;
  - path validation (relative refused, variables expanded);
  - listing with patterns, recursion, `maxItems` and junction skipping;
  - the watcher debounce;
  - untrusted worlds never touch the disk (a fake file system or a counter proves it).
- **Test files:** all under `%TEMP%`, created and deleted by the tests.
- **Sample:** a small "Photo folder" world with a Folder, a List of its files, and an Image that
  shows the selected file. It's added to the samples list like the others.
- **Help:** topics for both types, which Spec 5 picks up.
- **UI Automation** (`scripts/uia-check-files.ps1`): open the sample with a `%TEMP%` folder of test
  images, select a row, and check that the image changes.
