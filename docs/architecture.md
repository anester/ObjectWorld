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

**Behavior engine.** Button.Click comes from user input via `ShellViewModel.ObjectEventRaised`, and
Clock.Tick from `ClockScheduler`. TextBox.Changed is derived from runtime changes to a text box's
`text`, so scripted and typed edits behave alike. Each invocation reads the slot's *current* source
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

## Trust boundaries

- **Script trust:** authored C# runs with the user's full privileges. Imports are limited to keep
  the API surface small, but any .NET API is reachable by its full name, so this is **not a sandbox**.
  `ScriptingSession.Trusted` gates authored behaviors. Worlds created in the current session are
  trusted. M3 makes opened worlds untrusted until the user trusts them for that session. Safe mode
  disables behaviors and clocks regardless of trust. Neither safe mode nor cancellation can stop
  malicious code that is already running.
- **Persistence (M3):** world files will contain data and source text only, never delegates, CLR type
  names, timers or UI state. Loading never executes source.
