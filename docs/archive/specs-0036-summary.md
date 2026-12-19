# Spec 36 done

## Built
- `World.Create<T>(name, parent)` and `World.Create(typeKey, name, parent)`: create inside a container; a refusal throws the editor's message and changes nothing.
- `ContainerObject.Children` (handles, in z-order) and `handle.MoveTo(parent, index)` with the reparent rules.
- `World.Clone(source, name, parent)`: copies an object with its children, properties, bindings and behaviors (enabled), inside references follow the copies, names get a numeric suffix. One undo step; 500 objects per clone, 20,000 per world.
- `SubtreeCopy` in the core, shared by Clone and the editor's Paste.
- `samples/document-workspace.oworld.json` rebuilt: a hidden template window cloned per document, no pool of eight; closing a window deletes it, Open makes a new one or raises the existing one, Delete closes the document's windows; open windows are saved with the world.
- Help (scripting globals), architecture notes, completion test.

## Deviations and simplest choices
- `ContainerObject.Children` hides the id list of `ObjectHandle.Children` on containers (two Dock tests now use `Snapshot.Children`).
- The 2,000-object app limit is not checked inside `Clone`; the existing app-document validation still applies when an app is saved.
- An explicit clone name is also made unique with a suffix.
- Paste keeps names as they were (only Clone renames).
- No real-app UI Automation walk (headless tests only; the sample is covered by tests that run its scripts).

## Check by hand
- Open the document workspace sample: create three documents, close one window, reopen it, delete one, save and reopen the world; look at the cascade of window positions.
- Copy and paste in the editor still behaves as before (covered by existing tests, but visual).

## Note
- One CI run of Spec 36 failed in `dotnet test` and could not be reproduced locally (full suite green on a fresh clone with two cores); the next push with the same code passed. The failing test is unknown (the log of the failed run is not readable without sign-in); a flaky test somewhere may be worth a look if it recurs.
