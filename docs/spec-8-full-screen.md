# Spec 8: Full screen and a stretching desktop

**Status:** agreed 2026-12-09.
**Idea:** F11 gives the whole screen to the app, and a world can choose to have its desktop fill
whatever space it's given instead of staying at its designed size. Picks up the "Full-screen (F11)"
item from Spec 3 §8.

| Task | State |
|---|---|
| 8.1 Full screen (F11) in the editor and in run mode | Not started |
| 8.2 The run bar in full screen: auto-hide, Esc order | Not started |
| 8.3 `desktopSize = stretch`: the desktop fills the canvas | Not started |
| 8.4 `--fullscreen` and remembering full screen per world in run mode | Not started |
| 8.5 Tests, help, UI Automation check | Not started |

## 1. Full screen (8.1)

- **View → Full screen** (F11) toggles `WindowState.FullScreen`. It works in both shell modes, and
  toggling it never changes the shell mode, canvas mode or selection.
- Leaving full screen returns to the state the window had before: normal (with the same size and
  position) or maximized. The saved window size and position (`ShellLayout`) are never the full
  screen bounds.
- **In the editor:** the menu bar, ribbons, panes and status bar stay. Full screen only takes away
  the title bar and the taskbar. The panes can still be collapsed as today to give the canvas more
  room.
- **In run mode:** only the desktop and the thin run bar (§2) are shown.
- **Multiple monitors:** full screen uses the monitor the window is on.

## 2. Run mode in full screen (8.2)

- The thin run bar **auto-hides**. It slides in when the pointer rests at the top edge of the
  screen for 300 ms, or when the ☰ menu is opened with Alt, and hides again 1 s after the pointer
  leaves it. Toasts still show in the bottom-right corner.
- **Esc** leaves full screen first. A second Esc leaves run mode as today (Spec 3 §1).
- **Locked run mode** (`--locked`): Esc and F11 do nothing, so a kiosk screen stays full screen.
  Exit is still in ☰, and closing the window still works. This is still not a security feature.

## 3. The desktop can stretch (8.3)

Today the desktop is always its designed `width` × `height` (1600 × 1000 by default), and run mode
can only scale it (`runScale`).

A new world setting, `desktopSize`, on the world root next to `runScale`:

| `desktopSize` | Behavior |
|---|---|
| `fixed` (default; every existing world) | Today's behavior: the designed size, scaled in run mode by `runScale` |
| `stretch` | The desktop's actual size is the size of the canvas viewport, in every mode |

With `stretch`:

- The desktop's **actual size** is the viewport size, but never smaller than `minWidth` ×
  `minHeight` (new desktop properties, default 800 × 600). Below that the canvas scrolls.
- The stored `width` and `height` are not changed by resizing the window, so stretching never
  makes the world dirty. The inspector shows them as "Designed size" and they are used only when
  `desktopSize` is switched back to `fixed`.
- `runScale` doesn't apply (the inspector disables it with the hint "Not used while the desktop
  stretches").
- The actual size is runtime-only state on the desktop, readable by scripts as
  `Desktop.ActualWidth` and `Desktop.ActualHeight`. The desktop gets a **`Resized`** slot, raised
  after the size settles (debounced to 150 ms), with `Event.Data` = `{ width, height }`.
- Objects positioned with `x`/`y` stay where they are; the extra space is simply more room. To make
  objects follow the edges, dock them (Spec 9). Stretching and docking are meant to be used
  together.
- **In the editor:** the canvas shows the stretched desktop too, so the author sees the layout as it
  will run. Resizing a pane resizes the desktop.

## 4. Command line and memory (8.4)

- `--fullscreen` with `--run` starts in full screen. It is ignored without `--run`, like `--trust`.
- Run mode remembers per world whether it was last left in full screen, next to the window size it
  already remembers (`ShellLayout.RunWindowSizes` gains a `fullScreen` flag). The editor's own full
  screen state is remembered once, in `ShellLayout`.

## 5. Tests and help (8.5)

- **Unit tests:**
  - F11 toggles full screen and restores normal or maximized, with the saved size untouched;
  - Esc order in run mode, and locked run mode ignoring Esc and F11;
  - the run bar's auto-hide timing, with a fake `TimeProvider`;
  - `desktopSize = stretch`: the actual size follows the viewport, the minimum size, the world not
    becoming dirty, `Resized` being debounced, `runScale` being ignored;
  - `--fullscreen` parsing and the per-world memory;
  - an old world file loads as `fixed`.
- **Help:** the View menu topic and the desktop and world reference topics.
- **UI Automation** (`scripts/uia-check-full-screen.ps1`): start with `--run <sample> --fullscreen`,
  check the window covers the monitor and the desktop's actual size matches it, invoke the menu's
  full screen toggle, and check the window is restored.

## 6. Later

- Kiosk options: no Exit menu, a PIN to leave.
- A "presentation" key that also collapses the editor panes in one step.
