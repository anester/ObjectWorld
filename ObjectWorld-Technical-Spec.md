# ObjectWorld
## Technical specification — MVP v0.1

**Status:** Proposed implementation baseline  
**Audience:** Coding agents and maintainers  
**Target:** .NET 10, C#, Avalonia desktop, local single-user runtime

## 1. Vision

ObjectWorld is a Smalltalk-inspired, persistent, live object environment using C# syntax. Users inhabit a world of objects rather than repeatedly launching applications. Objects can be created, inspected, modified, connected, scripted and persisted while the environment runs. The user should be able to build tools inside the world using the same primitives that power user-created tools.

The runtime is authoritative; the desktop is a projection of the runtime. A world is an explicit persistent object graph, not a CLR heap snapshot. Runtime behavior is represented by persisted source and reconstructed on load. The MVP must not promise arbitrary CLR object persistence or arbitrary method replacement.

### 1.1 Design principles

- Everything meaningful in a world has stable identity and can be inspected.
- UI widgets are live objects; their state is not owned by Avalonia controls.
- Direct manipulation, inspector edits and scripts use the same mutation API.
- Change behavior without restarting the world.
- Preserve object identity, references, layout and source across restarts.
- Prefer ordinary C# syntax, with a small explicit runtime API.
- Keep the host recoverable even if world-authored behavior fails.
- Build a useful vertical slice before implementing a generalized language or OS.

### 1.2 MVP non-goals

No OS replacement, arbitrary CLR heap snapshot, general CLR method hot swapping, distributed runtime, collaboration, plugin marketplace, untrusted-code sandbox, full visual designer, arbitrary CLR reflection editing, or compilation of an entire user-defined class hierarchy. No database, server, login or network service is required. Source editing of host/runtime assemblies is outside the MVP. The world desktop is malleable; the trusted recovery shell remains host-owned initially.

## 2. Technology and repository

Use .NET 10, C# with nullable reference types enabled, Avalonia for the desktop, System.Text.Json for persistence, Microsoft.CodeAnalysis.CSharp.Scripting for interactive scripting and Roslyn diagnostics, and xUnit for tests. Choose package versions compatible with .NET 10 and one another; pin them in Directory.Packages.props. Verify restore and build before adding features. Use a simple multiline editor initially; rich syntax highlighting/completion is optional after the runtime works. Use ordinary SDK projects, dependency injection only where it simplifies testing, and no database.

```text
ObjectWorld.sln
src/
  ObjectWorld.Core/          # Object model, schemas, commands, events, runtime
  ObjectWorld.Persistence/   # Versioned snapshots, validation, recovery
  ObjectWorld.Scripting/     # Roslyn compilation, bindings, execution
  ObjectWorld.Desktop/       # Avalonia shell, renderers, inspector, workspace
tests/
  ObjectWorld.Core.Tests/
  ObjectWorld.Persistence.Tests/
  ObjectWorld.Scripting.Tests/
  ObjectWorld.Desktop.Tests/
 docs/
 samples/
```

Dependencies: Core has no UI, persistence or Roslyn dependency. Persistence and Scripting depend on Core; Desktop composes all three. Tests reference only appropriate projects. Core exposes runtime-facing contracts for script evaluation and persistence orchestration, not implementation details. Run on Windows first; avoid Windows-only APIs so Linux/macOS are viable.

## 3. Runtime model

### 3.1 Object identity and schema

Each object has an immutable GUID, stable type key, optional display name, properties, behavior slots, parent/child relationships where supported, and a monotonically increasing revision. Object IDs survive save/reload. Names are labels, not identity; provide a unique-name lookup helper that reports ambiguity. The world has a fixed root object. Visual containment forms an acyclic tree rooted at the desktop; ordinary references may form arbitrary graphs, including cycles.

A built-in type registry describes each supported object type, default values, property types, validation, behavior slots and rendering key. Do not persist CLR assembly-qualified names. Initial types: World, Desktop, Panel, Label, Button, TextBox, Counter, Note and Clock. Counter is nonvisual. Clock is visual and receives host-scheduler ticks. Unknown types are preserved as inert placeholders when possible; never silently drop their data.

Use a closed, tagged value model: null, bool, Int64, double (finite), string, DateTimeOffset, GUID object reference, lists and maps of supported values. Distinguish object references from plain strings and IDs. Represent geometry/color as validated primitives or structured maps. Deep-copy or freeze values at the API boundary so mutations cannot bypass notifications. Reject unsupported CLR objects. Set reasonable size and nesting limits. Reference deletion policy: reject deletion when external inbound references exist; expose explicit clearing/removal first. Deleting a container must either reject nonempty children or use an explicit subtree-delete command.

### 3.2 Suggested contracts

Illustrative interfaces; the agent may refine naming while retaining semantics. Typed object handles wrap identity and delegate all reads/writes to the runtime. They do not own state.

```csharp
public readonly record struct ObjectId(Guid Value);

public interface IWorldRuntime
{
    ObjectHandle Get(ObjectId id);
    ObjectHandle Find(string uniqueName);
    T Create<T>(string? name = null) where T : ObjectHandle;
    IReadOnlyList<ObjectHandle> ListObjects();
    void Delete(ObjectId id);
    event EventHandler<WorldChange> Changed;
}
```

Provide typed handles such as ButtonObject, LabelObject, CounterObject, NoteObject, ClockObject, plus a generic property API for inspector and dynamic access. Handle creation is through a registry rather than reflection-based constructor assumptions. Typed handles are reacquired by ID on reload; reference equality of CLR wrapper instances is not a persistence guarantee.

### 3.3 Mutation and concurrency

Use one logical runtime owner/dispatcher. All state mutation occurs there; background work posts commands to it. For the MVP, the Avalonia UI dispatcher may implement this abstraction; tests use a deterministic dispatcher. Reads return immutable snapshots or are marshaled appropriately. Scripts may await, but resumed writes must marshal back; never block the UI on Task.Result or Wait(). Do not execute user code while holding runtime locks.

Commands include create, set property, rename, reparent, delete, bind behavior, enable/disable behavior. Validate commands before applying; publish change events after state changes, with object ID, changed keys and revision. Coalesce high-frequency drag updates. Preserve event order and isolate observer exceptions. Reject reentrant invalid mutations. Provide a bounded command queue and bounded diagnostics log. MVP commands are individually atomic; an entire script is NOT transactional. Partial side effects after script failure are possible and must be documented.

## 4. User experience

The trusted host shell provides a world canvas, object explorer, inspector, C# workspace, behavior editor and diagnostics panel. A menu/toolbar provides new world, open, save, safe mode/recovery and script execution controls.

### World canvas

A scrollable desktop surface with absolute positioning. Render visual objects from runtime state using a registry of Avalonia renderer adapters. Supports selection, drag, resize (where applicable), z-order, deletion and creation from a palette. Selection state may be host-owned. Canvas adapters translate input into runtime commands. Never persist Avalonia controls. Renderers subscribe to changes and dispose subscriptions when removed. Design selection/drag mode must not accidentally activate a button; provide a clear interact/design toggle.

### Object explorer and inspector

Explorer lists containment and nonvisual objects, supports search by name/type/ID, selection and navigation of references. Inspector shows ID, type, parent, properties, behavior slots and revisions. Editable properties are schema-driven; validation errors are inline and leave old values intact. Show reference targets as navigable links. Expose user-defined property bags only after built-in schema editing works.

### Workspace

Multiline C# editor, Run command, output/errors, selected object binding and execution status. Support expression evaluation and statements. Use fresh script execution state per Run in MVP; persistent data belongs in world objects, not REPL locals. Persist workspace text as world metadata; history may be local and bounded. Provide source line/column diagnostics. Use separate compile and execute steps. A user can inspect a created object immediately without restarting.

## 5. Scripting and live behaviors

### 5.1 Execution contract

Roslyn C# scripting with explicit globals: `World`, `Selected`, `Print(object?)`, `CancellationToken`. Supply references/imports required for typed handles and common C# syntax; do not import arbitrary application internals by default. Restrict the convenience API surface for maintainability, not as a security claim. User scripts execute with the process's OS privileges. Never execute untrusted worlds. Opening a world does not auto-run authored code until explicitly trusted for that session.

Execute one workspace submission or behavior invocation at a time through a bounded scheduler; avoid deadlocks by not synchronously waiting on an event scheduled behind the current script. Workspace scripts and behaviors use the same mutation rules. Compile off the UI thread where practical; run script bodies off UI thread with dispatcher-marshaled world operations. Provide cooperative cancellation and visible busy status. A timeout can request cancellation but cannot forcibly stop arbitrary managed code; do not label it a hard timeout. Document that runaway or blocking code can require process termination. Consider a separate worker process only in a future phase; process isolation alone is not a security sandbox.

### 5.2 Behavior slots

Built-in objects declare allowed event slots: Button.Click, TextBox.Changed, Clock.Tick. A behavior record holds slot, source, enabled status and optional metadata. Compile source into a callable script runner with `World`, `Self`, `Event`, `Print`, `CancellationToken` globals. `Self` is a typed or generic live handle; `Event` is a documented immutable payload. Each behavior invocation gets its own globals; cache compiled runners keyed by source and binding configuration, not invocation state. Use explicit persisted object references in properties for cross-object wiring; do not persist delegates or captured CLR closures.

When a user edits a behavior, compile candidate first. On success replace the active source/runner atomically; on failure retain previous working behavior and show diagnostics. Persist the active source, and optionally keep failed draft separately. On reload compile lazily or during trusted activation; compilation failures disable the affected slot and remain visible. Runtime exceptions are caught at the invocation boundary, logged with object and slot, and do not crash the shell in ordinary recoverable cases. Repeated failures disable the slot. Prevent unbounded recursive event chains with a propagation budget and queue cap; coalesce ticks and avoid overlapping clock invocations. Suppress behavior dispatch while restoring snapshots.

### 5.3 Example user experience

The following is the proposed public scripting API, not existing implementation. Implement this scenario as the first integration fixture.

```csharp
var count = World.Create<CounterObject>("Count");
var label = World.Create<LabelObject>("CountLabel");
label.Text = "0";
label.X = 40;
label.Y = 40;

var button = World.Create<ButtonObject>("Increment");
button.Text = "Click me";
button.X = 40;
button.Y = 90;
button.SetReference("counter", count.Id);
button.SetReference("label", label.Id);
button.SetBehavior("Click", """
    var counter = World.Get<CounterObject>(Self.GetReference("counter"));
    var label = World.Get<LabelObject>(Self.GetReference("label"));
    counter.Value++;
    label.Text = counter.Value.ToString();
    """);
```

`Create<T>` places visual objects under the desktop by default. Generic `Get<T>`, typed handles, named reference slots and behavior APIs must be implemented to support the example. Behavior source is evaluated as C# statements, with explicit globals. Clicking increments the counter and updates the label. Editing Click to increment by 10 changes the next click without resetting state. Renaming targets does not break ID-based wiring. Save and reopen restores all objects and the behavior source; clicking after trust resumes from the saved counter value.

## 6. Persistence

Use a versioned JSON world document stored in a user-selected local file (suggested extension `.oworld.json`). Include format version, world ID, root ID, objects, type keys, properties, references, hierarchy/order, behavior source and workspace metadata. No binaries, compiled delegates, Avalonia state, runtime timers or active script execution state. Example abbreviated document:

```json
{
  "formatVersion": 1,
  "worldId": "<guid>",
  "rootId": "<guid>",
  "objects": [
    {
      "id": "<guid>",
      "type": "button",
      "name": "Increment",
      "parentId": "<desktop-guid>",
      "properties": { "text": { "kind": "string", "value": "Click me" } },
      "references": { "counter": "<counter-guid>" },
      "behaviors": { "Click": { "source": "...", "enabled": true } }
    }
  ]
}
```

The full schema must include valid root/desktop records and defined geometry/order representation. Capture a consistent immutable snapshot on the owner dispatcher; serialize and write off-thread. Serialize saves so older snapshots cannot overwrite newer ones. Write a temporary file in the destination directory, flush, then replace/rename using platform-appropriate atomic semantics; retain a previous known-good backup. Preserve dirty state if changes occurred after snapshot revision. Do not claim power-loss durability beyond supported filesystem guarantees. Autosave to a separate recovery file, not over a manually saved version, after a configurable idle interval. Handle save failure visibly.

Load in stages: parse with limits; validate version/IDs/types/references/hierarchy; migrate known older formats; build objects and resolve references in two passes; initialize renderers; only then activate trusted behaviors/timers. Reject corrupt documents and unsupported future versions without overwriting them or destroying the currently open world. Provide recovery open from backup and safe mode that disables authored behavior. Preserve unknown properties/type records if safe to round-trip. Snapshot trust is session-local and should reset on each open; loading data itself must not execute authored source. Include explicit close/open handling for dirty worlds.

## 7. Scheduling and lifecycle

A host-owned scheduler supplies Clock.Tick events, with UTC timestamps and local display formatting. Timers are created from object configuration after world activation, disposed on deletion or world close, and paused in safe mode. Do not serialize timer instances. On close, stop intake, cancel queued work, dispose subscriptions and wait only a bounded interval for cooperative shutdown. If a script cannot stop, prompt for host restart rather than allowing stale handles to mutate another world. Handles are scoped to a world instance and fail when that instance is closed.

## 8. Diagnostics and safety

Maintain bounded structured logs with timestamp, severity, world/object IDs, slot, source diagnostics and exception summary. Surface errors without losing editor text. Provide a trusted recovery path, disable all scripts, disable individual slots, and reopen a backup. On startup default to no automatic execution of previously saved source until user trust. Clearly warn that C# scripts can access files, network, processes and other machine resources with current user privileges; references/import restrictions are not a sandbox. Never market cancellation or safe mode as protection from malicious code already running. Avoid automatic network calls and telemetry.

## 9. Implementation sequence

### M0 — Skeleton and core graph

Create projects, package management and build/test instructions. Implement IDs, tagged values, schemas, registry, dispatcher and commands. Test invariants and notifications. No UI required to prove this milestone.

### M1 — Desktop projection

Implement shell, palette, canvas, explorer, inspector and typed handles. Create and manipulate Label, Button, Panel and Counter through commands; UI updates reflect changes. Demonstrate drag and property editing without scripts.

### M2 — C# workspace and live behavior

Integrate Roslyn, globals, diagnostic output, behavior slots and scheduling. Implement the counter example. Verify live edits, failed compilation retention, exception recovery and event limits. Add Note, TextBox and Clock.

### M3 — Persistent worlds

Implement versioned serialization, two-pass load, backup/recovery, dirty tracking, trust gating and lifecycle cleanup. Demonstrate counter round trip and behavior edit round trip. Validate malformed inputs.

### M4 — MVP polish

Add reference navigation, design/interact toggle, safe mode, sample world, documentation and manual smoke tests. Confirm startup from a clean clone and a reproducible build. Defer all larger extensions until acceptance criteria pass.

## 10. Acceptance criteria and test matrix

| ID | Scenario | Expected result |
|---|---|---|
| A01 | Create button through workspace | New live canvas object and explorer entry appear |
| A02 | Edit text via inspector and script | Both views reflect same runtime state |
| A03 | Move/resize object | Runtime geometry changes and persists |
| A04 | Run counter example | Click increments counter and updates label |
| A05 | Edit Click behavior live | Next click uses new behavior; identity/state unchanged |
| A06 | Submit invalid C# behavior | Diagnostics shown; last valid behavior still works |
| A07 | Behavior throws | Logged; shell remains responsive for recoverable exceptions |
| A08 | Save and reopen world | IDs, values, references, hierarchy and source match |
| A09 | Restore cyclic ordinary references | Both references resolve by original IDs |
| A10 | Attempt cyclic containment or invalid property | Command rejected, graph unchanged |
| A11 | Rename referenced target | Behavior remains functional |
| A12 | Delete referenced object | Rejected until inbound reference cleared |
| A13 | Open corrupted or unsupported file | Current world retained; actionable error |
| A14 | Open world without trust / safe mode | Authored behavior does not execute |
| A15 | Close world or delete clock | No stale ticks/subscriptions or cross-world writes |
| A16 | Save fails or revision changes during save | Existing valid file preserved where filesystem permits; dirty state accurate |
| A17 | Recursive event chain | Bounded dispatch; diagnostic, no uncontrolled queue growth |
| A18 | Build/test from clean clone | Documented restore, build, test and desktop launch commands work |
| A19 | Cancel cooperative script | Cancellation observed, status resets, existing side effects retained |

Core tests: identity, registry, typed values, immutable snapshots, commands, revisions, event ordering, containment and deletion rules. Persistence tests: round-trip graph equality, malformed documents, backup, migrations, unknown types and save races. Scripting tests: actual Roslyn compilation, globals, typed handles, behavior replacement, exceptions, cancellation, trust and scheduling. Desktop tests: renderer mapping and view-model behavior; add Avalonia headless tests where practical and document manual checks for drag/resize and native window behavior. Do not substitute mocked script evaluation for the core end-to-end fixture. Use deterministic time/dispatcher test doubles. No requirement for arbitrary runaway scripts to be forcibly terminated.

## 11. Future architecture — deliberately deferred

- User-defined object types and property schemas, prototype inheritance/composition, live method dictionaries, and explicit schema migration for existing instances.
- Persistent reactive bindings and dependency tracking between object properties.
- World-authored tools: inspector, browser, file manager, scheduler and debugger built from world objects, with a minimal trusted host recovery shell.
- Object-level undo/redo, history, version control and world diff/merge.
- Better editor with completion, semantic diagnostics and navigation; optional Monaco or Avalonia-native editor.
- Inter-world object packages, capability-aware external services, process-isolated script execution, remote access and collaboration.
- Optional event journal, snapshots, portable object libraries, debugger and live code exploration.

## 12. Coding agent instructions

Implement milestones in order. Start with M0 and the smallest runnable vertical slice; do not attempt all future features. Keep core APIs independent from Avalonia and Roslyn. Prefer explicit models and commands over speculative abstractions. Use ordinary C# naming and straightforward code. Do not introduce EF, a database, web server, microservices, complex plugin architecture or an entire language implementation. No silent data loss. Do not claim full Smalltalk-style image persistence or secure sandboxing.

Before implementation, produce a short repository plan and list any material deviations from this specification. Verify package compatibility against actual restore. After each milestone, run build/tests, fix failures, and update README with working commands and known limitations. Do not mark tests passing without executing them. Deliver source code, test suite, README, sample world (or deterministic sample generator), and an architecture note identifying persistence and script trust boundaries. Suggested commands from repository root: `dotnet restore`, `dotnet build`, `dotnet test`, `dotnet run --project src/ObjectWorld.Desktop`. Keep the project runnable between milestones.

Definition of done: all MVP acceptance scenarios are verified by automated tests or documented manual smoke checks, the sample counter world is demonstrable across restart, and the user can modify its behavior live with ordinary C# syntax. Document anything not implemented or not verified.
