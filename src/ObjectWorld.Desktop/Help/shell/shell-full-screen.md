---
id: shell/full-screen
path: The shell
keywords: full screen, fullscreen, f11, view menu, kiosk, presentation, run bar, stretch
order: 95
---
# Full screen

**View → Full screen** (F11) gives the whole monitor the window is on to ObjectWorld. F11 again
returns to the window you had, normal (same size and position) or maximized. It works in the editor
and in run mode, and never changes the mode, the canvas mode or the selection.

- **In the editor** the menu, ribbons, panes and status bar stay; only the title bar and taskbar
  go. Collapse panes (View menu, Ctrl+1, Ctrl+2, Ctrl+3) for more room.
- **In run mode** only the desktop shows. The thin run bar hides itself: rest the pointer at the top
  edge of the screen, or press **Alt** to open ☰, and it slides in; it hides again a second after
  the pointer leaves it. ☰ → Full screen also toggles full screen.
- **Esc** in full screen run mode leaves full screen first; a second Esc leaves run mode.
- **Locked run mode** (`--locked`): Esc and F11 do nothing, so a kiosk screen stays full screen.
  ☰ → Exit and closing the window still work.
- Run mode remembers per world whether it was left in full screen; the editor remembers its own.
  `--run <world> --fullscreen` starts in full screen.

To have the desktop fill the screen rather than stay at its designed size, set the world's
`desktopSize` to `stretch` (see [World settings](help:types/world) and
[Desktop](help:types/desktop)).
