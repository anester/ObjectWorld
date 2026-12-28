# Specs 41, 44, 42 and 43: done

All four are built, pushed and green on GitHub. The last full run here: 2,957 tests pass, 0 fail, and 57 skip, because they need a
database server, Redis, Docker or a cluster. Details, commits and every choice are in [autopilot-log.md](autopilot-log.md) from 2026-12-27 on.

## What was built

- **Spec 41, files in a world.** Every world has files and folders of its own, saved and exported with it. There is a Files pane, a File browser control,
  file types from extensions, editors, editing in another program, a `Files` global, and `filesAccess` for apps. Documents and spreadsheets are now
  files, and older worlds are converted when they are opened. The original is kept as "Before files" in the history.
- **Spec 44, data pages.** Read-only connections check every query before it is sent. Data maps (`.owdatamap`) describe a database, the Record explorer looks
  into it, and New data page makes a page for an investigation or for one table. A Connection bar switches between databases.
- **Spec 42, mounted folders.** *On this computer* in the Files pane is for your own folders. A world or app can ask for a folder by name, also as a
  requirement. Scripts read it with `Mounts["…"]`, and Test mounts shows how they do with other people's folders.
- **Spec 43, music.** Audio files as file types, decoders, `Playlist`, the Music player control, a player window for the Files pane, and the sample "Music".

The extension SDK went from 1.9 to 1.16.

## Good to know before you use it

- Worlds are saved in format 6. An older build of ObjectWorld can't open them.
- Read-only connections don't call procedures any more unless `allowProcedures` is on. A write is refused instead of rolled back.
- A read-only query on SQL Server is refused for words such as `EXEC` or `COMMIT` anywhere, so a column with such a name needs quotes.

## Deferred, or not done

- Contents left by a crash in the middle of Duplicate or an import are never removed.
- Nothing that needs a server was run: neither PostgreSQL nor SQL Server has seen the code of Spec 44.
- FLAC, AAC, ALAC and WMA need Windows' own decoders. ALAC has no test at all.
- Fragmented MP4 is refused. Some unusual but valid m4a files may be refused too: Windows' MP4 reader can crash the whole app on damaged files, so
  their structure is checked first. That check is a guard, not a proof.
- When Windows' decoder hangs on a damaged file, the player gives up after 10 seconds, but the waiting thread stays behind until the app closes.
- In the Music sample, saved playlists can be added and replaced, but not removed.
- Specs 21 and 38 were not touched.

## Deviations from the specs

- 41: an Image shows a file of the world with `worldFile`, because `file` was already taken.
- 44: the grids of a data page read from *Record rows* objects, not from queries with bound parameters, because bound keys would be saved with the world.
- 42: a declared folder is chosen under **Mounts** in the Files pane, not in the settings dialog. Test mounts is in the View menu, because there is no Run menu.
- 42: `--mount` goes for the mounts of a world, not for those of apps.
- 43: the player also has `muted` (not saved) and `showControls`. Paths in a playlist file must be whole paths of the world.
- 43: the Music app runs once at a time, and keeps what a search found in `App.Store`, because saved properties refuse references into a mount.

## Seen once, not explained

- `ChoiceSourceTests.Dropdown_KeepsItsSelection…` failed in one run, in the set-up of the test framework, and never again.
- One full run hung after every test had ended; the project it was at passed by itself.

## To check by hand

**Only tested against fakes or headless**

- Spec 44 on real servers: `ReadOnly_WritesNeverPersist`, `SqlServerConformanceTests` and `PostgresConformanceTests` (set `OBJECTWORLD_TEST_MSSQL` and
  `OBJECTWORLD_TEST_POSTGRES`, or start Docker); the sample `data-page` on both; Cancel on the server; Show SQL pasted into each tool; a large schema; speed and locks.
- Opening a file of a world in a real other program, and saving it there.
- A **copy** of one of your own older worlds: open it, look at its documents and spreadsheets, then restore "Before files".
- The real folder dialog of *Choose folder…*, `PickAsync` in the running app, an unplugged drive with Try again, and a dead network drive.
- Music: real sound in every format, mono Ogg Vorbis, FLAC and m4a from other encoders, ALAC, seeking, unplugging headphones or the drive while it plays, changing the
  default device, and long playlists. Sound through Windows was only run with silence.
- Dragging: from Windows, inside the Files pane, from Mounts, and to the desktop and the inspector. A big import with Cancel.

**How it looks**

- 41: the Files pane, icons and thumbnails, file windows and editors, pictures and zoom, the File browser, the World files settings.
- 44: the schema panel, the map editor, the Record explorer, the New data page window, the Table view, and the Connection bar with its colours.
- 42: both folder sections, the dialog for required folders, the pick dialog, the bar of Test mounts, and the "Depends on this computer" note.
- 43: the player, its compact form, the player window (opened only by headless tests), and the playlist editor.

The walks `scripts/uia-check-world-files.ps1`, `uia-check-mounts.ps1` and `uia-check-music.ps1` passed in the real app, with scratch folders.
