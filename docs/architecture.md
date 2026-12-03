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

## Trust boundaries

These are planned and filled in with M2 and M3:

- **Script trust:** authored C# runs with full user privileges. Loading a world never executes
  source until the user trusts it for that session. There is no sandbox.
- **Persistence:** world files contain data and source text only, never delegates, CLR type names
  or UI state.
