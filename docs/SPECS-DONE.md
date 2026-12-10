# Specs 8 to 12: done

Finished 2026-12-09 by the scheduled autopilot runs. Each step is in `docs/autopilot-log.md`, with
its commit. The build is clean (warnings are errors) and every test assembly passes. The only
skipped tests are the SQL and Redis integration tests, which need the k3s test databases and were
skipped before this work too. Every spec's UI Automation check passed in the real app when its spec
was finished, with a scratch library and settings under %TEMP%. Nothing was pushed. Nothing in
Specs 8 to 12 was deferred.

## Spec 8: full screen and the stretching desktop

- F11 and ☰ → Full screen, in the editor and run mode, with an auto-hiding run bar, `--fullscreen`,
  and full screen remembered per world.
- `desktopSize = stretch`, with `minWidth`/`minHeight` and the desktop's `Resized` slot, which is
  raised in interact mode only.
- `scripts/uia-check-full-screen.ps1`: 7 of 7.

## Spec 9: docking

- `dock`, `margin` and `padding` in every container; `DockLayout` is a pure, tested function.
- Deviations: a `center` object has one corner handle that resizes symmetrically, not four; the App
  layout sample uses a Panel where the spec had a data grid, so it needs no extension.
- `scripts/uia-check-docking.ps1`: 9 of 9.

## Spec 10: the Window container

- Title bar, move, resize, minimize to desktop icons, maximize, close with a cancellable `Closing`.
- Deviations:
  - Avalonia has no Window or Transform automation providers, so a window's state is a ValuePattern.
  - The Alt+Space menu has no keyboard Move or Size.
  - The Desktop sample lists orders in a note, not a data grid.
  - An extra `restoreState` property remembers what a minimized window restores to.
  - A script's `Close()` applies `closeAction` directly, without raising `Closing`.
- `scripts/uia-check-window.ps1`: 10 of 10.

## Spec 11: the browser

- `extensions/ObjectWorld.Extensions.Browser` on WebView2 (`Microsoft.Web.WebView2`, BSD-3-Clause),
  with the trust gate, blocked downloads, pop-ups in the same control and `--browser-data`.
- Deviations: the sample's bookmarks are a Radio group; the snapshot swap applies to Windows painted
  over the browser, not to every overlapping object.
- `scripts/uia-check-browser.ps1`: 10 of 10, loopback pages only.

## Spec 12: apps

- The `app` type holding its own world (file format 3), the app editor, the App launcher, instance
  windows, the `App` script global, limits, trust and safe mode, the Mini apps sample and help.
- Isolation is structural (each instance is its own `WorldRuntime`), with the §6 proofs in
  `tests/ObjectWorld.Hosting.Tests/AppHostTests.cs`.
- Trust covers the behaviors inside apps, and pasting an app from another world disables them.
- `ObjectWorld.Hosting` now references `ObjectWorld.Scripting`, because `AppHost` creates a
  scripting session per instance.
- Deviations: the UI Automation check closes a window through ValuePattern; in the app editor `App`
  is a stand-in whose window methods only log.
- `scripts/uia-check-apps.ps1`: 7 of 7.

## Worth a look by hand

Headless tests and UI Automation don't cover how these feel with a mouse:

- dragging and resizing app instance windows, including over a launch target inside a panel;
- double-clicking launchers, and where new windows and minimized icons land in a crowded world;
- Ctrl+F4, Alt+Space and Ctrl+Tab with instance windows open next to the world's own windows.
