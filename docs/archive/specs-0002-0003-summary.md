# Specs 2 and 3: done

Finished 2026-12-04 by the scheduled autopilot runs. Each step is in `docs/autopilot-log.md`, with its
commit. The build is clean (warnings are errors), and all 14 test assemblies pass with nothing
skipped. Both UI Automation checks pass in the real app.

## Spec 2: controls (`docs/archive/spec-0002-00-controls.md`)

- **Controls (§3)**: date picker, image, hyperlink, group box, tabs, stat tile and list are new. The
  text box gained placeholder, multiline, read-only and `changeOn`; panels can scroll. Each control
  has a type in `BuiltInTypes`, a handle in `BuiltInHandles` and a view in `BuiltInViews` or
  `DataViews`, plus ribbon icons and tests.
- **Scrollable panels (§2)**: `scroll` (`none`/`vertical`/`horizontal`/`both`), runtime-only
  `scrollX`/`scrollY`, and `ScrollTo`. A selected child is scrolled into view.
- **Text box (§5)**: `changeOn` = `commit` (Enter or leaving the box) or `keystroke`. Older worlds
  are migrated to `keystroke`, which keeps their behavior.
- **Tests**: unit and headless tests. `scripts/uia-check-controls.ps1` passes 29 of 29 checks.
- **Bindings (§6)** were out of scope and were not done.

## Spec 3: run mode (`docs/archive/spec-0003-00-run-mode.md`)

- `ShellMode` Edit/Run in the main window. In run mode only the canvas shows, in interact mode,
  under a thin bar: the title, the trust state with a Trust button, Reload, and a ☰ menu (Open…,
  Safe mode, Secrets…, Messages, Edit this world, Exit).
- How to get there: F5 or View → Run mode, File → Run world…, and Esc to go back.
- **Command line**: `--run <title | ID | file>`, `--trust` and `--locked`. A file is imported into the
  library.
- **Saving**: run mode never writes the world.
- **Display**: `runScale` (`none`/`fit`/`fill-width`), a window size per world, and message toasts.
- **Tests**: `RunModeTests` and `scripts/uia-check-run-mode.ps1`, which passes 12 of 12 checks.

## Deviations

1. **The tab index is a geometry property.** The spec calls it "attached"; here it is an ordinary
   Int `tab` in the shared geometry properties. Every visual type has it, and older files get 0.
   The inspector shows it only for children of Tabs.
2. **The stat tile's default aggregate is `sum`.** With no column named, it uses the first numeric
   column (the first column for `first`). Values of 10,000 or more are shortened: 12.9K, 3.4M.
3. **Date-only values are stored at 00:00 UTC.** Every date-time is normalized to UTC when it is
   validated.
4. **Trust in run mode follows the library's rules.** A library world that is already trusted opens
   trusted. Reload keeps trust as long as the behavior code is unchanged, because the trust hash
   covers only behavior code, as Spec 1b defines it.
5. **Window sizes are stored in the settings file.** Run-mode sizes are kept by world ID in the
   user settings file (at most 200), not in the world.
6. **Toasts show warnings and errors.** They come from the world's diagnostics while it runs: at most
   3 at a time, each fading after 5 s. The ☰ menu's Messages lists the last 100.
7. **`--run` with an unknown world opens the editor.** It shows the error "No world titled '…' in your
   library, and no such file." and does not exit.
8. **The stat tile and list live in Core.** They are built-in types, so the `source` slot and the
   `data-source` capability moved to `BuiltInTypes`. `DataSources` refers to them there.
