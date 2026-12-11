# Specs 13 to 16: done

All four specs are implemented, tested, documented and committed. Every task table says Done; nothing is
deferred. The build has 0 warnings and the full suite is green. Each spec's UI Automation check passed in the real
app (`scripts/uia-check-shared-code.ps1`, `uia-check-bus.ps1`, `uia-check-taskbar.ps1`,
`uia-check-app-library.ps1`), always with scratch folders under `%TEMP%` and without touching the user's own
published copy.

## What was built

- **Spec 13, shared code and Variables:** code files on the world root (file format 4), compiled together into
  one in-memory library that is replaced after an edit (last good version kept), a Shared code explorer heading
  and editor tab with IntelliSense, the Variable object and `Vars`, trust covering shared code, a sample and
  help, and code library extensions (SDK 1.7). The spike found that a static field in a behavior *did* leak
  between app instances; mutable statics are now error OW0001 in behaviors and the workspace.
- **Spec 14, message bus:** Queue objects (message, standard and stream), `Bus.Publish`/`Bus.Subscribe`, a
  durable SQLite store under `--data`, `App.Store`, the Bus developer tab, limits (64 KB, 10,000 waiting, chain
  depth 8), trust and safe mode rules, sample and help.
- **Spec 15, taskbar:** the world's `taskbar` setting, `TaskbarView` (window buttons in opening order, click to
  raise/minimize/restore, right-click window menu, Start menu of the world's apps, clock), minimized windows
  going to the bar, a design-mode placeholder, help, and the Mini apps sample with the bar on.
- **Spec 16, sharing apps:** the `.oapp.json` app file, the `Apps` folder app library, Save to library (version
  raised on each save), Insert with a launcher (one undo step), Import and Export, and Update to version N (keeps
  launchers and window settings, asks first when the copy was edited, undoable). The world's shared code is copied
  into the saved app; secrets travel as names only; queues the code names are created on insert.

## Island rule

Only the message bus crosses between the world and an app. Tests cover that shared code and Variables don't
(Spec 13), that app storage doesn't (Spec 14), and that a saved app file holds none of its source world's
objects or Variables and an inserted app references nothing outside its own document (Spec 16).

## Choices where a spec was open, and deviations

- Spec 13: the extension SDK is 1.7 and a code library must declare 1.7 or later (the example said 1.5).
  DateTime, TimeSpan, Guid, enums and tuples of allowed types count as immutable statics.
- Spec 14: Retry puts a message at the end of its queue; in-flight messages are tracked in memory only;
  deleting a Queue object deletes its stored messages without a second question (undo restores the object, not
  the messages).
- Spec 15: the bar polls every 300 ms as well as listening to changes; windows nested inside an app instance's
  desktop aren't listed.
- Spec 16: there is no App menu, so "App → Save to library" is the App's inspector action and "Insert → Apps →
  From library…" is the ribbon's **World → App library…**; Import in the library window adds to the library, and
  inserting is a second step; importing a version the library already has (or an older one) is refused; the
  library's `apps.json` records whether this machine saved an app (its behaviors stay on) or it was imported
  (they arrive off); the "was edited" fingerprint ignores revisions, behavior on/off and the app's own code files.
- Every new built-in property (`taskbar`, `libraryId`, `libraryVersion`, `libraryHash`) shows up in regenerated
  sample files with its default; older worlds load unchanged.
