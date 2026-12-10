# Spec 12: Apps inside the world

**Status:** agreed 2026-12-09. Depends on Spec 10 (Window container) and Spec 9
(docking).
**Idea:** an **app** is a small, self-contained world that lives inside a world. The author designs
it once. Each launch opens a new **instance** in its own Window (Spec 10), and the same app can run
several times at once. An instance is an island: its objects, scripts and data are its own, and it
cannot reach the world around it or other instances. A message bus will connect them later (§10).
Until then they share nothing.

| Task | State |
|---|---|
| 12.1 The App type and the app document stored inside the world | Done |
| 12.2 Editing an app: the app editor | Done |
| 12.3 Launching: instances, each with its own runtime | Done |
| 12.4 Instance windows and the App launcher icon | Done |
| 12.5 Isolation: what an instance can and can't reach, and the tests that prove it | Done |
| 12.6 Lifetime, limits, trust and safe mode | Done |
| 12.7 Sample, help, UI Automation check | Done |

Deviations: the UI Automation check closes an instance through its window's ValuePattern, since
Avalonia has no WindowPattern for controls (as in Spec 10). In the app editor `App` is a stand-in:
its title is kept, and closing or resizing is only logged.

## 1. The model

| Term | What it is |
|---|---|
| **App** | A nonvisual object in the host world (type `app`, category *Apps*). It holds the **app document**: a complete world (its own root, desktop, objects, behaviors and workspace text), stored inside the App's record |
| **Instance** | One running copy of an app: a separate `WorldRuntime` restored from the app document, with its own `ScriptingSession`, `ObjectRuntimeManager`, clocks and data refresh. Shown in an instance window |
| **Instance window** | A Window (Spec 10) whose client area shows the instance's desktop |

Why a separate world per instance rather than a subtree of the host world:

- **Isolation comes from the structure**, not from checks: an instance's handles, `World.Find`,
  explorer and commands only ever see its own `WorldState`. There's no host object ID it could
  address.
- **Instances can't collide:** two copies of the same app have identical object names and IDs, each
  in its own world.
- **The pieces exist already:** restore, close, sessions and runtimes are per world today.

## 2. The App type (12.1)

| Property | Kind | Notes |
|---|---|---|
| `title` | String | the app's name; the instance window's default title |
| `icon`, `iconPath` | as the Window (Spec 10) | the launcher icon and the instance window's icon |
| `windowWidth`, `windowHeight` | Double | the instance window's starting size, default 640 × 480 |
| `maxInstances` | Int, 1–16 | default 8 |
| `singleInstance` | Bool | default false; true makes Launch bring the running instance to front instead |
| `launchTarget` | reference slot, a container | where instance windows open; default the host desktop |

**Slots** (on the host side): `Launched` and `InstanceClosed`. `Event.Data` is
`{ instanceId, count }`. They carry only the instance's ID and never its contents.

**Script handle `AppObject`** (host side):
- `Launch()`, which returns an `AppInstanceInfo` with `Id`, `Title` and `Close()`;
- `Instances`;
- `CloseAll()`.

The host can start and stop instances, but it can't see inside them.

**Storage:** the app document is serialized with the same `WorldDocumentSerializer` format, nested
in the App's record under `app` (not a string property, so it diffs and validates like the rest of
the file).
- Load validates it with `WorldGraphValidator` as its own world.
- An App can't contain another App in this version: the type isn't creatable inside an app document,
  and the validator rejects it.
- Size limits: the whole file's limits still apply, and an app document is at most 2,000 objects.

## 3. Editing an app (12.2)

- **Create:** Insert → Apps → **App** adds an App with an empty app document. Its desktop stretches
  (`desktopSize = stretch`, Spec 8), so it fills the instance window, and its designed size is
  `windowWidth` × `windowHeight`.
- **Edit app…** (inspector action, double-click in the explorer) opens the **app editor** in place
  of the world:
  - a breadcrumb above the canvas: **Orders world › Notes app**, with **Back to world**;
  - the canvas, explorer, inspector, ribbon, workspace and behavior editors all work on the app
    document, exactly as for a world;
  - Run (F5) runs the app document as one instance, the way run mode runs a world.
  - It has its own undo history, kept while the host world is open.
  - In design mode the app's desktop is drawn with a window frame around it, at the instance
    window's size, so the author sees what users will see.
- **Saving** the host world saves its apps. The dirty state covers the app documents too.
- **Running instances are not changed by edits.** An instance keeps the document it was launched
  from. The app editor shows "2 instances running an older version: Restart them". Restarting
  closes them and launches the same number again.
- **Copying** an App (copy, paste, duplicate) copies its document. Export and import of a single
  app as a file are in §10.

## 4. Launching (12.3)

An instance is launched by:
- double-clicking the app's **launcher icon** (§5) in interact or run mode;
- the App's **Launch** inspector action in the editor;
- a host script calling `AppObject.Launch()`.

Launching an instance:

1. Check the limits (§7) and `singleInstance`.
2. Restore a new `WorldRuntime` from the app document, with the same `WorldEnvironment` (type
   catalog, extensions, renderers) as the host. Give the instance a new instance ID. The app
   document's object IDs stay the same in every instance; they're scoped to it.
3. Start its `ScriptingSession` with the host world's trust (§7).
4. Open an instance window in `launchTarget`, cascading 24px from the previous instance. Its
   client area hosts a `WorldViewHost` for the instance's desktop.
5. Raise `Launched` on the host.

**The instance window:**
- it's a Window (Spec 10) with all its behavior (move, resize, minimize to an icon, maximize, close);
- it's runtime-only: shown in the host's canvas but **not a host world object**. It isn't in the
  host's explorer, isn't saved, and host scripts can't find it;
- its title is the app's `title`, unless the instance's script sets `App.Title`.

## 5. The launcher icon (12.4)

- Each App can be put on a container as an **App launcher**: a visual built-in type `applauncher`
  with an `app` reference slot. It draws like a minimized-window desktop icon (Spec 10 §4): the
  app's icon and title.
- Insert → Apps → **App** also places a launcher on the desktop. Deleting a launcher doesn't delete
  the App, and deleting an App with launchers is refused like any referenced object (Core's
  delete rule).
- Interact and run mode: a double-click launches. Design mode: it selects and drags like other
  controls, and it docks (Spec 9).

## 6. Isolation: islands (12.5)

**Inside an instance:**
- `World` is the instance's own world. `World.Find`, `Selected`, `Self` and every handle resolve
  only there.
- The global **`App`** gives:
  - `App.InstanceId` and `App.Title` (get and set);
  - `App.Close()`, `App.Minimize()` and `App.Maximize()`, acting on its own window.
- Data sources, connections, queries, clocks and extension runtimes are per instance. Two instances
  of an app with a Postgres query each run it.
- **Secrets:** an instance resolves secret names through the host world's secret store, read only,
  as host objects do. Secrets belong to the user and the world file, not to an app's object graph.
  The alternative, giving apps no secrets at all, would make any database app impossible.

**What an instance cannot do:**
- see, find, change or reference any host object or any other instance;
- use `ReferenceValue`s to host IDs (the app document's validator rejects references outside itself);
- reach the host's workspace, explorer, selection or diagnostics. Its diagnostics are shown under
  its own window's ⋯ menu.

**What the host cannot do:** host scripts can launch, list and close instances (§2), but can't read
or change anything inside them.

**Proof, in tests:**
- every handle an instance can obtain belongs to its own runtime;
- `World.Find` for a host object's name returns nothing;
- forging a host object's ID into a handle or a command inside an instance fails with "not in this
  world";
- two instances changing the same object name never see each other's change;
- closing one instance leaves the others and the host untouched;
- an exception or a runaway loop in an instance's script is contained by its own scheduler and
  `MaxChangesPerCascade`.

## 7. Lifetime, limits, trust and safe mode (12.6)

- **Lifetime:** instances live only while the host world is open. They are **not saved**: closing
  the host world, reloading it, or leaving the app closes them all (their sessions shut down as for
  a world close: see Session lifecycle in `architecture.md`). Reopening the world starts with no instances. Persistent app
  state needs storage, which is planned with the message bus (§10).
- **Closing an instance** raises `Closing` on the app document's world root (a new slot there; an
  app behavior may set `Event.Cancel = true`, e.g. to ask about unsaved input), then closes its world
  and session, then raises `InstanceClosed` on the host. Closing the host world doesn't ask: it
  closes every instance without cancelling.
- **Limits:** `maxInstances` per app (default 8), and at most 32 instances per host world. Past a
  limit, Launch shows "Notes app is already open 8 times" and `Launch()` throws.
- **Threads:** each instance has its own script worker, like a world. Idle workers cost no CPU.
- **Trust:** an app's behaviors are part of the host world file, so they're part of the behavior
  hash that trust is recorded against (Spec 1b). Trusting the world trusts its apps. Untrusted, an
  instance can still be launched and shown, but its behaviors and auto-refresh don't run, exactly as
  in the host. Its window shows the untrusted banner.
- **Safe mode** applies to every instance.
- **Run mode:** apps launch and run the same way. Like everything in run mode, nothing is written.

## 8. Implementation notes

- **`AppHost` (Hosting)** owns a host world's instances: launch, close, limits, and closing all of
  them when the host closes. It's created next to the host's `ScriptingSession` and disposed before
  it.
- **`WorldEnvironment`** already creates worlds, sessions and renderers. Instances use the same
  factory with an `InstanceScope`, so nothing in Core changes for isolation.
- The **shell** gains a document stack for the app editor (world → app), and the panes bind to the
  top of the stack. It's the largest UI change in this spec; do it in two steps (canvas, explorer
  and inspector first; workspace and behavior editors second).
- **Persistence:** a new optional `app` member on a record. This bumps `formatVersion` to 2: v1 files
  load unchanged (an empty migration), and an older app refuses a v2 file rather than dropping the
  app documents it doesn't understand.

## 9. Tests, sample and help (12.7)

- **Unit tests:** the isolation proofs (§6), plus:
  - serializing and validating app documents, including refusing nested apps and outside
    references;
  - launch limits and `singleInstance`;
  - edits not affecting running instances, and Restart;
  - close and host-close cleanup, checked by counting live sessions, runtimes and workers back to
    zero;
  - trust following the host;
  - save and reload of a world with apps.
- **Headless view tests:** instance windows cascade, minimize to icons, and show their own desktop;
  the launcher launches on double-click only in interact mode.
- **Sample:** a "Mini apps" world with two apps:
  - **Counter**: a label and buttons, to show that each instance counts on its own;
  - **Stopwatch**: a clock and a label.

  Each has a launcher on a stretched desktop.
- **Help:** an "Apps" overview (the island rule in plain words), the App and App launcher reference
  topics, and the `App` global in the scripting topics.
- **UI Automation** (`scripts/uia-check-apps.ps1`):
  1. Open the sample and trust it.
  2. Invoke the Counter launcher twice.
  3. Click + in the first instance three times.
  4. Check the first instance shows 3 and the second 0.
  5. Close the first through `WindowPattern` and check the second still runs.

## 10. Later

- **The message bus:** named channels that apps and the host world publish to and subscribe to,
  with messages as `WorldValue`s (copied, never shared). The app's manifest-like list of channels
  would be the only way out of the island.
- **App storage:** a per-app store that survives restarts, through the bus or a storage API.
- **Launch arguments** passed into an instance (waits for the bus, so the island rule stays simple).
- Export and import of a single app as a file, and an app gallery in the library.
- Apps inside apps.
