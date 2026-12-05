# Spec 3: Run mode

**Status:** agreed 2026-12-04 as a starting point.
| Part | State |
|---|---|
| Command-line options `--run`, `--trust`, `--locked` (parsing) | Done |
| `runScale` world setting | Done |
| `ShellMode` Edit/Run: hidden editor UI, thin bar, F5/Esc, File → Run world… | Done |
| Starting with `--run` (library title or ID, or a file it imports), `--trust`, `--locked` | Done |
| Never writing the world in run mode; Reload | Done (trust is kept while the behavior code is unchanged, as Spec 1b defines trust) |
| Scaling (`none`, `fit`, `fill-width`) and window size per world | Done (sizes are kept per world ID in the settings file) |
| Message toasts | Done (warnings and errors from the world's diagnostics) |
| UI Automation check in the running app | Done (`scripts/uia-check-run-mode.ps1`) |

**Idea:** a way to open a world and just use it. Only the canvas is shown, in interact mode, with
just enough around it to open a world, trust it and leave.

## 1. Entering run mode

- **From the command line:** `ObjectWorld.Desktop --run world.oworld.json`, or `run.bat --run
  world.oworld.json`. The app starts straight in run mode.
- **From the editor:** **View → Run mode** (F5) switches the current world into run mode, and
  **Esc** or **F5** returns to the editor. The world stays loaded with its undo history and
  selection; this is a view change, not a reload.
- **Opening a file:** **File → Run world…** opens a file directly in run mode.
- **Later:** double-clicking a `.oworld.json` file needs an installer to register the file type.
  When that exists, double-clicking will open in run mode.

## 2. What's on screen

```
┌──────────────────────────────────────────────────────────────┐
│ Orders dashboard              [Trust]  ⟳  ☰                  │  thin bar (28px)
├──────────────────────────────────────────────────────────────┤
│                                                              │
│                         the desktop                          │
│                    (interact mode, no handles)               │
│                                                              │
└──────────────────────────────────────────────────────────────┘
```

- **Shown:**
  - The **thin bar**: the world's title (also the window title), the trust state, **Reload**
    (⟳), and a **☰** menu with Open…, Safe mode, Secrets…, Edit this world (back to the editor;
    hidden when locked, §4) and Exit.
  - **The desktop**, always in interact mode. Selection, drag handles and design input are off.
  - **Messages** for errors (a failed query, a missing secret) as small toasts in the bottom-right
    corner, which fade after a few seconds. Errors stay listed under ☰ → Messages.
- **Hidden:** the menu bar, both ribbons, the explorer and extension panels, the inspector, the
  developer pane and the status bar.

## 3. Trust

A world opened in run mode is **untrusted**, like any opened file. Its behaviors and auto-refresh
don't run until the user trusts it.

- The thin bar shows **"Untrusted: behaviors are off" [Trust]**, with the permissions warning as
  its tooltip. Trusting works as in the editor: for this session only.
- **Entering run mode from the editor** keeps the world's current trust.
- **`--trust`** on the command line trusts the world given with `--run`. It is meant for the user's
  own shortcuts to their own worlds; like `--trust-extension-folder`, the command line is the
  user's explicit choice. It is ignored without `--run`.
- **Safe mode** (from ☰) works as in the editor.

## 4. Locked run mode

`--run world.oworld.json --locked` hides *Edit this world* and *Open…* and turns Esc/F5 off, for a
screen that should only show one world.

- This is **not a security feature.** The user can still close the app and start it normally. It
  just keeps a casual user in the world.
- A locked window can still be closed, and Exit is still in the ☰ menu.

## 5. Sizing

The desktop has a designed `width` and `height`. A new world-level setting chooses how run mode
fits it to the window:

| `runScale` | Behavior |
|---|---|
| `none` (default) | Actual size, centered when the window is larger; scroll bars when smaller |
| `fit` | Scaled uniformly to fit the window, centered, never above 200% |
| `fill-width` | Scaled to the window width; scrolls vertically |

`runScale` is a property of the world root, so it's saved with the world and edited in the
inspector when nothing is selected (Spec 1 §4). Scaling is visual only: object coordinates and
sizes don't change.

The window size is remembered per world file, so run mode reopens a dashboard at the size it was
last used.

## 6. Saving

Run mode **never writes the world file.**

- Changes made while running are kept in memory only. That includes changes made by scripts and by
  user input, such as text typed into a text box.
- The unsaved-changes prompt is skipped in run mode.
- Autosave recovery files are off in run mode.
- **Switching back to the editor:** the in-memory changes are still there, and saving from the
  editor saves them like any other change.
- **Reload** discards in-memory changes and re-reads the file. It keeps trust for the session if
  the file's contents haven't changed, and asks again if they have.

## 7. Implementation notes

- **`ShellMode`** = `Edit | Run` on the main window's view model. Run mode collapses the Spec 1
  panes, hides the menu, ribbons and status bar, and forces `CanvasMode.Interact`.
  - The canvas keeps the same `WorldViewHost` and view instances, so switching back and forth is
    instant and keeps state.
- **New command-line options** are parsed in `StartupOptions`: `--run <world>`, `--trust` and
  `--locked`.
- **Scaling** uses a `LayoutTransformControl` around the desktop canvas.
- **Tests:**
  - run mode hides the editor UI and forces interact mode;
  - Esc and F5 switch back, unless locked;
  - opening untrusted shows Trust, and `--trust` trusts only with `--run`;
  - the file is never written;
  - Reload re-reads the file;
  - `runScale` modes work;
  - a UI Automation check in the running app.

## 8. Later

- Double-click file association (needs an installer).
- A separate small "player" build without the editor.
- Full-screen (F11) and kiosk options.
- A per-world "always open in run mode" flag, which needs a way back into the editor for the
  author, e.g. holding Shift while opening.
