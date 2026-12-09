---
id: shell/run-mode
path: The shell
keywords: run mode, f5, dashboard, toast, messages, reload, locked, runscale, fit
order: 90
---
# Run mode

Run mode shows only the world, in interact mode, for using it rather than editing it. **F5** (View →
Run mode) switches to it; **Esc** or **F5** goes back. It's the same world, undo history and trust.

- A thin bar shows the title, the trust state with **Trust**, **Reload** (⟳) and **☰**: Open…, Safe
  mode, Secrets…, Messages, Edit this world, Help and Exit.
- Warnings and errors appear as small toasts in the bottom-right corner and stay under ☰ → Messages.
- **Nothing is saved while running.** Back in the editor, changes are saved as usual. Reload drops
  them and reads the world again.
- **Sizing:** the world's `runScale` (inspector, nothing selected) is `none` (actual size), `fit`
  (scaled to fit, at most 200%) or `fill-width` (scaled to the window's width). The window size is
  remembered per world.
- **File → Run world…** imports a world file, untrusted, and opens it in run mode.
- **F1** in run mode opens help in its own window.
- **F11** gives it the whole screen; see [Full screen](help:shell/full-screen).

See [The command line](help:shell/command-line) for `--run`, `--trust`, `--locked` and `--fullscreen`.
