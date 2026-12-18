# Spec 36: Create objects inside containers from scripts

**Status:** draft 2026-12-18, for review.
**Idea:** a script can make a window (or a panel) and put things inside it, so a window can be made for each document, container, host or record. No ready-made pool of hidden windows.

Today `World.Create<T>(name)` puts a visual object on the desktop and anything else under the world root.
Scripts can't say "inside that window". The core already has the pieces: `CreateObjectCommand` takes a parent,
`ReparentCommand` moves an object, containers check what they accept (`A <type> cannot contain a <type>`), and
a window with `closeAction` `delete` deletes itself and what's in it when closed. This spec makes them reachable
from scripts, and then makes copying a prepared window possible.

| Task | State |
|---|---|
| 36.1 Create under a parent | Not started |
| 36.2 Move into a container | Not started |
| 36.3 Clone a prepared object, with its children | Not started |
| 36.4 Document workspace sample without the pool | Not started |
| 36.5 Help, completion, checks | Not started |

## 1. Create under a parent (36.1)

- `World.Create<T>(string? name, ObjectHandle parent)` and `World.Create(string typeKey, string? name, ObjectHandle parent)`, on `IWorldRuntime`. The old forms are unchanged.
- It uses the existing create command and its rules: the parent must exist and accept the type. A refused create throws a `WorldException` with the same message the editor shows ("A label cannot contain a window"). Nothing is changed when it throws.
- A name must still be unique where the existing rules say so; `null` makes an unnamed object, found through its parent's children.
- `ContainerObject` also gets `Children` (the child handles, in z-order), so a script can look inside a container it made.

## 2. Move into a container (36.2)

- `handle.MoveTo(parent, index = null)`, using the reparent command and its checks: no moving an object into itself or its own children, no breaking the containment rules, no moving the desktop or the root.
- Moving keeps the object's properties, references and behaviors; `x` and `y` are kept as they are (the script sets them if it wants).
- `WindowObject.BringToFront()` keeps working after a move.

## 3. Clone a prepared object (36.3)

For a window with a toolbar, controls and behaviors that you design once and copy for each document:

- `World.Clone(ObjectHandle source, string? name = null, ObjectHandle? parent = null)` returns the copy.
- It copies the object and everything inside it: properties, bindings, behaviors, and references **inside** the copy, which point at the copies. References that point outside the copy are kept as they are.
- Behaviors in the copy are **enabled**, since they come from the same world. (Pasting from another world still brings them disabled; that rule is unchanged.)
- Names inside the copy must stay unique in the world: a copied name gets a numeric suffix (`Editor`, `Editor 2`), and a script finds its parts through `Children` instead of by name. The help says so.
- The same copy logic as Copy and Paste, moved from the Desktop project into the core so scripts and the editor share one version. `EditOperations.Paste` calls it.
- The template is an ordinary object in the world, with `visible` off, kept where you can edit it. A clone starts with `visible` on unless the script says otherwise.
- Limits: one clone makes at most 500 objects, and a world may hold at most 20,000 objects; past it the call throws and nothing is copied. (Apps keep their own limit of 2,000.)

## 4. The document workspace without the pool (36.4)

The sample `samples/document-workspace.oworld.json` is rebuilt:

- The eight pool windows and the slot search go. A **template** window, hidden, holds the editor (docked fill) and has `closeAction` `delete`.
- **Create** and **Open** clone the template, point the copy's editor at the document, set its title (name and kind) and cascade its position. Opening a document that already has a window raises that window, found through its editors.
- Closing a window deletes it; the document stays and **Open** makes a new window.
- **Delete** closes the document's windows first. No limit of eight.
- The windows that are open when the world is saved come back when it is opened.
- The status line, name checks and the README paragraph are kept, minus the eight-window limit.

## 5. Safety and limits

- Scripts run only in trusted worlds, as before. Untrusted worlds can't create or move anything.
- An app's scripts only reach the app's own world. The app limit of 2,000 objects holds for every create and clone.
- A runaway script is bounded by the object limits, and a clone is one undo step.
- Nothing is created outside the world, and no new package is needed.

## 6. Not included

Removing an object's own children from a script (use `World.Delete` on each child), cloning between worlds or into an app, a visual template picker, and templates as a saved library.

## 7. Checks

- Create a window, then a Document editor in it, from a script; the editor is the window's child.
- Creating a window inside a label, or a button under the world root, throws with the editor's message and changes nothing.
- Move a control from one panel to another; moving a panel into itself or its child is refused.
- Clone a window with three controls and a behavior: the copy has three children, references inside it point at the copy, and its behavior runs and acts on the copy's own controls when found through `Children`.
- Two clones both work and don't disturb each other or the template.
- The clone limit throws and leaves the world as it was.
- Copy and paste in the editor still passes its existing tests after the move into the core.
- The rebuilt sample: make, open, close, reopen, delete, and the ninth document window works.
- UI Automation walk: open the sample, create three documents, close one window, reopen it, delete one, save and reopen the world; every path under `%TEMP%`.
