---
id: shell/editing
path: The shell
keywords: undo, redo, copy, paste, cut, duplicate, clipboard, snap, grid, nudge, arrow keys
order: 50
---
# Undo, the clipboard and snapping

## Undo and redo

**Ctrl+Z** and **Ctrl+Y** (or the Edit menu) undo and redo your own edits: moving, resizing,
property and name changes, creating and deleting (a deleted panel comes back with its children,
references and behaviors), reference picks and behavior code.

What clocks, scripts, queries and interact-mode input change is never undone.

## Copy, cut, paste and duplicate

**Ctrl+C**, **Ctrl+X**, **Ctrl+V** and **Ctrl+D** work on the selected object and everything inside
it.

- Copies get new IDs and land in the selected panel or on the desktop, 16 px further on each paste.
- References inside the copy follow the copies. References to objects outside it are kept when the
  target exists.
- Pasting into **another world** turns off any behaviors that came with the copy until you turn them
  on, so code you didn't write there doesn't run by surprise.

## Moving precisely

In design mode the **arrow keys** nudge the selected object 1 px, or 10 px with Shift. **Snap to
grid** (Arrange group) rounds moves and resizes to 8 px and shows a faint grid.

**Delete** removes the selection and its children. It's refused while other objects refer to it;
the status bar says which.
