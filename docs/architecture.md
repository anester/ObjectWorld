# Architecture notes

## Core runtime (M0)

**State.** A world is an immutable `WorldState`: a map from `ObjectId` to `ObjectSnapshot`, plus a
world revision. Each successful command builds a new state and swaps it in. This means:

- Reads (`CaptureSnapshot`, `TryGetSnapshot`, handle getters) are safe from any thread and always
  see one consistent revision.
- Persistence (M3) can capture a snapshot in O(1) on the dispatcher and serialize it off-thread.

**Mutation.** Every change is a `WorldCommand` executed by `WorldRuntime.Execute` on the owner
`IWorldDispatcher`. `CommandApplier` is pure: it validates the command against the type registry and
graph invariants, then returns either a new state with its change list or a failure with the old
state untouched. Commands are individually atomic; a sequence of commands (e.g. a script) is not.

- Off-owner callers use `SubmitAsync`, which goes through a bounded queue.
- Reentrant mutation while a command is being applied is rejected.
- A command that changes nothing does not bump any revision or publish events.

**Events.** After a command is applied, its `WorldChange` records are published in order. Observers
may issue further commands; those changes are queued behind the current ones, so delivery order
always matches application order. Each observer is invoked in isolation: exceptions are logged to
the bounded `DiagnosticsLog` and do not stop other observers. A per-cascade cap
(`MaxChangesPerCascade`) stops runaway observer feedback loops.

**Graph invariants.**

- The world root (type `world`) and the desktop are fixed: they cannot be deleted or moved.
- The root contains the desktop and nonvisual objects. The desktop and panels contain visual objects.
- Reparenting into oneself or a descendant is rejected, so containment stays acyclic.
- Named references (`SetReferenceCommand`) form an arbitrary graph, including cycles.
- Delete is rejected while any object outside the deleted set references it, either through a
  named reference or through a `ReferenceValue` inside a property. Containers with children need
  `DeleteCommand(Subtree: true)`.

**Values.** `WorldValue` is a closed, tagged, immutable set: null, bool, Int64, finite double, string,
DateTimeOffset, object reference, list and map. `FromObject` deep-copies CLR collections and
rejects anything else, including raw `Guid` (use `ObjectId` for references). Size and depth limits
live in `ValueLimits`.

**Handles.** `ObjectHandle` and its typed subclasses (`LabelObject`, `CounterObject` and so on) wrap
only a runtime and an ID. Getters read the current snapshot; setters issue commands. Handle
instances are not identity: equality is by world instance and ID. Handles are created through
`HandleRegistry` factories, not by reflection. After `Close()`, handles throw
`WorldClosedException`.

## Desktop projection (M1)

The Avalonia UI thread is the world's owner dispatcher (`AvaloniaWorldDispatcher`). The desktop
holds no world state: Avalonia controls are disposable projections that are never persisted.

- **ShellViewModel** owns only host state: the open world, the selection and the design/interact
  mode. It forwards world changes, so views survive world replacement. Its `Run` routes user commands
  and surfaces failures in the status bar and diagnostics instead of throwing.
- **WorldViewHost** reconciles the view tree against a fresh snapshot on structural changes
  (create, delete, reparent, child order), and updates a single view on property changes. Views for
  vanished objects are removed and disposed, which drops their subscriptions.
- **RendererRegistry** maps a type's render key to an `ObjectView` factory. Unknown keys get a
  `PlaceholderView`, so no object is ever invisible.
- **Input:** in design mode each view's interactive part (button, text box) is not hit-testable, so
  pointer input selects and drags instead of activating it. Drags and resizes go through
  `GeometryEditSession`, which coalesces pointer moves into at most one `SetPropertiesCommand` per
  dispatcher turn and flushes on release.
- **Inspector** rows are rebuilt on selection change and refreshed in place on object change. A row
  whose edit buffer differs from the runtime value is not overwritten.
- Object events (button click, text change) are raised through `ShellViewModel.ObjectEventRaised`.
  The scripting layer subscribes to it in M2.

## Scripting and live behavior (M2)

**Threading.** A `ScriptScheduler` runs one item at a time (a workspace run or a behavior
invocation) on a background worker, through a bounded queue. Script code never runs on the UI
thread. Handle reads use immutable snapshots and are safe on the worker. Handle writes call
`WorldRuntime.Invoke`, which posts the command to the owner dispatcher and blocks the *worker* until
it has been applied. The UI thread never waits on the worker, so this cannot deadlock. Closing a
world cancels `WorldRuntime.Closing`, which releases any worker blocked in `Invoke` with
`WorldClosedException`. A script therefore can never write into a world that has been replaced.

**Compile gate.** `ScriptCompiler` compiles with Roslyn scripting against explicit globals types
(`WorkspaceGlobals`, `BehaviorGlobals`). Successful runners are cached by (globals type, source).
The compiler is installed as the world's `IBehaviorValidator`, so `ObjectHandle.SetBehavior`
compiles the candidate first and throws `BehaviorCompilationException` without binding it. The
inspector's editor does the same: it compiles off the UI thread and binds only on success. The raw
`BindBehaviorCommand` does not compile, and persistence (M3) uses it on load. A stored source that
fails to compile at invocation time disables its slot and logs the errors.

**Run mode (Spec 3).** `RunModeViewModel` (`ShellMode` = `Edit | Run`) belongs to the main window.
Entering run mode remembers the canvas mode and selection, forces interact mode, and sets
`DocumentViewModel.SavingSuspended`, which turns off saving, autosave and saving on leaving.
`MainWindow` hides its editor chrome, shows the thin run bar, and sets `PaneFrame.CanvasOnly`,
which hides the panes without touching the saved pane layout. The canvas keeps the same
`WorldViewHost` and views. A `LayoutTransformControl` around the desktop canvas applies
`RunScaling.Scale` (the world's `runScale`, the desktop size and the viewport) in run mode only, and
is recomputed when any of them changes. Run window sizes are stored per world ID in
`ShellLayout.RunWindowSizes`, in the user's settings file.

**Full screen and the stretching desktop (Spec 8).** `MainWindow.SetFullScreen` keeps the placement
from before full screen and saves that, never the screen bounds. In full screen run mode the run bar
moves from a docked slot to an overlay slot over the canvas and `RunBarAutoHide` (a `TimeProvider`
state machine) shows and hides it. With the world's `desktopSize = stretch`, `WorldViewHost.Viewport`
(the canvas `ScrollViewer`'s viewport) sets the desktop canvas size through `DesktopSizing.ActualSize`
(at least `minWidth` × `minHeight`); the stored `width`/`height` are untouched. The actual size is
runtime-only state on `WorldRuntime.DesktopActualSize`, read by `DesktopObject.ActualWidth`/`ActualHeight`,
and the desktop's `Resized` slot is raised 150 ms after the size settles, in interact mode only.

**Docking (Spec 9).** `DockLayout.Arrange` (Extensibility.Avalonia) is the pure dock-panel rule
set. `DockHost.Attach(canvas, world, containerId)` is attached by `WorldViewHost` to every child
canvas (the desktop's and each container's `ChildHost`), and re-arranges when the canvas, its
`ScrollViewer`'s viewport, a child or the container's `padding` changes. It only moves views
(`ObjectView.Place`, which `Apply` skips for docked objects) and records `WorldRuntime.SetActualBounds`,
never a command. `CommandApplier` copies the actual bounds into `x`/`y`/`width`/`height` in the same
command that sets `dock` to `none`, and `UndoManager` includes those keys in the step.

**Explorer tree (Spec 6).** `ExplorerViewModel` keeps a flattened list rather than a `TreeView`;
`Rebuild` always walks the whole tree (so it knows every row's parent and every expandable key, even
under collapsed rows) and skips the descendants of collapsed rows. Collapsed rows are kept as keys:
`#Heading` for group headings, the object ID otherwise. It is view state only, never a command.
`PaneLayoutViewModel` saves the keys of the current world's ID in `ShellLayout.ExplorerCollapsed`
whenever the user changes them (dropping IDs that no longer exist), at most 200 worlds, oldest
first; it restores them when a world is loaded. Selecting an object anywhere expands its ancestors.
Dragging rows (6.4) uses pointer capture inside the list rather than system drag and drop, since
rows never leave the explorer. `ExplorerViewModel.PlanDrop` turns a drop into a `ReparentCommand`
(or null when refused, which sets the no-drop cursor), and `Drop` runs it through
`ShellViewModel.Run`, so it is one undo step.

**Behavior engine.** Button.Click comes from user input via `ShellViewModel.ObjectEventRaised`, and
Clock.Tick from `ClockScheduler`. For a text box with `changeOn = keystroke` (schema version 1
objects are migrated to it, so older worlds behave as before), TextBox.Changed is derived from
runtime changes to its `text`, so scripted and typed edits behave alike. New text boxes use
`commit` and, like the other Spec 2 input controls, the view raises Changed: on Enter or focus loss
it stores the text and raises Changed with it. A string `Event.Data` also fills `Event.Text`. The
Spec 2 input controls (check box and the others) work this way: their view runs a `SetPropertyCommand` for the user's change and then
raises Changed itself through `IRenderContext.RaiseObjectEvent`, with the new value as `Event.Data`,
so a script setting the value never raises Changed. Every DateTime property is stored in UTC:
`PropertyDefinition.Validate` converts other offsets, just as it widens Int to Double. (Converting
later would not work, because `DateTimeValue` equality compares instants, so the applier treats the
same moment at another offset as unchanged.) Rules that span properties, such as a
dropdown's `selected` having to be one of its `items`, are `ObjectTypeDefinition.NormalizeProperties`:
`CommandApplier` runs it after the per-property validators, and it can reject the change or adjust
other properties in the same change (clearing a dangling selection). Each invocation reads the slot's *current* source
when it runs, gets fresh globals, and executes under `WorldRuntime.BeginOrigin(invocation)`. Commands
it issues carry that origin, and the runtime exposes it as `CurrentOrigin` while publishing their
changes. That is how a Changed event triggered by a behavior knows its chain depth, which is capped
by `MaxChainDepth`.

**Clocks.** `ClockScheduler` (Core) derives timers from clock objects (`running`, `intervalMs`) through
`TimeProvider`, which tests replace with a fake. A clock never has more than one undelivered tick.
Timers are rebuilt when clocks change, removed on delete, paused in safe mode, and disposed with the
session.

**Session lifecycle.** `ScriptingSession` bundles everything above for one world. On world
replacement or app exit, the world is closed first, then the session shuts down: behaviors and clocks
stop, the queue is cancelled, and the worker gets a bounded wait.

## Shared code (Spec 13)

Code files live on the world root (`ObjectSnapshot.Code`, replaced as a set by
`SetCodeFilesCommand`). `ScriptCompiler.CompileLibrary` compiles them into one in-memory assembly,
named after a hash of the source, so an edit is a new assembly and old compiled scripts never
collide with it (old ones stay loaded until the process ends). The files' `global using` directives
become script imports. The script cache key includes the library's hash.

Each `ScriptingSession` has a `SharedCode`: it rebuilds on `CodeChanged`, keeps the last good
library while the files have errors, loads nothing in an untrusted world, and lists the behaviors
(including those in apps) that an edit broke. A world with no files of its own inherits another
`SharedCode`; that's how app instances and the app editor see the host world's code.

A **code library** extension (`"kind": "library"` in `objectworld-extension.json`, SDK 1.7) is loaded
in its own `ExtensionLoadContext` with no entry class; a no-op `LibraryExtension` adds the manifest's
`imports`, and its assembly joins `ExtensionCatalog.ScriptAssemblies`, so scripts and shared code
reference it like any extension assembly. Shared code assemblies load in a `LibraryLoadContext`
that resolves those assemblies from their extension contexts.

Compiled scripts and libraries are shared by the world and every app instance, so `StaticStateCheck`
makes mutable statics a compile error (`OW0001`) in both.

## Bindings (Spec 17)

- `ObjectSnapshot.Bindings` maps a property (or `property.entry`) to a template. `SetBindingCommand`
  parses it (`BindingTemplate`, with a small C# lexer to find names) and refuses cycles; `Rename`
  rewrites templates in the same command. World format 5.
- `BindingEngine` (one per `ScriptingSession`, so one per world and per app instance) evaluates on the
  dispatcher. Plain paths are read directly; expressions are compiled like scripts, with each named
  object a read-only `dynamic` view over one snapshot, and run on the pool.
- Results are written with `SetBoundValuesCommand`, which never marks the world dirty and never goes on
  the undo stack.
- The engine runs only in trusted worlds outside safe mode. Expression bindings count as authored code
  (trust hash, disabled on foreign paste and app import).

## Message bus (Spec 14)

`MessageBus` belongs to the host world: its queues are the world's Queue objects, found by name. The
host session and each app instance connect with a `BusPort` (`ScriptingSession.Bus`), which knows the
sender and holds that world's subscriptions; a delivery is a job on the subscriber's own script
worker, so handlers run one at a time per world. Data is copied to a `WorldValue` (JSON in between,
with handles and object IDs rejected), exposed to scripts as `BusData`. Untrusted worlds and safe mode
send and receive nothing. `ScriptingSession.Start()` raises the `Started` slot of a world root once
behaviors may run.

**Standard queues** keep messages in an `IBusStore` (Scripting; `SqliteBusStore` in Hosting, one file per
world at `<data>/bus/<world id>.db`, opened on first use, `InMemoryBusStore` when the host gives none).
`MessageBus.Pump` hands waiting messages to idle subscribers round-robin and tracks in-flight ids in
memory only: a message is deleted when the handler succeeds, counted as failed on a thrown error (3
strikes: Failed list), and merely released when the world or app closes, so it stays stored. The data
folder is `--data` (see `StartupOptions.DataFolder`).

**App storage** (`ScriptStore`, `App.Store`) is a key/value table in the same file, scoped `app:<app id>` or
`world`, with a 1 MB cap counted by the script-side wrapper. `AppHost` deletes an app's scope when the app object
is deleted.

**Streams** use two more tables (`stream`, `stream_offsets`); offsets come from a per-queue counter so they never
repeat after trimming. A stream subscription keeps its own `Next` offset in memory and takes one message at a time
(`MessageBus.PumpStream`); a handler that throws is logged and skipped. `StreamOffset` lives in Core so scripts see it.

## Persistence (M3)

**Format.** `WorldDocumentSerializer` writes versioned JSON (`formatVersion` 4). It contains the world
ID, root and desktop IDs, the world revision, and one record per object. Each record has ID, stable
type key (never a CLR name), optional name, parent ID, ordered child IDs (z-order), revision, tagged
properties (`{"kind","value"}`), named references and behavior source with its enabled flag.
Workspace text goes in `metadata`. Objects are written in pre-order so diffs stay stable.

**App documents (Spec 12).** An `app` object's record has an extra `app` member: a complete world of
its own (IDs, revision, workspace text and objects, written like the outer ones). In Core it is
`ObjectSnapshot.App`, an `AppDocument`, replaced as a whole by `SetAppDocumentCommand`. Load runs the
same migrations, defaults and graph validation on it, as a separate world: nothing in it can
reference the host, and apps can't nest.

The **app editor** is a two-level document stack in `ShellViewModel` (`ShellViewModel.Apps.cs`).
`EditApp` restores a runtime from the app document and makes it `World`, so every view rebuilds
against it (`WorldReplaced`, with `LastSwitch` saying why); `DocumentWorld` stays the host world,
which is the one `DocumentViewModel` saves. The app's changes are written back with a posted
`SetAppDocumentCommand` (and synchronously before any save). `ScriptingViewModel` sets the host's
session aside, still running, and gives the app one of its own. Run mode in the editor stops the
write-back (`BeginAppRun`) and restores the app from its document on the way out.

**Instances.** `AppHost` (Hosting, which now references Scripting) owns a host world's running apps
and is the world's `AppLauncher` (behind `AppObject.Launch()`). Each `AppInstance` is a
`WorldRuntime` restored from the app document under a new world ID, with its own `ScriptingSession`,
`ObjectRuntimeManager` and `DataRefreshScheduler`. Isolation is structural: an instance's handles and
commands resolve only in its own state, and its world has no `AppLauncher`. Closing raises
`Closing` on the instance's root (cancellable), closes the world, shuts the session down and raises
`InstanceClosed` on the host; disposing the `AppHost` closes everything without asking.
`ScriptingViewModel` creates it next to the host session and disposes it first. Trust and safe mode
follow the host (`AppHost.ApplyPolicy`), and `WorldLibrary.BehaviorHash` covers the behaviors inside
app documents, so code changed outside the app drops the world's trust.

**Instance windows.** `InstanceWindows` (Desktop) keeps a private "chrome" world with one `Window`
object per instance, so `WindowView` provides move, resize, minimize, maximize and close without any
of it being in the host world. Each window's client area holds a `WorldViewHost` over a
`ShellViewModel` of the instance's world. Deleting the chrome window closes the instance.

**Load pipeline** (nothing is executed at any stage):

1. Parse with size and depth limits.
2. Check the format name and version. Newer versions are rejected; older ones pass through the
   `Migrations` table.
3. Pass 1: read every record, keeping references as IDs.
4. Register inert placeholder types for unknown type keys. Fill in built-in properties missing from
   older files and keep unrecognized ones.
5. Pass 2: `WorldGraphValidator` checks the whole graph: root and desktop, parent and child
   consistency, reachability (no orphans or cycles), containment rules, reference targets, property
   values against the schema, and behavior slots.
6. `WorldRuntime.Restore` builds the runtime, publishing no events. The shell then replaces the
   world and renderers rebuild. Only after that does the scripting session start, **untrusted**.

**Placeholders.** An unknown type keeps all of its data and is saved back unchanged. It has no
schema, so property edits, reparenting and behavior binding are rejected. It renders as a
`PlaceholderView` that can be selected but not dragged.

**Save pipeline.**

1. Capture an immutable snapshot on the dispatcher.
2. Serialize it and write it off-thread through `WorldFileStore`, which serializes saves and drops an
   older snapshot of the same world aimed at the same path.
3. Write a temp file in the destination directory, flush it to disk, then `File.Replace` it over the
   existing file, which keeps a `.bak`, or `File.Move` it if there is none.

Dirty state compares the world revision and workspace text with the values captured *in the saved
snapshot*, so edits made during a save keep the document dirty. Autosave restarts a one-shot
`TimeProvider` timer on every change and writes to the recovery folder, never to the user's file.

**Lifecycle.** `DocumentViewModel` handles New, Open and window close, prompting before discarding
unsaved changes. Replacing a world always closes the old one first: handles fail, blocked script
writes are released, and the old session's timers, subscriptions and worker are shut down.

## Extensibility (E0)

See [extensibility-spec.md](extensibility-spec.md) for the full design. Implemented so far:

- **SDK assemblies.**
  - `ObjectWorld.Extensibility` holds the entry point (`IObjectWorldExtension`,
    `[assembly: ObjectWorldExtension]`) and the registration builder. It depends only on Core.
  - `ObjectWorld.Extensibility.Avalonia` holds the public `ObjectView` base, `IRenderContext`,
    `CanvasMode`, `GeometryEditSession` and `AddRenderer`.
    `IRenderContext` also offers `WorldFolder` (the saved world file's folder, supplied by the
    document; relative image paths resolve against it) and `OpenUrl`, which accepts only absolute
    `http(s)` URLs and hands them to the host's `ShellViewModel.UrlLauncher`. Tests leave the
    launcher null, so nothing outside the app starts. Both members have default implementations,
    so existing render contexts keep compiling.
- **Built-ins use the same API.** `BuiltInTypesExtension` (Hosting) and `BuiltInRenderersExtension`
  (Desktop) register every built-in type, handle and view through the builder.
  - `ExtensionCatalog` validates each extension: namespaced keys, no collisions, no duplicate handle
    types, and geometry on visual types. A valid extension's registrations apply all at once; any
    problem rejects the whole extension and is recorded, while the others still load.
  - Each world gets a fresh type registry from the catalog.
- **`WorldEnvironment`** (Desktop) ties the dispatcher and catalog together. New, restored and sample
  worlds, the file store, the script compiler and renderers are all created from it.
- **Isolation.** `ExtensionLoadContext` loads an extension and its private dependencies from its
  folder. ObjectWorld SDK and Avalonia assemblies are always taken from the default context, so
  extension types derive from the host's `ObjectHandle`.
- **Scripts.** `ScriptCompiler` references extension assemblies and registers them with Roslyn's
  `InteractiveAssemblyLoader`, so compiled scripts bind to the already-loaded instances rather than
  loading second copies. This is the E0 spike, verified in `ExtensionLoadingSpikeTests`.
- **Renderer failure.** A renderer that throws is replaced by a placeholder view, and the error is
  reported to the user.
## Extension loading (E1)

`ExtensionHost` (Hosting) runs the startup sequence. It never throws for a bad extension: every
outcome becomes an `ExtensionInfo` with an `ExtensionState`.

1. **Discover:** subfolders of `<app>/extensions`, `%LOCALAPPDATA%/ObjectWorld/Extensions` and any
   `--extensions <dir>`, in that order. Each must contain `objectworld-extension.json`.
   `ExtensionManifest` validates it before any code loads:
   - the ID is lower case and namespaced;
   - the SDK version parses;
   - the entry assembly is a `.dll` inside the folder (`..` is rejected) and exists.
2. **Hash** each folder: SHA-256 over every file's relative path and contents, so replacing a
   dependency DLL counts as a change. This is broader than the spec's entry-assembly hash.
3. **Approve.** `PendingApproval` lists extensions that are valid, enabled, SDK-compatible and not
   approved for their current hash. The app shows `ExtensionApprovalWindow` *before* the main window
   and before loading anything, with all boxes unchecked by default. Checked extensions are recorded
   in `ExtensionApprovalStore` (`%LOCALAPPDATA%/ObjectWorld/extensions-approved.json`). Unchecked ones
   are asked about again next launch. An unreadable store means nothing is approved, which fails safe.
4. **Load:** check for duplicates (the first root wins), disabled, SDK compatibility
   (`ExtensionSdk.IsCompatible`: same major, host minor ≥ required), and approval or a trusted folder.
   Then load into an `ExtensionLoadContext` and register through the catalog, which also requires the
   registered type keys to match the manifest's `types` exactly.
5. **Freeze.** The catalog feeds `WorldEnvironment`. Results go to **Help → Extensions**, where
   extensions can be disabled or enabled (applies at the next start), and into the first world's
   diagnostics.

Command line: `--no-extensions` loads none, `--extensions <dir>` adds a search root, and
`--trust-extension-folder <dir>` skips approval under that folder (for your own build output).

## Nonvisual runtime (E2)

- **Runtime companions.** A type registers `WithRuntime(ctx => …)`, and an `IObjectRuntime` is created
  per object by `ObjectRuntimeManager` (Hosting).
  - The manager installs itself as `WorldRuntime.RuntimeProvider`; handles reach a companion with
    `World.GetRuntime<T>(Id)`.
  - Creation is lazy and happens once per object, even under concurrency. It never happens during
    load, and never for placeholders. A failing factory is logged and retried on the next use.
  - Companions get `OnPropertiesChanged` on the dispatcher. They are disposed when their object is
    deleted, and all of them at world close, each with a bounded wait (2 s) that is reported if it
    expires.
  - `ObjectRuntimeContext.WorldClosing` is the world's `Closing` token.
  - `ScriptingViewModel` creates one manager per world session and shuts it down after the script
    worker.
- **Events.** `IObjectEventSink` (Core) is implemented by `BehaviorEngine`. It can be called from any
  thread and marshals to the dispatcher.
  - It captures the caller's `WorldRuntime.AmbientOrigin`, so an event raised by a runtime method
    called from a behavior counts as a chain hop.
  - `BehaviorEvent.Data` carries the payload. Undeclared slots are ignored with a warning.
- **Actions.** A type registers `WithAction(...)`, and the inspector shows a button per action.
  `ScriptingViewModel.RunActionAsync` runs it on the script worker, linked to Cancel and to world
  close. It runs in untrusted worlds because it is an explicit user request; behaviors triggered by
  its events still follow trust.
- **Runtime-only properties.** `PropertyDefinition(persisted: false)` properties change `Revision` but
  not `PersistentRevision`, and dirty tracking uses the latter. They are not written to files and
  reset to their defaults on load. The inspector shows them in italics.
- **Format v2.** Each object record has a `typeVersion`, and the document has a top-level `requires`
  list (extension, version, types) computed from `TypeRegistry.OwnerOf`.
  - An older `typeVersion` runs the type's `MigrateProperties`; if there is none, the file is rejected.
  - A newer `typeVersion` turns the type into a placeholder for that world.
  - A missing extension's types become placeholders that keep their owner, so saving writes the
    requirement back. Warnings name the extension and version needed.
  - v1 files migrate with no changes.

## Data and concurrent awaiting (E3)

- **Script event loop.** `ScriptScheduler` now runs every job on a single dedicated script thread
  with its own `SynchronizationContext`.
  - Script code only ever runs on that thread, so synchronous sections never interleave. Awaits
    resume there too, but while one job awaits, others start.
  - Jobs start in queue order, and at most 16 are in flight. `Running` lists them; `Current` is one
    of them.
  - Compilation runs on the thread pool, so a first compile doesn't stall the loop.
  - Shutdown cancels every in-flight job and reports `false` if any is still blocked when the time
    runs out.
  - The guarantee that one clock's Tick never overlaps itself is unchanged.
- **`DataResult`** (`ObjectWorld.Extensibility.Data`) is the shared immutable table of `WorldValue`
  cells.
  - `DataResultBuilder` enforces the row cap (default 100,000), marks results truncated, and infers
    each column's kind from its non-null values.
  - `FromRows` builds a result from named rows; `ToWorldValue` gives a bounded list of row maps.
  - Scripts import the namespace by default.
- **Data sources.** `IDataSource` exposes `Current` and raises `ResultChanged` from any thread.
  `DataSourceRuntime` is the base for companions that `Publish` results. Publishing is runtime
  state: it changes no world revision.
- **Binding.** A visual object names its source through an ordinary persisted reference, `source`.
  - `IRenderContext.GetDataSource(id)` resolves it to the source's runtime.
  - `DataSourceBinding` (Extensibility.Avalonia) follows reference changes, delivers results on the
    UI thread (current source only), and unsubscribes on rebind or dispose.
  - The view host now re-applies a view on `ReferencesChanged` as well as `PropertiesChanged`.
  - Reference deletion rules mean a source can't be deleted while a viewer references it.
  - Scrolling containers: a panel's children sit on an `ExtentCanvas`, whose desired size is the
    children's bounding box plus 8 px (`Canvas.Left`/`Top` affect its measure), inside a
    `ScrollViewer` configured by `ScrollingChildHost` from `scroll`. The position is runtime-only
    state (`scrollX`/`scrollY`, `persisted: false`), so undo, saving and the unsaved-changes flag
    ignore it. The view writes the user's scrolling back, and a script's `ScrollTo` moves the view.
  - Tabs: the spec's "attached" `tab` index is an ordinary Int property in the shared geometry
    properties (`BuiltInTypes.GeometryProperties`), so every visual type has it, including extension
    types built with that helper. Copy/paste, undo and saving need nothing special, and older files
    get the default 0. The inspector shows it only for children of Tabs. `TabsView` hides children
    of other pages, refreshing on `WorldRuntime.Changed` for a child's `tab` and on its canvas's
    child list.
  - The built-in data views (stat tile, list) live in Core like the other built-in types. So the
    `source` slot and the `data-source` capability are defined there too
    (`BuiltInTypes.DataSourceSlot`, `DataSourceCapability`), and `DataSources.SourceSlot` and
    `DataSources.Capability` refer to them. The stat tile's summary and number formatting are in
    the pure `StatTileModel`.

## Secrets and the data grid (E4)

- **Secret store.** `ISecretStore` (SDK) is implemented by `DpapiSecretStore` (Hosting), a JSON file
  of name → DPAPI ciphertext (current user, app-specific entropy) with atomic writes. A damaged
  entry reads as "not set". `InMemorySecretStore` serves tests and non-Windows hosts.
  `IExtensionServices.Secrets` gives runtimes access, and `GetRequired` produces messages that never
  contain the value.
- **Secret properties.** `PropertyDefinition { Secret = true }` (String only) stores a secret name.
  The inspector renders a picker of names, and flags names that aren't set on this computer.
- **Redaction.** `SecretRedactor` masks every current value of 4 or more characters.
  `ScriptingViewModel` installs it as each world's `DiagnosticsLog.Redactor` (applied to messages and
  exception summaries) and on workspace output.
- **Scripts.** The `Secrets` global (`ScriptSecrets`) lists names freely, but `Get` throws unless the
  session is trusted.
- **Data grid extension** (`extensions/ObjectWorld.Extensions.DataGrid`), built and loaded like any
  third-party extension.
  - `GridModel` (pure, unit-tested) handles column selection, stable sorting with nulls last,
    formatting, TSV export and footer text.
  - `DataGridView` renders the model. The header row is buttons that sort in interact mode, the
    rows are a virtualizing `ListBox`, and the footer shows row count, truncation, update time and
    unknown columns.
  - Sorting writes the `sortColumn` and `sortDescending` properties, so it is saved. Row selection
    raises `RowSelected` with the row as data, which needed `IRenderContext.RaiseObjectEvent(...,
    data)`.
- **Dev deploy.** `extensions/Directory.Build.targets` copies each extension's output into
  `artifacts/extensions/<ObjectWorldExtensionId>/` after build. The Desktop launch profile adds that
  folder with folder trust.

## SQL connectors (E5)

- **Shared layer as SDK.** `ObjectWorld.Extensibility.Sql` holds everything SQL connectors share:
  - `SqlDialect`: driver, read-only strategy, version query, type mapping;
  - `SqlExecutor`: pooled connection, read-only transaction, bound parameters, reader to capped
    `DataResult`, cancellation;
  - the types, runtimes (`SqlConnectionRuntime`, and `SqlQueryRuntime` as a `DataSourceRuntime`) and
    handles (`SqlConnectionObject`, `SqlQueryObject`).

  It is an SDK assembly, loaded once by the host (`ObjectWorld.Extensibility*` is shared by
  `ExtensionLoadContext`), not a private copy per connector. Otherwise each connector's context
  would hold its own `SqlQueryObject` and scripts would see two incompatible types. Each connector
  registers subclasses (`MsSqlQueryObject`, `PgQueryObject`), so handle types stay unique while
  `World.Find<SqlQueryObject>` works for both.
- **Script references.** `ExtensionCatalog` adds shared SDK assemblies that a loaded extension
  references to `ScriptAssemblies`, so Roslyn can bind handle base classes it inherits.
- **Connectors.** `objectworld.mssql` (Microsoft.Data.SqlClient, including its native components
  under `runtimes/`) and `objectworld.postgres` (Npgsql). Each driver is private to its connector's
  load context.
- **Read-only.** `readOnly` defaults to true. `SqlReadOnlyCheck` splits the text into words, names and
  strings (by the dialect's `SqlTextRules`, strict by default) and allows only statements known to read;
  what it doesn't recognize, or what servers could read in two ways, is refused before a connection is
  opened. Behind it, the query runs in a transaction that is always rolled back (PostgreSQL also issues
  `SET TRANSACTION READ ONLY`), and a transaction that is gone after the query is an error
  (`SqlDialect.IsTransactionOpenAsync`). Calling procedures needs `allowProcedures`.
- **Catalog.** `SqlCatalog` reads columns, keys, indexes and foreign keys with four dialect queries. Only
  the columns must succeed; anything else that fails becomes a note in `SqlSchema.Notes`. The connection
  runtime keeps the last catalog until it is read again (`GetCachedSchemaAsync`).
- **Built queries.** `SqlSelect` holds names and values; the dialect quotes every name and every value is
  a parameter typed like its column (`SetExactValue`), so indexes are used. Keys stay as the driver gave
  them (`SqlExactValue`), never as world values. `SqlConnectionRuntime.SelectAsync` runs them read-only,
  with a row limit, a lock wait of 5 seconds, and at most 4 at once per connection.
- **Conformance.** `SqlDialectConformance` in the tests is what every dialect must do. SQLite runs it on
  every build; SQL Server and PostgreSQL run it in the integration tests when there is a server.
- **Secrets.** The connection string is a secret property. It is resolved on every query, so an
  updated secret applies immediately, and it is never logged (E4 redaction).
- **Status.** `lastRunAt`, `rowCount`, `elapsedMs`, `lastError` and `serverVersion` are runtime-only
  properties, so running queries never marks the world dirty.
- **Tests.**
  - `ObjectWorld.Extensibility.Sql.Tests` runs the shared layer through a test-only SQLite dialect.
    SQLite can't interrupt a running statement, so only cancellation before start is covered there.
  - `ObjectWorld.Extensions.Sql.IntegrationTests` loads the real connectors from copied folders and
    runs scripts against SQL Server 2022 and PostgreSQL 17 containers: types, parameters,
    read-only, mid-query cancellation, errors and Test connection. It skips when Docker is
    unavailable, except for the loading and script-binding checks, which always run.

## Redis connector (E6)

- **`RedisConnectionRuntime`** holds one `ConnectionMultiplexer`, created on first use. It is rebuilt
  when the resolved configuration secret changes or the connection drops, and disposed with the
  runtime. `AbortOnConnectFail` is on, so a wrong host or password fails the first call clearly.
  Calls are linked to `WorldClosing`.
- **`RedisCommands`** (pure, unit-tested) holds the command rules and reply mapping:
  - the read allowlist applied when `readOnly`;
  - `KEYS`, refused always;
  - SCAN pattern parsing;
  - `RedisResult` → `WorldValue`, covering RESP2 and RESP3 types;
  - table projections: field/value for HGETALL, member/score for ZRANGE … WITHSCORES, one column
    for arrays, one row for scalars.
- **SCAN** never sends `KEYS`. It uses `IServer.KeysAsync`, which iterates SCAN cursors, stopping at
  `maxRows` and marking the result truncated. `describeKeys` adds TYPE and TTL per key.
- **`RedisCommandRuntime`** is a `DataSourceRuntime`, so a grid can show any command's table. It
  records runtime-only status and raises `Completed` and `Failed`, like the SQL query runtime.
- **Tests.** `ObjectWorld.Extensions.Redis.Tests` unit-tests `RedisCommands`.
  `ObjectWorld.Extensions.Redis.IntegrationTests` runs the extension, loaded from a copied folder,
  against Redis 7 in Docker. It skips without Docker, except for the load and script-binding check.

## HTTP connector (E7)

- **`HttpEndpointRuntime`** owns one `HttpClient` over a `SocketsHttpHandler`.
  - Pooled connections are recycled every 5 minutes, and decompression is on.
  - Redirects are **not** followed, so an auth header never reaches another host.
  - The client timeout is infinite; each request is linked to the endpoint's `timeoutSec`, the
    caller's token and `WorldClosing`. A timeout surfaces as `TimeoutException`, distinct from
    cancellation.
  - The auth secret is resolved per request into the configured header.
- **`HttpJson`** (pure, unit-tested) holds the rules and mapping:
  - **Method rules:** readOnly allows GET and HEAD only.
  - **URL resolution:** the base must be absolute http(s), and absolute URLs in paths are refused.
    The result must keep the base's scheme, host and port. Leading slashes are trimmed, so
    `//host/x` stays under the base.
  - **Templates:** `{{name}}` is URL-encoded in paths and queries, JSON-escaped in bodies, and a
    missing parameter is an error.
  - **JSON mapping:** JSON → `WorldValue`, integers as Int; `itemsPath` selection (dotted, with
    numeric array indexes); and tables built from JSON.
- **Tables from JSON.** Arrays of objects become columns (via `DataResult.FromRows`), with nested
  values as JSON text. Arrays of scalars become one value column, and an object becomes one row.
- **Mixed number columns.** `DataResultBuilder` now treats an Int/Double mix as a Double column,
  since JSON writes 99.0 as 99.
- **`HttpRequestRuntime`** is a `DataSourceRuntime`. It records `lastStatus` and the other status
  fields (runtime-only) and raises `Completed` (`{status, rows, elapsedMs, truncated}`) or `Failed`
  (`{status, message}`). Non-2xx responses throw `HttpStatusException` with the status and a body
  excerpt.
- **Tests.**
  - `ObjectWorld.Extensions.Http.Tests` unit-tests `HttpJson`.
  - `ObjectWorld.Extensions.Http.IntegrationTests` loads the extension from a copied folder and runs
    scripts against an in-process ASP.NET Core server, covering tables, `itemsPath`, path and query
    encoding, auth header and redaction, readOnly and POST bodies, error statuses, cancellation and
    timeout, redirects, host escape, non-JSON responses and the Send action in an untrusted world.
  - `Desktop.Tests/HttpToGridTests` shows a JSON array in the real grid.

## Inspector editing (SDK 1.1)

- **Schema hints, not rules.** `ReferenceSlotDefinition` (name, description, `TargetTypes`,
  `TargetCapability`), `ObjectTypeDefinition.ReferenceSlots` and `Capabilities`, and
  `PropertyDefinition.Multiline`, `PathHint` and `FileFilter` are hints for the inspector.
  `CommandApplier` doesn't consult them: scripts may still set any reference name, and existing
  worlds load unchanged.
  - Duplicate slot names, and `Multiline` or a `PathHint` on a non-String property, throw when the
    type is defined.
  - A `PathHint` row gets a Browse… button when the `InspectorView` has an `IDialogService`;
    `PropertyRow.BrowseAsync` starts the picker in the current value's folder (only if it exists;
    it never creates one) and commits the choice like a typed edit.
- **Reference slots.** `ReferenceSlotRow` lists candidates when the picker opens: objects whose type
  `Accepts` the slot, excluding the object itself, the root, the desktop and placeholders. Choosing
  one runs `SetReferenceCommand`, and "(none)" clears the reference.
  - A target set by a script outside the slot's rules is still shown as the current choice.
  - References under undeclared names remain plain links.
- **Collections.** `CollectionEditor` is an edit buffer of `CollectionEntry` rows (key for maps, kind,
  text). It follows the property while not dirty. `TryBuild` reports the first bad entry (empty or
  duplicate name, unparsable value) by name. Apply commits the whole value through
  `PropertyRow.CommitValue`, so it is validated exactly like a script setting the property.
  - Nested lists, maps and references are shown read-only and kept as they are.
- **Multi-line text** commits on Ctrl+Enter or focus loss, since Enter inserts a newline.
- The SDK version is 1.1. The in-repo extensions declare it; 1.0 extensions still load.
- **Tests.** `Desktop.Tests/InspectorEditingTests` covers candidate filtering by type and capability,
  setting and clearing references, typed map entries, error reporting, following script changes,
  nested values in lists, multi-line text, and a headless view check.

## Live data (SDK 1.8, Spec 17 §2)

- A live type declares the `data-source` capability and `DataSources.LiveProperties` (`autoRun`, plus
  runtime-only `state` and `problem`) and derives its runtime from `LiveDataSourceRuntime`, which only
  implements `StreamAsync`.
- `DataRefreshScheduler` starts it like any auto-running source (trusted worlds only) and restarts it
  when a saved setting or reference changes, including one set by a binding.
- The base reconnects after 1, 2, 5, 10 and then every 30 s, publishes at most every 250 ms (the newest
  result wins), stops when trust is lost, and reports `connecting`, `live`, `stale` or `failed`.

## Auto-refresh (SDK 1.1)

- **Opting in.** A data source type opts in by declaring the `data-source` capability, adding
  `DataSources.AutoRefreshProperties` (`autoRun`, `refreshSec`), and giving it a runtime that
  implements `IRefreshable`. The SQL query, Redis command and HTTP request types all do; their
  `RefreshAsync` is the same path as the Run or Send action.
- **`DataRefreshScheduler`** (Hosting) holds one scheduler per open world, created next to the
  `ObjectRuntimeManager`.
  - It watches world changes on the dispatcher and runs sources on the thread pool through
    `GetRuntime<IRefreshable>`.
  - **Initial run:** turning it on runs every source with `autoRun` or a `refreshSec` interval once.
  - **Inputs:** with `autoRun`, a change to any *persisted* property except `refreshSec`, or to a
    reference, restarts a 500 ms debounce. Runtime-only status that the run writes itself
    (`lastRunAt`, `rowCount`, `lastError`, …) is ignored, so a run never triggers the next.
  - **Interval:** `refreshSec` creates a periodic `ITimer`, reconciled on property changes. The
    validator requires 0 or 5–86400 seconds.
  - **Single flight:** at most one run per object. Triggers during a run set a flag that causes
    exactly one follow-up.
  - **Failures:** the runtime has already recorded `lastError` and raised Failed. The scheduler logs a
    `refresh` warning, raises `Ran`, and keeps the interval going.
- **Trust gate.** `ScriptingViewModel` sets `Enabled = Trusted && !SafeMode` and re-applies it on
  trust, safe-mode changes and world replacement. Disabling disposes all timers and cancels runs in
  flight. The scheduler is disposed before the session and runtimes shut down.
  - An opened world is untrusted, so it makes no requests with the user's secrets until it is
    trusted. That matches behaviors and clocks. Inspector actions remain the explicit, per-click
    exception.
- **Known limit:** a Completed behavior that changes its own source's inputs makes a refresh loop,
  bounded only by the debounce.
- **Tests.**
  - `Hosting.Tests/DataRefreshSchedulerTests` uses `FakeTimeProvider` to cover the initial run,
    debouncing, ignoring runtime-only status, reference triggers, intervals, single flight,
    disabling, failures, the capability filter and the interval floor.
  - `Desktop.Tests/AutoRefreshTrustTests` covers an opened world waiting for trust, then safe mode
    stopping and resuming refreshes.

## Host UI: panels and menu commands (SDK 1.2)

- **Registering.** `ObjectWorld.Extensibility.Avalonia` adds `builder.AddPanel(PanelDefinition)` and
  `builder.AddMenuCommand(MenuCommandDefinition)`, collected as the `HostUiRegistrations` feature.
  - IDs are lower case and unique within the extension. The host qualifies them as
    `{extensionId}/{id}`, so two extensions never clash.
  - A bad ID or a duplicate fails that extension's registration, like any other registration error.
- **`IToolContext`** is what panels and commands see: `World`, a settable `SelectedId` (with change
  notification), `WorldClosing`, `Run(command)` and `ShowStatus(message, isError)`.
  - The host makes one context per open world. When the user opens another world, every open panel
    is disposed, if it implements `IDisposable`, and created again with a new context. Panel code
    can therefore treat `World` as fixed and subscribe to `World.Changed` directly.
  - A stale context's `SelectedId` is null, its `Run` fails and its `ShowStatus` is ignored.
- **`HostToolsViewModel`** (Desktop) owns the registered panels and commands and the open-panel list.
  - Opening a panel that is already open brings its tab forward.
  - A factory that throws gets an error message in place of its panel, plus a status-bar error.
  - A command that throws is reported as "{label} failed: {message}". A command cancelled because its
    world closed is ignored.
- **Shell.** The left dock is a tab control: Explorer, then one closable tab per open panel. The
  **View** menu toggles panels, and extension commands follow **Secrets…** in the **Tools** menu.
  `ShellViewModel.ShowStatus` adds neutral (gray) status messages beside the existing red errors.
- **Trust.** Panel and command code is extension code, which the user has already approved. It runs
  only on explicit clicks, so it is not gated on world trust, like inspector actions.
- **First user: `objectworld.sqltools`.** The extension has no types of its own.
  - The **SQL schema** panel follows the selection: a SQL connection, or a query's `connection`. On
    **Load** it reads tables, views and columns through `SqlConnectionRuntime.GetSchemaAsync`.
    - That call is always read-only, capped at 50,000 columns, and uses each dialect's
      `SchemaQuery` (INFORMATION_SCHEMA by default).
    - Double-clicking a table creates a query bound to the connection. Its SQL is the dialect's
      `SampleQuery`, with quoted identifiers: `TOP (100)` on SQL Server, `LIMIT 100` elsewhere.
  - **Tools → Test all SQL connections** tests every object whose type has the `sql-connection`
    capability (`SqlTypes.ConnectionCapability`), concurrently, and reports each failure.
- **Data maps** (Spec 44 §2). `DataMap` (Extensibility.Sql) is the file: immutable records, written as JSON, refused when anything in it is
  unknown. `MappedDatabase` lays it over one `SqlSchema`: it adds the foreign keys between the map's tables, finds tables under another
  schema when there is only one, and lists what is off and why. `LinkSuggestions` guesses links from names and types; `DataMapEditing` has
  the changes. None of these reads rows. `DataMapEditorModel` saves each change through `IFileContext`, so each is one undo step.
- **Data pages** (Spec 44 §5). `DataPage` plans a page as a list of parts (its preview) and runs ordinary commands to make it, as one
  undo step (`IToolContext.BeginUserEdit`, SDK 1.14); for an app the same parts are made in a world of its own, then stored as its
  document. A section's grid reads from `sqltools.rows`, not from a query object: a query's bound `parameters` would be saved with
  the world, and record keys never are. The explorer hands it the exact key in memory. `sqltools.table` pages with
  `SqlSelect.After`, a condition on the last row's key. `PageConnections` finds what belongs to a Connection bar: everything in its
  container, and the sources shown there.
- **Record explorer** (Spec 44 §3 and §4). `RecordQueries` builds every query from a `MappedDatabase`: a section starts from the record's key
  and joins along its path, and the labels of what a row points at come by left joins in the same query. Keys stay `SqlExactValue`s.
  `RecordExplorerRuntime` holds everything about rows, in memory; the view only draws it. The world gets the runtime-only `table`, `key` and
  `row`. Each section has its own cancellation, and a connection runs 4 built queries at once. Events carry no text of a database error
  that could quote a value (`WithoutValues`).
- **Tests.**
  - `Desktop.Tests/HostUiTests` covers ID qualification and validation, recreation on a new world,
    stale contexts, factory and command failures, and tabs in the real window. It also loads
    `objectworld.sqltools` from its folder.
  - `Extensions.SqlTools.Tests` covers the browser model against SQLite: following the selection,
    per-connection caching, filtering, failures, a stale load being discarded, and creating a query
    that runs.
  - The SQL integration suite checks schema reading and sample queries on real SQL Server and
    PostgreSQL.

## Charts (`objectworld.charts`)

- **`charts.chart`** is a visual type in category *Data*, so it lands in the Data views ribbon group.
  Its `source` slot uses the same `DataSourceBinding` as the grid.
- **`ChartModel`** is pure and unit-tested. It turns a `DataResult` and the settings into category
  labels and at most 8 series.
  - **Defaults:** x is the first column; y is the first numeric column after it. Text that parses as
    a number counts as numeric, because SQL decimals too precise for a double arrive as text.
  - **Aggregation:** `count`, `sum` and `average` group by the x label, in order of first
    appearance, so the query's `ORDER BY` decides the order.
  - **Caps:** 500 categories and 8 series, both reported in the footer.
  - **Problems** produce a `Message` instead of throwing: unknown columns (listing the real ones), no
    numeric column, no rows.
- **`ChartPlot`** draws with `DrawingContext`. It follows the data-viz rules:
  - **Axis:** one value axis whose round ticks (1/2/2.5/5 × 10ⁿ) always include zero.
  - **Bars:** at most 24px thick, with a 2px gap between bars, 4px rounded data ends and square
    baselines.
  - **Lines:** 2px, broken at missing values, with 8px markers ringed in the surface color (up to 60
    points).
  - **Gridlines** are hairlines. Text uses ink colors only, never series colors.
  - **Category labels** are thinned so they never overlap.
- **Palette.** The 8-slot categorical palette in fixed order was validated for the white chart
  surface. It passes the CVD and normal-vision separation checks. Aqua, yellow and magenta are below
  3:1 contrast, so values are always reachable another way: the hover tooltip, Ctrl+C as a table,
  or a grid on the same source.
- **Legend.** A legend appears only for two or more series. A single series is named by the title,
  which defaults to e.g. "count by status".
- **Tests.** `Extensions.Charts.Tests` (model) and `Desktop.Tests/ChartExtensionTests`, which loads
  the extension from its folder, uses a fake source, and checks settings and `PointSelected`.
  Rendering was checked by capturing Skia frames of column, bar (with negatives), multi-series line
  (with a gap) and dense charts.

## Spreadsheet (`objectworld.spreadsheet`, Spec 37)

- **Model.** `Workbook` > `Sheet` > sparse `Cell` (value, formula, style number); styles are shared in a table. `CellAddress` is
  one-based A1. All limits are in `SpreadsheetLimits`; `Sheet.Set` refuses past them and changes nothing.
- **Files (Spec 41.14).** The object is a link to an `.owsheet` file (`SheetFiles.Link`) with exactly the text of the `workbook` property.
  `WorkbookPane` is the whole screen of a workbook over an `IWorkbookSource`: the `SpreadsheetView` object and `SheetFileView` (the file
  editor) are the two. `XlsxFileView` imports an `.xlsx` into a new file with `IFileContext.CreateBeside`.
- **Storage.** `WorkbookSerializer` writes one JSON document (`objectworld-workbook`, version 1) in a fixed order, so equal workbooks
  give equal text; unknown keys are kept; a newer version is refused (`WorkbookFormatException.IsNewer`). The `Spreadsheet` object's
  `workbook` property holds it; reading it is strict and happens when a view or script needs the model, not in the property validator.
- **Tests.** `Extensions.Spreadsheet.Tests` (model, storage, limits).

## Browser (`objectworld.browser`, SDK 1.4, Spec 11)

- **Why an extension:** native (WebView2 in a child HWND), network-facing and Windows-only.
- **URL rules** live in `BrowserUrls`, pure and unit-tested: address-bar normalization
  (`TryNormalize`: host-like text gets `https://`, nothing is searched for, other schemes are
  refused with a reason), start-page validation (`IsLoadable`) and `allowNavigation`
  (`AllowsNavigation`; "same site" = last two host labels, no public-suffix list).
- **Status** (`currentUrl`, `pageTitle`, `isLoading`, `canGoBack`, `canGoForward`) is runtime-only
  (`persisted: false`), so reopening a world returns to `url`.
- **Behavior** (`BrowserController`) sits between the view and an `IWebViewHost` (WebView2 in the
  app, `FakeWebView` in tests): it checks every navigation, also links the page follows, in
  `NavigationStarting`; writes status only when it changes (`SetPropertiesCommand`, runtime-only, so
  never on the undo stack); raises `Navigated` and `TitleChanged`.
- **WebView2** (`WebView2Window`) is a child HWND of a registered window class (its `WM_SIZE` sizes
  the controller), independent of Avalonia, so integration tests host it in a plain Win32 window
  with a message pump. One `CoreWebView2Environment` per profile folder per process; `privateSession`
  uses `IsInPrivateModeEnabled`. The extension references only `Microsoft.Web.WebView2.Core` (the
  package's WPF and WinForms references are removed before reference resolution); the native
  `WebView2Loader.dll` resolves through `ExtensionLoadContext`'s deps.json.
- **Hosting** (`BrowserHost : NativeControlHost`, Spec 11 §1.1): Avalonia positions and hides the
  HWND; on `LayoutUpdated` the host clips it with `SetWindowRgn` to the ancestors with `ClipToBounds`
  and multiplies the zoom by the layout transform's scale (run mode). `DestroyNativeControlCore`
  parks the HWND under a hidden window (Tabs page switches) instead of destroying it; the page is
  closed only when the view is disposed.
- **Profile:** `IRenderContext.BrowserDataFolder` (SDK 1.5). Null means no browser starts (tests).
  The app sets it from `StartupOptions.BrowserDataFolder`: `--browser-data`, else
  `<settings name>.browser` beside a non-default `--settings` file, else
  `%LOCALAPPDATA%\ObjectWorld\Browser`.
- **Trust** reaches views through `IRenderContext.IsTrusted` / `IsSafeMode` (SDK 1.5): the shell
  reads them from the scripting session (`SetTrustSource`) and raises PropertyChanged from
  `ScriptingViewModel.ApplyRefreshPolicy`, which runs on every trust or safe-mode change.
- **Scripts:** `BrowserObject` runs on the script thread; `LiveBrowsers` (per world, a
  `ConditionalWeakTable` of `ObjectId` → controller, registered by the view) lets it check that a
  page is on show and `Post` the call to the world's dispatcher. `Navigate` checks the address and
  `allowNavigation` on the script thread first, so refusals throw in the script.
- **Safety in WebView2:** `LaunchingExternalUriScheme` is cancelled and reported as a refused
  navigation; `PermissionRequested` is denied; host objects and web messages are off;
  `NewWindowRequested` and `DownloadStarting` go through the controller (same control / blocked).
- **Airspace:** `ObjectView.IsNativeSurface` marks such views. `WorldViewHost.IsBehindNativeSurface`
  compares desktop-canvas bounds (from the container's position and `ActualBounds`, so it is right
  straight after a move, before layout) and feeds the inspector's `AirspaceWarning`, re-checked after
  every world change. `BrowserView.IsCoveredByWindow` walks up its ancestors and looks for a sibling
  `window` view painted above (ZIndex, then child order) that overlaps it; while one does, the page
  is captured and hidden behind its snapshot.

## Files & folders (`objectworld.files`, SDK 1.3)

- **Read-only.** The extension has no API that writes, deletes or moves anything.
- **Trust.** `IExtensionServices.IsTrusted` (new in SDK 1.3, default true for hosts without trust)
  is true while the world is trusted and not in safe mode. `ScriptingViewModel` supplies it per
  world, and raises `TrustChanged` whenever trust or safe mode changes. `FileRuntime` checks it
  before every stat or read; untrusted, the status line says "Not read: trust this world to read
  files" and reads throw that message.
- **Status.** `exists`, `size`, `modified` and `status` are runtime-only properties, updated on the
  Refresh action, when `path` changes and on `TrustChanged`. Those updates stat the file on the
  thread pool and write back through `World.Invoke`, so a slow network path can't stall the UI.
- **Reads** (`FileReading`) open with `FileShare.ReadWrite | Delete`, refuse files over 50 MB
  before reading, and turn a lock failure into an immediate error. `encoding` is the fallback; a
  byte-order mark wins.
- **Folder.** `FolderListing` enumerates one directory at a time with `AttributesToSkip` = hidden,
  system and reparse point, so junctions are neither listed nor followed; patterns are matched
  with `FileSystemName.MatchesSimpleExpression`. `FolderRuntime` is a `DataSourceRuntime` and
  `IRefreshable`: the listing runs on the thread pool, is published as a table and updates
  `status`, `exists` and `itemCount`. `FolderObject.File(name)` returns a `FolderFile` whose path
  must stay inside the folder.
- **File as a table.** `FileTables` holds a small RFC 4180 parser (no package), delimiter sniffing
  on the first line, and per-column type inference (all numbers → Double, all ISO dates →
  DateTime, else String; empty → null). JSON uses a copy of the HTTP extension's array-of-objects
  rules, so neither extension depends on the other. `FileRuntime` is a `DataSourceRuntime` and
  `IRefreshable`; a parse error shows in the status line and the previous table stays published.
- **Watching.** `WatchController` keeps one `PathWatch` per runtime in line with `watch`, the path
  (and `recursive`) and `IsTrusted`; it re-evaluates on the thread pool when those change. A
  `PathWatch` wraps a `FileSystemWatcher` and a `Debouncer` (500 ms after the last event, on the
  world's `TimeProvider`), and counts itself against 64 per world in a `ConditionalWeakTable`.
  After the debounce the runtime refreshes (a File re-publishes only if it was run before) and
  raises `Changed` through `Context.Events`, so behaviors see `{ path, change }`.
- **Image and File.** The built-in Image has a `file` reference slot whose target type is the key
  `files.file`, so the core needn't reference the extension. `ImageView` reads the referenced
  File's `path` (variables expanded), subscribes to `World.Changed` for that object, and reloads
  when its `modified` or `size` changes, which the File's runtime updates after a change on disk.
- **Ribbon.** `RibbonGroups.For` puts the `Files` category in its own group before the data-source
  rule (which would otherwise put Folder under Queries); the explorer then lists both under Other (Spec 39: an extension type can say `ExplorerTab` itself).
- **Handle names.** `ObjectHandle` already has `Name` (the object's name) and `Exists` (the object
  is still in the world), so `FileObject` uses `FileName` and `FileExists`, and `FolderObject` uses
  `FolderExists` (a deviation from the spec's `Name` and `Exists`).

## Help (`ObjectWorld.Hosting.Help`, spec 5)

- **Catalog.** `HelpCatalog : IHelp` takes the `ExtensionCatalog`, the host's own providers, the
  extensions' display names and the diagnostics log. Everything is gathered on first use. Host
  topic IDs must start with `start/`, `shell/`, `scripting/` or `types/`; an extension's must start
  with `<extension id>/`. A provider that throws, breaks the ID rules or repeats an ID is logged
  (category `Help`) and all its topics are skipped. Extension topics without a path go under
  Extensions → the extension's name.
- **Type reference.** `TypeReference.Markdown` renders a type's description, key, category,
  properties (kind, default, allowed values, description), behavior slots, reference slots and
  inspector actions. "Allowed values" comes from `PropertyDefinition.Rule`, which describes
  validators made by `OneOf`, `Range` and `MaxLength` (kept in a weak table keyed by the delegate).
  The reference is appended under "## Reference" to the first topic naming the type in `TypeKeys`;
  otherwise the type gets its own `types/<key>` topic. `ForType` returns that topic.
- **Search.** `HelpSearchIndex` keeps a sorted token array with postings (title 5, keywords and
  type keys 3, headings 2, body 1); a query term matches tokens it prefixes (half weight), every
  term must match, and ties follow tree order. Snippets are ~160 characters with terms in `**bold**`.
- **XML docs.** `GenerateDocumentationFile` is on for `ObjectWorld.Core`, the `ObjectWorld.Extensibility*`
  SDK assemblies and everything under `extensions/` (CS1591 and CS1573 are suppressed; a coverage
  test will require summaries on handle members). The `.xml` files travel with the assemblies to
  the app's output, publish folder and `artifacts/extensions`. `Documentation/XmlDocs` reads them
  lazily by documentation ID (computed from reflection; a test checks the IDs match the compiler's
  for every documented member), turning `<see cref>`, `<c>` and `<paramref>` into code.
  `Documentation/HandleMembers` lists a handle's public members below `ObjectHandle` with C#
  signatures and summaries; `HandleRegistry.TryGetHandleType` maps a type key to its handle class,
  and the type reference ends with that "Script handle" section.
- **Tree order.** Getting started, The shell, Scripting, Built-in types, Extensions, then anything
  else; within a branch, a group's own topics first, then `Order`, then title. `All()` emits a
  contents list and every topic with its headings shifted below its path's headings.
- **Markdown.** Our own, no library (`ObjectWorld.Desktop/Views/Markdown`). `MarkdownParser` turns
  the spec 5 §4 subset into a small record model (`MdBlock`/`MdInline`) and never throws: anything
  it doesn't recognise stays text. `MarkdownView` (a `StackPanel`) renders it with
  `SelectableTextBlock`s; only `help:` and http(s) targets become `HyperlinkButton`s, raising
  `LinkClicked` (the view opens nothing itself); images only via `ImageResolver` for `help-image:`;
  code blocks have a Copy button (`CopyText`, else the window's clipboard).
- **Help pane.** `PaneFrame` has a help column right of the inspector (`ShellLayout.HelpCollapsed`,
  default hidden, and `HelpWidth`; no strip when closed). `MainWindow` builds the `HelpCatalog`
  (host topics from `HostHelp`, i.e. `src/ObjectWorld.Desktop/Help/**/*.md` embedded as `Help.<file>.md`)
  and the `HelpViewModel` on first use. `HelpViewModel` holds the tree (grouped by `Path`), search
  hits, the open topic and Back/Forward (100 entries). F1 / Help → Help topics call `ShowHelp`: from a
  `CodeEditor` it opens the topic for the symbol at the caret (see Hover info), else the first
  `scripting/` topic (also from a `TextBox` with the `code-editor` class); with an object selected its type's topic, else the last or first topic. In run mode, F1 and
  ☰ → Help open a separate help window with its own history. `help-image:` resolution is a stub
  (no host or extension ships images yet), so images show their alt text.
- **Scripts and export.** `ObjectWorld.Scripting.ScriptHelp` is the `Help` global (search and get
  only, at most 100 hits, snippets without Markdown bold); `ScriptingSession.Help` hands it to
  behaviors and the workspace, and `ScriptingViewModel.Help` carries it across sessions. `MainWindow`
  builds it over a `Lazy<IHelp>`, so the first script call may build the catalog on the script
  thread. Help → Export help… writes `IHelp.All()` through `IDialogService.PickMarkdownSavePathAsync`.
- **Coverage tests** (`HelpTopicTests`, `ExtensionHelpTests`, `HelpCoverageTests` in
  Desktop.Tests): host and extension topics compile and link correctly, every user-creatable type
  has a hand-written topic, every property has a `Description`, every public handle member has a
  `<summary>`. The extension tests load each shipped extension from its build output, as the app does.

## Trust boundaries

- **Script trust:** authored C# runs with the user's full privileges. Imports are limited to keep
  the API surface small, but any .NET API is reachable by its full name, so this is **not a sandbox**.
  `ScriptingSession.Trusted` gates authored behaviors. Worlds created in the current session are
  trusted. Worlds opened from a file are untrusted until the user trusts them, and trust resets on
  every open. Safe mode disables behaviors and clocks regardless of trust. Neither safe mode nor
  cancellation can stop malicious code that is already running.
- **Persistence:** world files contain data and source text only, never delegates, CLR type names,
  timers or UI state. Loading only parses and validates; no authored source is compiled or run until
  trust. Behavior source in a file is untrusted input: trusting a world means agreeing to run it as a
  program.

## Code editor (Spec 4)

- **`Views/Code/CodeEditor`** is an AvaloniaEdit `TextEditor` (package `Avalonia.AvaloniaEdit`, MIT; its
  Fluent theme is included in `App.Initialize`) with the `code-editor` class, monospace font, line
  numbers, 4-space indents and the built-in C# highlighting. `CodeEditor.IsTextInput(source)` is what
  window shortcuts check instead of `source is TextBox`, so keys typed in the editor's inner
  `TextArea` never trigger them. The workspace, the inspector's behavior source and Multiline
  properties (e.g. SQL; no highlighting, word wrap, no line numbers) use it. Ctrl+Enter (and Escape
  for properties) are tunnelling handlers because the text area handles Enter itself. Undo is
  AvaloniaEdit's; auto-indent is its default (a new line keeps the previous line's indent).
- **Bracket matching.** `BracketHighlighter` is a background renderer: the bracket just before the
  caret (else just after) and its partner get a box. `FindMatch` counts brackets only, without
  skipping strings or comments.
- **Language service.** `ObjectWorld.Scripting.Language.ScriptLanguageService` keeps an
  `AdhocWorkspace` (MEF default host, with `Microsoft.CodeAnalysis.CSharp.Features` and `Workspaces.Common`
  at the scripting package's Roslyn version) with one submission project and script document per
  editor (`Open<TGlobals>`, `Close`). Each project's references, usings, compilation and parse options
  come from `ScriptCompiler.CreateCompilation(globalsType)`, which is the compiler's own script
  compilation, so the service and compiler can't disagree, and extension assemblies are included. Requests take the
  editor text (`WithText`, `GetDiagnosticsAsync`) and fork the immutable solution, so they run on any
  thread at the same time; only opening and closing take a lock. `ScriptingViewModel.Language` creates
  it lazily. With `WarmUpLanguage` (set by the app, not in tests) it's warmed up in the background
  at startup and whenever a world opens.
- **Completion.** `ScriptLanguageService.ShouldTrigger`, `GetCompletionsAsync`, `GetDescriptionAsync`
  and `GetChangeAsync` wrap Roslyn's `CompletionService`. `ScriptCompletionItem` carries the
  `CompletionKind` taken from Roslyn's tags. `Views/Code/CodeCompletion` attaches to a `CodeEditor`
  (the workspace with `WorkspaceGlobals`, behavior editors with `BehaviorGlobals` through
  `InspectorViewModel.LanguageProvider`). It opens its service document while the editor is in a window.
  Typed characters ask Roslyn whether to trigger; Ctrl+Space always asks. Requests run on the thread
  pool, and each one cancels the last. A result is dropped if the text or caret moved meanwhile.
  The list is an AvaloniaEdit `CompletionWindow`: a kind glyph, the name and the inline detail on
  the right. The description is loaded when first shown. A character that can't continue a name
  accepts the selection and is then typed.
- **Signature help.** Roslyn's signature-help service is internal, so `SignatureHelpBuilder` works from
  the semantic model. It finds the `ArgumentListSyntax` around the caret, takes the overloads from
  `GetMemberGroup` (or a type's constructors), and gets the argument index by counting the commas
  before the caret. It picks the bound overload, else the first with enough parameters, and reads
  summary and parameter docs from `GetDocumentationCommentXml`. `CodeCompletion` shows it in an
  AvaloniaEdit `OverloadInsightWindow`. It opens on `(` and `,` and on Ctrl+Shift+Space, refreshes as
  the caret moves (keeping the picked overload), and closes when the caret leaves the parentheses.
  The current parameter is bold.
- **Squiggles.** `ScriptLanguageService.GetMarkersAsync` returns `ScriptMarker`s, the errors and
  warnings with their text spans, using the compiler's filter. A zero-width span at the end marks the
  last character. `CodeCompletion` restarts a 500 ms `DispatcherTimer` on every text change, then
  calls `RefreshMarkersAsync` (thread pool, latest-only, dropped if the text changed).
  `SquiggleRenderer` draws red (error) or green (warning) wavy lines. Hovering one swaps the
  editor's tooltip for `<id>: <message>`. The Diagnostics pane is unchanged.
- **Hover info.** `ScriptLanguageService.GetQuickInfoAsync` returns a `ScriptQuickInfo` for the
  identifier at an offset: its minimal display signature, its XML summary and parameter docs from the
  symbol's documentation comment, and its containing type. After the pointer rests for 500 ms,
  `CodeCompletion.HoverTextAsync` fills the editor's tooltip. A squiggle's message takes priority.
  Like signature help, summaries appear only where Roslyn's references carry XML docs.
- **F1 on a symbol.** `ScriptQuickInfo.HelpTypes` lists full type names, best first: a type itself;
  a local's, parameter's or top-level script variable's type (script variables are fields of the
  submission class); for a member, the receiver's type and its bases, then the declaring type.
  `IHelp.ForHandleType` maps a handle class name (from the catalog's `HandleRegistry`) to its type's
  topic, and `HelpViewModel.OpenForCode` opens the first match. `MainWindow.ShowHelpAsync` awaits the
  lookup (at the caret, or just before it) and then opens the pane, so a miss falls back to
  scripting help without an extra Back entry.
- **World-aware completion in strings.** `WorldCompletion` runs before Roslyn's list when the caret
  is inside a string literal passed to a parameter carrying `[WorldObjectName]`, `[PropertyKey]`,
  `[SecretName]` or `[CompletionNames]` (in `ObjectWorld.Core.Handles`; they're read from the
  semantic model, so extension methods get the same treatment). The data comes in a
  `WorldCompletionContext`: a `WorldSnapshot`, the type and handle registries, secret names and the
  object `Self`/`Selected` stands for. `ScriptingViewModel.CompletionContext` builds it on the UI
  thread when a request starts (`CodeCompletion.WorldContext`); the request never reads the live
  world. Receivers are resolved syntactically: `Self`/`Selected`, a call whose first argument is a
  `[WorldObjectName]` literal, or a local or script variable initialized with one. Named objects are
  cached per snapshot. The items replace the string's contents with the escaped name (`\"` or `""`
  in verbatim strings); an opening `"` triggers the list.
- **Automation.** AvaloniaEdit has no automation peer, so `CodeEditorAutomationPeer` makes a
  `CodeEditor` an Edit control: ValuePattern reads and sets the text (the caret goes to the end), and
  ExpandCollapsePattern opens the completion list at the caret (`CodeCompletion.ShowAsync(null)`) and
  closes it. `scripts/uia-check-intellisense.ps1` uses both.

## Taskbar (Spec 15)

`TaskbarView` (a `Border` docked at the bottom of `MainWindow`'s canvas area) reads
`ShellViewModel.TaskbarOn` (the root's `taskbar` property; instance windows' chrome shell gets it from the host
through `TaskbarSource`). It finds the top-level `WindowView`s under the desktop canvas, orders them by
`OpenOrder` and rebuilds its buttons when a signature of title, state and active flag changes (a 300 ms timer
and world changes trigger the check). `WindowView` hides its own icon tile when minimized with the bar on.

## Sharing apps (Spec 16)

`AppFiles` (Persistence) writes an app file: a small header (app ID, version, secrets, queues, extensions) around a
complete world document that holds only the App object, so loading, migration, validation and the `requires` list are
the world format's own. `AppLibrary` is the `Apps` folder of the world library: `<app id>.oapp.json` per app plus
`apps.json` recording whether this machine saved it (behaviors stay on) or it was imported (they arrive off; a missing
record counts as imported). An App object carries `libraryId`, `libraryVersion` and `libraryHash`; the hash
(`AppFiles.ContentHash`, ignoring revisions, enabled flags and the app's own code) tells whether a copy was edited.
`AppSharingViewModel` (Desktop) does save, insert, update, import and export through the shell's undo history; the
inspector's App actions and `AppLibraryWindow` are its views.

## Operations (Spec 19)

Every change to a cluster goes through `ClusterObject.ChangeAsync`: refused while `readOnly`, confirmed
(`AlertCenter.ConfirmAsync`, optionally typing the cluster's name) and recorded in
`WorldRuntime.Activity`, which the host appends to `activity.log` in the data folder. Time spent waiting
for the user doesn't count against a behavior's time limit (`AlertCenter.OnUserWait`). Secret values are
compared and sent but never put in questions, the log or the world.

The script runner is built in: `ScriptRunnerRuntime` (Hosting) is an `IScriptRunner`, which is a log
source. It reads parameters with PowerShell's parser without running the script, passes values as
separate process arguments, and refuses in an untrusted world.

## Docker (Spec 23)

`objectworld.docker` speaks the Engine API with a plain `HttpClient` whose connect callback opens the
named pipe (or Unix or TCP socket) that `DOCKER_HOST` names; the address is never a world property. One
`EngineRuntime` per world holds the connection and everything else finds it in its own world, so
connections don't cross islands. The Containers table follows `/events` and lists again on each one;
logs undo the engine's stdout/stderr framing. All changes go through one method that refuses while
read-only, asks, and records. Tests use a fake `IDockerApi`, plus a fake named pipe for the transport.

## GitHub Actions (Spec 25)

`objectworld.github` calls the REST API with its own small client. The token is read from the secret
store per request and sent only to the API's address: redirects aren't followed automatically, and log
and artifact downloads are fetched from where GitHub points without it. The address is GitHub's, or a
loopback one from `OBJECTWORLD_GITHUB_API` for tests; it is never a world property. ETags keep unchanged
answers from counting against the rate limit, and polling spreads what is left over the time until it is
renewed.

## Git repositories (Spec 24)

`objectworld.git` runs the `git` found on `PATH` (never one in the current folder), with arguments passed
as a list, prompts turned off and a time limit. Looking at a repository turns off its file-system
monitor, outside diff programs and text conversions, so its settings can't start programs just by being
listed; hooks can run on pull, and all of it needs a trusted world. Only repositories the table lists can
be fetched or pulled. Tests make their repositories and remotes under the temp folder with their own git
settings.

## SSH hosts (Spec 26)

`objectworld.ssh` runs `ssh` with `BatchMode`, strict host key checking and no forwarding, and sends the
script to the host's `sh` on standard input, so nothing of it is on a local command line. The host name
is checked so it can't be an option. Fields are set as quoted shell variables ahead of the command.
Dependent objects refer to an SSH host object in their own world. Changes go through one method that
refuses while read-only, shows the script, and records.

## Observability (Spec 20)

Each source is a `PollingRuntime`, a `LiveDataSourceRuntime` that asks over HTTP (GET only) at its
interval and starts with the world. It owns the alerts it raises and clears them when their cause or
the object goes. Loki is followed by polling `query_range` from the last line, not by its WebSocket
tail.

## Kubernetes (Spec 18)

The extension talks to the API through `IKubeApi` (GET a JSON path, or stream its lines), so tests use a
fake cluster; the real one takes kubeconfig, certificates and sign-in from `KubernetesClient`. Two
general SDK features serve it: `ObjectTypeDefinition.OnePerWorld` and `NamesWindow`.

## Explorer tabs, Tools panel and the ribbon (Specs 27 and 28)

- **Explorer.** `ExplorerViewModel` builds six tab lists (Objects, Data, Documents, Logic, Apps, Other; Spec 39) in one pass and shows the selected
  one. `ExplorerTabs.For(type)` picks a nonvisual type's tab from `ObjectTypeDefinition.ExplorerTab` (`data`, `documents`, `logic`, `apps`),
  else the `ExplorerTabs.BuiltIn` table (document, texttable, statetable → documents; counter, variable, queue → logic; app → apps),
  else connections and queries by the ribbon rule → Data, else Other (hidden while empty). Outside Objects, `AddGrouped` puts a
  group row (`ExplorerNode.Group`, key `group:<typeKey>`) per type, unless the tab holds one type; the view draws the tabs as a vertical strip
  with a `LayoutTransformControl` rotating each label. The remembered tab `Queries` reads as Data (`ExplorerTabs.Parse`). Search filters the current tab and `TabLabel` shows per-tab matches. Selecting an
  object switches to its tab (`_tabOf`). Tab and scroll are per world in `ShellLayout.ExplorerViews`; collapsed rows
  stay in `ExplorerCollapsed`.
- **Tools panel.** `ToolsTreeViewModel` lists the ribbon's `create:` commands by category (`CategoryOrder`);
  `ToolsView` is the second tab of the left dock. Dragging uses the string payloads in `ToolDrag`
  (`type:`, `category:`, `ribbon:`) with the system drag; the canvas creates at the drop point
  (`CreateFromPalette(typeKey, at)`) and the ribbon (`RibbonView.DropPayload`) adds or reorders.
- **Ribbon.** `RibbonViewModel.Items` are the resolved entries of `RibbonSettings` (`cat:`, `tool:`, `sep`; null means the
  default, every type category). Entries whose tool is missing are kept in the file and not shown. Host groups
  (`IsHostGroup`) are menus: File, Edit, Mode, View, Tools.

## World state (Spec 29)

`IWorldState` (Scripting) is implemented by `SqliteWorldState` (Hosting): one SQLite file per world,
`<library>/state/<world id>.db`, opened on the first write (WAL, `max_page_count` cap of 50 MB, values up to 1 MB). Keys
live in a `kv(scope, key, value)` table with scopes `obj:<id>`, `workspace` and `shared`; script tables are stored as
`t_<name>` with identifier-checked names and parameterized queries. Scripts reach it through the `State` global
(`ScriptState`, `StateTable`); only trusted worlds have it. App sessions get no state (island rule, tested).
`WorldLibrary` copies the file on Duplicate and deletes it on Delete forever; export is `VACUUM INTO`, import checks the file
(`Inspect`) and then restores it with the backup API. The host's World menu has World state…, Export state… and Import state….

## Scripted containers (Spec 36)

`World.Create(..., parent)` and `handle.MoveTo(parent, index)` go through the existing `CreateObjectCommand` and
`ReparentCommand`, so the containment rules and their messages are the editor's. `World.Clone` and the editor's
Paste share `SubtreeCopy` (core): new IDs, references inside the copy follow the copies, references outside are
kept, and a clone is one `RestoreObjectsCommand` (one undo step) with limits of 500 objects per clone and 20,000
per world.

## World files (Spec 41)

- **Contents and names are apart.** Contents are in `Files/<world id>/<first two>/<sha-256>` in the library (`IContentStore`,
  `DiskContentStore`), written once and never modified. Names, folders and dates are a `FileTree` in the world snapshot, immutable like
  the objects, so history versions stay small and undo is putting entries back. Only a checked hash ever becomes a path on the computer.
- **Order of saving:** contents are stored and flushed before a command can name them; then the world file; then
  `Files/<world id>/index.json`, a copy of the names for *Recover files…*. A crash in between leaves at worst an unused content.
- **Commands:** every change is a `FileCommand`, checked and applied by `FileCommandApplier`. It publishes one `FilesChanged` change on the
  root, with what happened to which paths. Undo is always one `SetFileEntriesCommand`.
- **Clean-up** (`WorldLibrary.CleanUpAsync`) deletes a content only when it is over a day old and its hash appears nowhere in the saved world, its
  history folder, or what the caller says is in use (the open world, undo, app instances). If one saved version can't be read, it deletes nothing.
- **Packages:** a world or app with files travels as a zip of the document and `files/<hash>` (`ZipPackage`); reading one checks every
  name, size and hash before the library changes. A document may carry small contents inline (`"text"`, `"base64"`); samples do.
- **Format 6** adds `"files"` to a world and to an app document. **Limits** are per computer (`WorldFileLimits`) and refuse growth only.

**File types.** An extension adds one with `builder.AddFileType(new FileTypeDefinition("vendor.playlist", "Playlist", ["m3u"]))` (SDK
1.10) and shows it with `AddFileViewer`, `AddFileEditor` and `AddFileThumbnail` from `ObjectWorld.Extensibility.Avalonia`. The manifest
lists the same types under `fileTypes` (`id`, `name`, `extensions`); registration fails when the two differ. A viewer gets an
`IFileContext` (name, type, size, stream, `Save`), never a path on the computer.

- `FileTypeCatalog` (Hosting) says which type a name means: a built-in type first, then by ID. `FileViewRegistry` (Desktop) holds the views.
- A saved world lists the file types it uses, with names, under `requires` / `fileTypes`. `TypeRegistry.FileType` keeps those of missing
  extensions, so a file without its extension is unchanged, survives saving and says what it needs.
- `FileView` shows one file. When an extension's viewer fails (made, laid out, or later in an event), a message takes its place.
- The built-in types are in `BuiltInFileTypes` (Hosting), their views in `FileEditors.cs` (Desktop). `TextFileModel` is the one open text of a
  file in a world: all its editors share it, it keeps the encoding and line endings, and it writes after a second's pause, when focus
  leaves and at `WorldRuntime.FlushFiles` (every save calls it). When a file changes under unwritten typing the user chooses; closing
  without an answer keeps both, the typing as "name (my changes)".
- A table file (`.owtable`, `TableFile`) is JSON with the column types and one row a line.

**In the window.** `FilesViewModel` and `FilesView` are the Files pane and the File browser control (`FileBrowserView`). `FileWindows` holds the
windows of open files, `ExternalEdits` the copies being edited in another program (only `Program` turns it on, so no test can start one).

**Completion.** `[WorldFilePath]` on a string parameter makes the code editor offer paths (`WorldCompletion`), from the host world in an app and
from the app's own files after `App.Files`; `BindingCompletion` does the same after `{file:`. `scripts/uia-check-world-files.ps1` walks through
the pane in the real app, and `samples/files.oworld.json` (`FilesSample`) has one file of each built-in type and an app that keeps notes.

**Objects that are links to files** (§10). A type with a `LinkedFile` (`LinkedFileDefinition`) keeps some of its properties in a file:
Document its `kind`, `content`, `columns` and `readOnly` (`DocumentFiles.Link`), Spreadsheet its `workbook` and `readOnly`. Extensions
can do it too (SDK 1.11). The properties stay in the running snapshot, so scripts,
bindings, grids and forms read them as before; `WorldDocumentSerializer` leaves them out of the saved object.

- `CommandApplier.SyncLinkedFiles` keeps the two alike inside one command: a property change writes the file, a file change sets the
  properties and raises the usual notices. `ObjectSnapshot.LoadedFile` says which contents the properties were read from.
- `WorldRuntime.Contents` reads the files of all linked objects when it is set. A snapshot from a file that was never given its
  contents has empty properties, so restore a loaded document with `WorldEnvironment.Restore`.
- A missing or unreadable file gives a `fileStatus`, and writes are refused: a file that couldn't be read is never overwritten.
- A new object's file has the object's own ID, so samples and redo are repeatable. A copy is detached first and gets its own file.
- `ReferencedFile` (Desktop) is for a control that only shows a file, such as Image with `worldFile` (`file:<id>`, or `world-file:<id>` in an app, under its `filesAccess`).

**Older worlds** (`FileConversion`). `WorldLibrary.Open` converts a world whose linked types still keep their contents themselves. It works
everything out in memory, keeps the untouched bytes in `History/<id>/original/`, stores the contents and then saves the world. When the
original can't be kept, the world doesn't open. An object that wouldn't come back the same stays as it is, with a warning. The worlds in
`tests/ObjectWorld.Desktop.Tests/OldWorlds` are real ones from before this; never regenerate them.

**Scripts and apps.** `WorldRuntime.WorldFiles` is a `WorldFileAccess`: what the `Files` global, `{file:/path}` bindings and the `FilesChanged`
event use. In an app's instance it is one for the host world, made by `AppHost.AccessFor`. This is the one exception to the island rule: it
keeps the host world private, offers nothing but files, and looks up the App object's `filesAccess` at every use. The app's own files are
`App.Files`. A File browser in an app is the app's too, so its changes go through the same access.

## Mounted folders (Spec 42)

`IMountSource` (Core, `Mounts`) is the only way to a folder of the computer: list, search, find, open and watch, with nothing that writes
and nothing that says where the folder is. `FolderMountSource` reads a real one. A path is `MountPath` or refused; every name on the way is
looked at (links, junctions, hidden and system ones lead nowhere); and what was opened is asked for its real place before anyone gets it.
Its streams and `MountException` never have the real path. `MountRules` refuses ObjectWorld's own folders, what is in them and what contains
them, compared by real place and by folder identity, so that a link or a network name to them is refused too.

The user's own folders (`PersonalMount`, in the settings file) are the app's: `PersonalMountsViewModel` has no world, says what goes wrong in
dialogs because a world's log can be read by its scripts, and checks `MountRules` again each time a folder is shown. A viewer gets a
`MountedFileContext`, a copy already read in the background, with no world and no path. A drag from there carries only a mark. The one way into a
world is `FilesViewModel.CopyFromMountAsync`, which reads through the `IMountSource`.

Declared mounts are the `mounts` property of the World and App types (`MountDeclarations`: JSON, validated, undoable like any property). The
folder of each is in `MountChoices`, `mounts.json` in the data folder, by world, App object and name; the library's `Duplicated` and
`DeletedForGood` events keep it in step. `ShellViewModel.MountOwner` says whose mounts are shown: an instance's app, the app being edited, or the
world. An instance without a known app gets none rather than the world's. `MountBrowser` is the shared base of both kinds.

Required mounts (§5) have one gate, `ShellViewModel.RequireMountsAsync`: it looks at the folders in the background and, when one isn't
there, has the user asked through `MountAsker` (`RequiredMountsDialog`). Everything in `DocumentViewModel` that shows a saved world passes
it first, on a world only read with `WorldLibrary.Peek`, which converts nothing and doesn't count as opening. So new ways to open a world go
through `TryOpenAsync` or `MayShowAsync`, never straight to `Show`. For apps `AppHost` itself refuses (`AppHostServices.MissingMounts`), which is
what a script's `Launch()` meets; a user's click asks before it gets there.

Scripts reach mounts through `ScriptMounts` (the `Mounts` global) over a session's `MountPort` and an `IMountProvider`, which the host sets:
`DeclaredMounts` for one owner, a world or an App object, never both. It follows the declaration and the choice, and hands out
`GuardedMountSource`s, which ask `MountRules` again while they are used and look for a folder that went until it is back. A
`MountReference` encodes mount and path with a check over the owner's ID; it isn't a secret, only proof that the text wasn't typed.
`CommandApplier` refuses one in any persisted property. Reading a saved world doesn't, so that such a world would still open.

Test mounts (§6) is `RunModeViewModel.Test`: the world is saved, and `ShellViewModel.BeginMountTest` keeps its snapshot and undo histories and
shows a copy with the same ID. While `ShellViewModel.TestMounts` is set, `DeclaredMounts` and `DeclaredMountsViewModel` wrap each source with
`TestMounts.Create`, no folder is required, and `ScriptingViewModel` keeps the state and `App.Store` in memory. Ending it shows the kept snapshot
again; `ReplaceWorld` with another world just forgets it.

`ComputerDependence` (§7) finds what won't travel: a property with a `PathHint` and a value, unless a file of the world is chosen beside it, and
the declared mounts. The inspector and both exports (world, app) use it, so an extension's path property gets the note by its `PathHint` alone.

`scripts/uia-check-mounts.ps1` walks required mounts, `--mount`, browsing and Test mounts in the real app; `MountsSampleTests` checks that the place of
a folder gets into no file but `mounts.json`.

## Music (Spec 43)

`AudioFile.Open` takes a stream, looks at its first bytes (`AudioFormats.Of`) and asks the `IAudioDecoder`s in order; a new format is one class.
It owns the stream, turns every failure into an `AudioException` with a readable message, and keeps samples within -1 and 1.

Three things of the decoders are worked around, each with a test:
- Windows' MP4 reader takes the whole process down on some damaged files, so `Mp4Check` checks the structure first. It is a guard, not a proof.
- Windows can wait forever on a damaged file, so each call has ten seconds; and it starts a FLAC file over whatever place is asked for, so that is read away.
- NVorbis never returns from a seek to the very end, and Concentus.OggFile seeks by page only.

**Files that a script hands over** (SDK 1.15). `WorldFile` and `MountItem` are both an `IFileItem` (Core), so an extension's script handle can take
either without knowing scripting. What is kept is its `Reference`; `WorldRuntime.FindFile` finds it again, in the files this world or app may use
or in its own mounts, and nowhere else. So a reference that crosses the island finds nothing there. `Playlist` holds such references.

`MusicEngine` does everything one after the other on a worker: its methods only ask, its events (on the worker) tell. The device reads samples through
`Fill` on its own thread; `Playing.Lock` keeps that apart from seeking and closing. `ISoundOutput` is the device: `WindowsOutput` is WASAPI in shared
mode and follows the default device, `FakeOutput` in the tests plays when the test lets time pass. A device that fails is a pause, never a failed track.

`PlayerRuntime` owns the engine of a player object. It writes the runtime-only properties and raises the slots, both on the world's dispatcher, and reads the
playlist file. Scripts start it through `PlayForScript`, which needs a trusted world and a `PlayerView` that said it is in interact mode (`Show`); what a script
asks before there is any view waits for the first one. `PlayerControl` is the look, over any engine and without a world; its buttons go straight to the engine.

**One window for several files** (SDK 1.16). `AddFileSetView` registers a view for file types that open together, here the player window (`PlayerWindowView`).
`FileSets` says which files those are, after the user's *Open with…*; `FileWindows.ShowTogether` keeps one window for each view. A file of the world goes
there as a `WorldFileItem`, in an app through what it may do with the world's files, and the window closes with that world or app. A file of a mounted folder
goes there as a `MountedFileItem`, which has a made-up reference and is read through a mount source of its own, so looking in another folder doesn't stop it.

The Music sample's app keeps what it found as a playlist text in `App.Store`, not in a property, because properties that are saved refuse references into a
mount. `MusicSampleTests` runs it with every stand-in and an output that does nothing; `scripts/uia-check-music.ps1` walks it in the real app at volume 0.
