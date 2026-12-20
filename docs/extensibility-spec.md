# ObjectWorld extensibility: design specification

**Status:** E0–E7 are implemented (see [architecture.md](architecture.md#extensibility-e0)). Product
decisions are recorded in §11.

**Verification:**
- SQL Server 2022, PostgreSQL 17 and Redis 7 pass every real-server integration test, run on a k3s
  cluster through `scripts/k8s-test-databases.ps1`. These cover:
  - read-only enforcement: SQL Server rolls writes back; PostgreSQL's READ ONLY transaction refuses
    them; Redis refuses write commands;
  - bound parameters resisting injection;
  - server-side cancellation.
  - The first run found two bugs that unit tests had missed: Redis RESP3 nested `ZRANGE … WITHSCORES`
    pairs, and a test helper leaving the dispatcher's thread.
- HTTP is fully tested against a local server.

**Deviations so far:**
- The approval hash covers every file in the extension folder, not just the entry assembly (§6.4),
  so a swapped dependency also requires approval again.
- `--trust-extension-folder` (§9) arrived in E1 rather than E4, because the author needs it from
  the first extension onward.
- Visual types must declare `x`, `y`, `width` and `height` (`BuiltInTypes.GeometryProperties`).
  The catalog enforces this.
- `requires` entries also list the extension's `types` (§7.3). That way a world opened without the
  extension can say which objects need it, and saving writes the requirement back unchanged.
- The event sink (`IObjectEventSink`) and the runtime provider hook live in Core rather than
  Extensibility, because the behavior engine (Scripting) implements the sink.
- A world record whose `typeVersion` is older than the installed schema, for a type with no
  `MigrateProperties`, is rejected with an explanation instead of being loaded unmigrated.
- Concurrent awaiting (§7.1) uses a single-threaded script event loop. Exactly one synchronous
  section runs at a time on a dedicated script thread, and awaits yield it to other jobs. That is
  simpler to reason about than releasing a slot in a multi-threaded worker. A grid binds to its
  source through a named *reference* (`source`) rather than a reference-kind property (§5.2), so
  existing link navigation and deletion rules apply unchanged.
- Scripts read secrets through a `Secrets` global (`Secrets.Get(name)`) rather than `World.Secrets`
  (§7.4). It keeps `IWorldRuntime` free of host services and is trust-gated the same way.
- Deploy-on-build (§9) copies to a repo-local `artifacts/extensions/` loaded by a launch profile,
  instead of `%LOCALAPPDATA%/ObjectWorld/Extensions/`. Building the solution never writes into the
  user's real extension folder, and no approval store entries are created during development.
- The grid is a small purpose-built control (header buttons plus a virtualizing list) rather than
  Avalonia's DataGrid package. It is read-only, needs no data binding to dynamic columns, and keeps
  the extension's dependencies to the shared SDK.
- The shared SQL layer (§8.1, `objectworld.sql`) is an SDK assembly, `ObjectWorld.Extensibility.Sql`,
  loaded once by the host, rather than a library each connector bundles. A bundled copy would give
  each connector's load context its own `SqlQueryObject` type, and scripts could not use them
  interchangeably.
- Query parameters are a `parameters` map property. Scripts set them with `SetParameter`; the
  inspector edits list and map properties entry by entry, each with a value kind (text, integer,
  number, boolean, date/time or null) so a SQL parameter can be bound as a number.
- **SDK 1.1** adds inspector hints that the spec did not list:
  - `ObjectTypeDefinition.ReferenceSlots` declares the references a type expects (e.g. a query's
    `connection`), restricted by target type keys and/or a capability. The inspector shows each slot
    as a picker of suitable objects. References stay free-form at runtime; undeclared ones still show
    as links.
  - `ObjectTypeDefinition.Capabilities` holds free-form roles. `data-source`
    (`DataSources.Capability`) marks types a grid's `source` slot (`DataSources.SourceSlot`) offers.
  - `PropertyDefinition.Multiline` gives long text (SQL, request bodies) a multi-line editor.
  - `IRefreshable` and `DataSources.AutoRefreshProperties` let the host run a data source on its
    own: on open, after input changes (`autoRun`) and on an interval (`refreshSec`). This happens
    only in trusted worlds outside safe mode.

  The in-repo extensions require SDK 1.1. Extensions built for 1.0 still load.
- **SDK 1.2** adds host UI, answering the open question in §11.
  - Extensions can contribute dockable **panels**, which the user opens from the View menu, and
    **Tools-menu commands**. Both receive an `IToolContext` for the current world.
  - The first user is `objectworld.sqltools`: a SQL schema browser panel, and a command that tests
    every SQL connection.
  - Extensions still cannot replace or change built-in UI. See architecture.md, "Host UI".
- HTTP endpoints are read-only by default (GET and HEAD), consistent with the database connectors.
  They don't follow redirects and refuse paths that leave the base host, so credentials stay with the
  configured API. Each endpoint owns a pooled `HttpClient` rather than using a host
  `IHttpClientFactory` service (§4.8); a shared factory can come later if several extensions need
  common proxy or certificate settings.

**Builds on:** [ObjectWorld-Technical-Spec.md](../ObjectWorld-Technical-Spec.md) (MVP v0.1) and [architecture.md](architecture.md).
**Audience:** Maintainers, extension authors, and coding agents implementing it.

## 1. Goal

ObjectWorld should be able to do real work: show and edit business data, query databases and call
web APIs. That requires functionality nobody can predict in the core. Third parties, or the user,
should be able to:

1. Reference a small, stable set of ObjectWorld assemblies from an ordinary .NET class library.
2. Define new object types in it: visual ones (data grid, chart, form) and nonvisual ones (database
   connection, REST endpoint, file watcher).
3. Drop the built output into an extensions folder. On the next launch ObjectWorld loads it, and the
   new types appear in the palette, the inspector, scripts and saved worlds just like the built-ins.

The built-in types should eventually be implemented through the same API. That is the test that the
API is good enough.

### 1.1 Design principles

- **Extensions add types, not new kinds of state.** An extension object is an ordinary world object:
  GUID, type key, schema-validated properties, references and behavior slots. It persists, inspects
  and scripts through the existing machinery. The command, value and persistence model is unchanged.
- **Live resources live beside the world, not in it.** Connections, HTTP clients, timers and query
  results are runtime companions of objects. They are never serialized and are rebuilt on load, the
  same way timers are today.
- **Extensions are trusted host code.** A loaded extension DLL runs with full process privileges
  from launch, more than a world script, which needs per-session trust. The loading policy reflects
  that (§6).
- **Opening a world never does IO by itself.** No connection, query or HTTP call happens until a
  trusted behavior, a script or an explicit user action asks for it.
- **Secrets never go in world files.** Connection strings with passwords and API keys are referenced
  by name and resolved from a local secret store (§7.4).
- **A missing extension never destroys data.** A world that uses an uninstalled extension loads with
  inert placeholders (this already works) and saves back unchanged.

### 1.2 Non-goals (first version)

- Unloading or hot-reloading extensions without a restart.
- Sandboxing extension code. As with scripts, nothing here is a security boundary.
- An extension marketplace, automatic downloads or updates.
- Worlds that load extensions on their own. Only the user installs extensions; a world can only
  *declare* what it needs.
- Extensions that replace or modify built-in types or host UI. Adding panels and Tools-menu commands
  arrived in SDK 1.2; replacing built-in menus or panes is still a later phase.
- Editing data in place. Grids are read-only, and writing back to a database (transactions,
  conflicts, validation) is a later phase. Scripts can still issue writes explicitly where a
  connection allows them (§5.4).
- Third-party distribution: package signing, publisher verification, a project template and a
  test-helper package. For now there is a single author (§11).

## 2. Two kinds of extension type

Both kinds use the same registration API. The difference is which optional parts they supply.

| | Visual (data grid, chart, form) | Nonvisual (SQL connection, REST endpoint) |
|---|---|---|
| Lives under | Desktop or a panel | World root |
| Schema (properties, slots) | Yes | Yes |
| Typed script handle | Yes | Yes, usually with async methods |
| Runtime companion (§4.3) | Optional (e.g. a selection cache) | Usually: connection, client, cache |
| Renderer (Avalonia view) | **Required** | None; shown only in explorer and inspector |
| Inspector actions (§4.5) | Optional | Common: "Test connection", "Run query" |
| Raises events | User input (e.g. `RowSelected`) | IO results (e.g. `Completed`, `Failed`) |

Most real work combines them. A `sql.query` object (nonvisual) produces a result, and a
`grid.datagrid` object (visual) references it and displays it (§5).

## 3. Assemblies an extension references

Today extension-relevant types are spread across `ObjectWorld.Core` and `ObjectWorld.Desktop`, and
the desktop's view base class is an internal implementation detail. Split them so that a nonvisual
extension never depends on Avalonia:

| Assembly | Depends on | Contents | Referenced by |
|---|---|---|---|
| `ObjectWorld.Core` (existing) | — | Values, schema, commands, runtime, handles | Every extension |
| `ObjectWorld.Extensibility` (new) | Core | Extension entry point, registration builder, runtime companions, events, actions, data sources, secret and HTTP services, threading helpers | Every extension |
| `ObjectWorld.Extensibility.Avalonia` (new) | Extensibility, Avalonia | `ObjectView` base (moved from Desktop), renderer registration, editor helpers | Visual extensions only |

These three are the **SDK**. They are versioned together as one SDK version (e.g. `1.0.0`), shipped
in the app directory, and also packaged as NuGet packages, `ObjectWorld.Sdk` and
`ObjectWorld.Sdk.Avalonia`, for authoring. The SDK package marks the ObjectWorld and Avalonia
references `Private=false` and `ExcludeAssets=runtime`, so extensions never ship their own copies
(§6.3).

### 3.1 API stability

- Public SDK types follow semantic versioning. Minor versions only add; breaking changes bump the
  major version.
- Everything not in the three SDK assemblies (Desktop view models, Scripting internals, Persistence)
  is host-internal and may change at any time.
- An extension declares the SDK range it was built for. The host refuses to load an extension whose
  declared major version differs from its own (§6.2).
- A public API analyzer baseline (`PublicAPI.Shipped.txt`) is checked in for each SDK assembly, so
  accidental breaking changes fail the build.

## 4. The extension API

### 4.1 Entry point

```csharp
[assembly: ObjectWorldExtension(typeof(AcmeDataExtension))]

public sealed class AcmeDataExtension : IObjectWorldExtension
{
    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(SqlConnectionType.Definition)
               .WithHandle((world, id) => new SqlConnectionObject(world, id))
               .WithRuntime(ctx => new SqlConnectionRuntime(ctx))
               .WithAction("test", "Test connection", (obj, ct) => obj.TestAsync(ct));

        builder.AddScriptImport("Acme.Data");
    }
}
```

- `Register` is called once at startup, before any world exists. It only *describes*: it must not
  perform IO, start threads or keep static state about worlds.
- Exceptions thrown from `Register` disable that extension (logged, shown in Extensions dialog) and
  leave the rest of the app working.
- Registration is all-or-nothing per extension: if any of its type keys collide with an existing
  key, none of its registrations are applied.

### 4.2 Types

Extension types use the existing `ObjectTypeDefinition` (properties, slots, containment, render key),
extended with:

- **Namespaced type keys.** `"<vendor>.<name>"`, lower case, e.g. `acme.sqlconnection`. Built-in keys
  stay unprefixed and are reserved. The key is the persisted identity: it never changes once worlds
  use it.
- **`SchemaVersion`** (integer, default 1), plus an optional
  `MigrateProperties(int fromVersion, IDictionary<string, WorldValue> properties)` hook. Object records
  in world files gain a `typeVersion` field (format version 2, §8). On load, older records are
  migrated; newer records than the installed extension are loaded as read-only placeholders, never
  silently down-converted.
- **Per-property flags:**
  - `Persisted` (default true). When false, the value is runtime-only: it is not saved and resets to
    its default on load. Use it for status fields such as `lastRunAt` or `rowCount`, so status changes
    neither bloat files nor mark the world dirty.
  - `Secret` (default false). The value is a secret *name*, resolved through the secret store and
    shown masked in the inspector (§7.4).
  - `Category` and `Description`, for grouping and help in the inspector.
- **Palette metadata:** display name, category ("Data", "Controls", "Web"), and an optional icon
  resource.

### 4.3 Runtime companions

A runtime companion is a CLR object that the host creates *next to* a world object to hold
non-persistent live state: a connection pool, an `HttpClient`, the last query result.

```csharp
public interface IObjectRuntime : IAsyncDisposable
{
    /// Called on the world dispatcher when the object's properties change.
    void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys) { }
}

public sealed record ObjectRuntimeContext(
    IWorldRuntime World, ObjectId Id, IExtensionServices Services,
    IObjectEventSink Events, CancellationToken WorldClosing);
```

Lifecycle and rules:

- Created **lazily**, on first use by a handle method, action or renderer, after the world is
  active. Never created during load, so opening a world performs no IO.
- Disposed when the object is deleted, when the world closes, and at app exit. Disposal gets a
  bounded time (default 2 s), after which the host logs and continues.
- `WorldClosing` is cancelled when the world closes. Every IO operation must observe it, so a closed
  world can never be written to (the same guarantee scripts already have).
- Runtimes may run on any thread. They never mutate world state directly: they go through handles,
  which marshal writes, or through `IObjectEventSink`.
- Exceptions from runtime methods are caught at the host boundary, logged with object ID and type, and
  surfaced to the caller (script exception, action error). They never crash the shell.
- Companions are looked up with `world.GetRuntime<T>(id)`. They are host-owned: handles stay
  stateless views (spec §3.2), and companions are not identity.

### 4.4 Typed handles with methods

Extensions provide typed handles exactly like `CounterObject`. Their methods are the main way scripts
do real work:

```csharp
public sealed class SqlQueryObject : ObjectHandle
{
    public string Sql { get => GetString("sql"); set => Set("sql", WorldValue.Of(value)); }

    public Task<DataResult> RunAsync(CancellationToken ct = default) =>
        World.GetRuntime<SqlQueryRuntime>(Id).RunAsync(ct);
}
```

- IO methods are `async`, accept a `CancellationToken`, and are expected to be called from the script
  worker, never from the UI thread. Behavior and workspace globals already supply `CancellationToken`.
- Handle methods may raise the type's events (`Completed`, `Failed`). Behaviors bound to those slots
  run through the existing behavior engine, which enforces chain-depth limits and failure disabling.
- **Completion in strings.** Mark a `string` parameter so the code editor offers names inside its
  quotes (spec 4 §7). The attributes live in `ObjectWorld.Core.Handles`:
  - `[WorldObjectName]`: object names. On a generic method (`Find<T>`), only objects whose handle is a `T`.
  - `[PropertyKey]`: property keys of the receiver's type (or of the object the receiver resolves to).
  - `[SecretName]`: secret names, never values.
  - `[CompletionNames(typeof(MySource))]`: names from your `ICompletionNameSource`, given the receiver's
    `ObjectSnapshot` when the editor can resolve it (`Self`, `Selected`, a lookup by a literal name, or
    a variable set from one). The source needs a public parameterless constructor, runs off the UI
    thread, and must only read the snapshot. `SqlQueryObject.SetParameter` uses `SqlParameterNames`.

### 4.5 Inspector actions

An action is a named, parameterless operation shown as a button in the inspector, e.g. "Test
connection" or "Run now", so users can do real work without writing a script.

- Actions run on the script worker, through the same queue, cancellation and status display as
  workspace runs. They never run on the UI thread.
- Actions are user-initiated, so they run even when the world is untrusted. That makes "Test
  connection" usable before deciding whether to trust a world's behaviors. Behaviors triggered
  *as a result* of an action still follow trust and safe mode.
- An action's result or error is shown in the workspace output and diagnostics.

### 4.6 Events

Today the behavior engine hard-codes Click, Changed and Tick. It is generalized:

- Any slot declared by a type can be raised through
  `IObjectEventSink.Raise(ObjectId source, string slot, WorldValue? data = null)`.
- `BehaviorEvent` gains `Data` (a `WorldValue`, typically a map such as
  `{ rows: 42, elapsedMs: 120 }`). The existing fields stay.
- Raising is thread-safe. The host marshals to the dispatcher, then applies trust, safe mode,
  chain-depth and queue limits as today.
- The built-in slots are re-expressed with this mechanism, which keeps the engine generic.

### 4.7 Visual extensions (renderers)

- `ObjectView` moves to `ObjectWorld.Extensibility.Avalonia` as the public base class. Its contract
  is unchanged:
  - `Update(ObjectSnapshot)` is pushed in by the host.
  - The interactive part is declared through `InteractiveContent`, and the host disables it in
    design mode.
  - Geometry, selection chrome, drag and resize are handled by the base class.
- Registered with `builder.AddRenderer("acme.datagrid", ctx => new DataGridView(ctx))`. The context
  exposes the shell's mode, selection, `RaiseEvent(slot, data)` for user input, command execution, and
  data source resolution (§5).
- A renderer that throws, in construction or `Update`, is replaced by the placeholder view for that
  object, with a diagnostic. The rest of the canvas keeps working.
- Renderers run on the UI thread and must not do IO. They show data that runtimes have already
  produced.

### 4.8 Host services available to extensions

`IExtensionServices` gives runtimes and actions controlled access to host facilities, so extensions
do not each reinvent them:

- `ISecretStore`: resolve a secret name to its value (§7.4).
- `IHttpClientFactory`: shared, pooled HTTP clients with sensible timeouts, and a shared proxy and
  certificate configuration.
- `DiagnosticsLog`: structured logging into the existing diagnostics pane.
- `TimeProvider`: the shared clock, faked in tests.
- `IsTrusted` and `TrustChanged` (SDK 1.3): whether the world is trusted and not in safe mode.
  Runtimes that touch the machine on their own (the files extension) do nothing while it's false.
- `IDataSourceRegistry`: publish and resolve data results (§5).

Help (SDK 1.4): `builder.AddHelp(IHelpProvider)` registers help topics (`HelpTopic`: id, title, Markdown body,
types, keywords, path, order). `builder.AddHelpResources(assembly)` is the usual form: every embedded resource named
`Help.*.md` becomes a topic, read lazily. Optional front matter between `---` lines sets `id` (default
`<extension id>/<file name>`), `types`, `keywords` (comma-separated), `path` (`/`-separated) and `order`; the title is the
first `# ` heading.

## 5. Data: from a query to a grid

Real work mostly means moving tabular data. The value model (spec §3.1) deliberately limits
collections to 10,000 items and persists everything. That is wrong for query results, which are
large, transient and re-fetchable. So data flows through runtimes instead of properties.

### 5.1 `DataResult`

An immutable tabular result shared by all data extensions:

```csharp
public sealed class DataResult
{
    public IReadOnlyList<DataColumn> Columns { get; }      // name + WorldValue kind
    public int RowCount { get; }
    public WorldValue GetValue(int row, int column);       // tagged values, same model as the world
    public DateTimeOffset ProducedAt { get; }
    public bool Truncated { get; }                         // hit the configured max rows
    public WorldValue ToWorldValue(int maxRows = 1000);    // list of maps, for storing small results
}
```

- Cells use the existing `WorldValue` kinds, so scripts, grids and persistence share one type system.
  Database types map onto them: decimals to double (documented loss) or string, binary to "not
  supported". Each connector defines its exact mapping.
- Results are capped (default 100,000 rows, configurable per object), and the `Truncated` flag is
  shown in the grid.
- Results are never persisted automatically. A script that wants to keep one stores
  `result.ToWorldValue()` in a property, within the normal value limits.

### 5.2 Data sources and binding

- A nonvisual object whose runtime implements `IDataSource` publishes its current `DataResult` and
  raises a runtime-only `ResultChanged` notification. This is not a world change: no revision bump,
  no dirty flag.
- A visual object binds to it through an ordinary persisted *reference* property, e.g.
  `source → Orders query`. The renderer resolves the reference to the runtime's `IDataSource` and
  subscribes, disposing the subscription with the view.
- Wiring is therefore by object ID: it persists, survives renames, and fits the explorer and
  inspector link navigation that already exists. Reference deletion rules (spec §3.1) prevent
  deleting a query that a grid still uses.
- This is deliberately not a general reactive binding system, which spec §11 defers. It is one
  narrow, typed channel: tabular data from a source to a viewer.

### 5.3 Worked example

```csharp
// Workspace or behavior, on the script worker:
var orders = World.Find<SqlQueryObject>("Open orders");
orders.Sql = "select id, customer, total from orders where status = 'open'";
var result = await orders.RunAsync(CancellationToken);  // runtime opens the connection, queries
Print($"{result.RowCount} open orders");                // the bound grid updates automatically
```

The world file stores: a `acme.sqlconnection` with provider and a *secret name* for the connection
string; a `acme.sqlquery` with its SQL text and a reference to the connection; a `acme.datagrid`
with geometry and a `source` reference to the query. It stores no rows and no password.

### 5.4 Read-only connections

A grid is read-only, but a query object runs whatever SQL or command the user wrote, so a "read-only
grid" alone does not keep data safe. Every connection type therefore has a persisted `readOnly`
property, **default `true`**, which the connector enforces as strongly as the server allows:

| Connector | How `readOnly = true` is enforced | Strength |
|---|---|---|
| PostgreSQL | Each query runs in `BEGIN TRANSACTION READ ONLY … COMMIT` | Server-enforced: writes fail |
| SQL Server | Each query runs in a transaction that is **always rolled back** | Writes never persist. They still take locks and fire triggers while running, and identity and sequence values can still advance. Documented as best effort. |
| Redis | Only commands on a read allowlist (`GET`, `MGET`, `HGET*`, `LRANGE`, `SMEMBERS`, `ZRANGE*`, `SCAN`, `TYPE`, `TTL`, `EXISTS`, …) are sent | Client-enforced: other commands are rejected before sending |

For real protection, users should also connect with a database login that only has read
permissions. The secret UI says so next to the connection string. Turning `readOnly` off is a
deliberate per-connection choice shown with a warning badge in the inspector.

## 6. Discovery, loading and trust

### 6.1 Where extensions are found

Each extension is a folder containing its assemblies, its dependencies, and a manifest:

```text
<app directory>/extensions/<extension-id>/       # shipped or admin-installed
%LOCALAPPDATA%/ObjectWorld/Extensions/<extension-id>/   # per-user installs
```

> **Deviation from the request.** Loading from the process *working directory* is deliberately not
> supported. The working directory is whatever folder ObjectWorld was launched from, such as a
> downloads folder or a cloned repository, and silently executing any DLL there at startup is a
> DLL-planting risk. Dropping a folder into one of the two locations above gives the same workflow.
> For development, `--extensions <dir>` adds an explicit extra folder for one run.

### 6.2 Manifest

`objectworld-extension.json` is read **before any extension code is loaded**, so the host can
describe, approve or reject an extension without running it:

```json
{
  "id": "acme.data",
  "name": "Acme data tools",
  "version": "1.2.0",
  "publisher": "Acme Ltd",
  "sdk": "1.0",
  "assembly": "Acme.ObjectWorld.Data.dll",
  "description": "SQL Server connections, queries and a data grid.",
  "types": ["acme.sqlconnection", "acme.sqlquery", "acme.datagrid"],
  "uses": ["network", "database"]
}
```

- `sdk`: the SDK major.minor the extension was built against. Same major and host minor ≥ required
  → load. Otherwise → skip with an explanation.
- `explorerTabs` (optional): an object of type key to explorer tab (`data`, `documents`, `logic` or `apps`) for the extension's own types, used when the type's `ExplorerTab` is not set in code. A key that is not in `types`, or a tab name that is not one of the four, refuses the manifest. A type with no tab is listed under Other.
- `types`: declared up front, so the host can explain placeholders ("this world needs Acme data
  tools") even when the extension is missing or disabled. At load time the registered types must
  match the declaration.
- `uses`: informational capability labels shown in the approval prompt. **They are not enforced**;
  the dialog says so.

### 6.3 Isolation and shared assemblies

- Each extension loads into its own `AssemblyLoadContext`, resolving dependencies from its folder
  (`AssemblyDependencyResolver` over the extension's `.deps.json`). Two extensions can therefore use
  different versions of, say, `Npgsql` without conflict.
- **SDK and framework assemblies are always shared from the default context**: ObjectWorld.Core,
  ObjectWorld.Extensibility, ObjectWorld.Extensibility.Avalonia, Avalonia.* and the .NET runtime.
  Otherwise an extension's `ObjectHandle` would be a different type from the host's and nothing would
  work. The load context refuses to load its own copies of these.
- Load contexts are not collectible in v1. Removing or updating an extension takes effect on the next
  restart.

### 6.4 Approval

A new extension DLL runs with full privileges at the next launch, which deserves an explicit,
one-time decision:

- At startup the host lists extension folders and hashes each entry assembly (SHA-256).
- Approved extensions are recorded in `%LOCALAPPDATA%/ObjectWorld/extensions-approved.json` as
  id, version and hash.
- A new extension, or a changed hash (an update or a tampered file), is **not loaded** until the user
  approves it. The startup dialog shows the manifest (name, publisher, version, description, `uses`,
  folder) and the warning that extensions run as unrestricted code.
- Extensions in the app directory, installed by whoever installed ObjectWorld, may be pre-approved by
  a shipped list.
- `--no-extensions` starts without loading any. That is the recovery path for an extension that
  crashes the app at startup.
- **Help → Extensions** lists every extension with its status (loaded, disabled, awaiting
  approval, incompatible SDK, failed with error), version, folder and the types it provides.
  Extensions can be disabled from there; this takes effect at the next restart.

### 6.5 Startup order

1. Built-in types register (through the same builder, eventually).
2. Discover → read manifests → check SDK version → check approval → load assembly → find the
   `[ObjectWorldExtension]` entry point → `Register`.
3. Each extension's registrations are validated (key format, collisions, renderers for visual types,
   handle types) and applied atomically, or rejected with a diagnostic.
4. Registries are frozen. Only then is the first world created or opened.
5. Load failures never stop startup. They show up in the Extensions dialog and in diagnostics.

## 7. Cross-cutting concerns

### 7.1 Threading

The rules stay the same as the MVP's:

- **UI thread (dispatcher):** world mutation, renderers, inspector. No IO, no blocking.
- **Script worker:** workspace runs, behaviors and actions, one at a time.
- **Any thread:** runtime companions and their IO. They write to the world only through handles,
  which marshal, or through the event sink.

The host remains the only owner of the queue. A long query blocks the script worker, so the
*existing* single-worker scheduler becomes a bottleneck. **Change:** run actions and awaited IO
concurrently by letting the worker release its slot while awaiting. Behaviors run as async methods
on the scheduler; a single *synchronous* section runs at a time, but awaits yield. The guarantee that
a clock's Tick never overlaps itself is kept per slot.

### 7.2 Scripting

- Roslyn references include each loaded extension's entry assembly, as a metadata reference from its
  file path. The extension's declared script imports are added to the default imports.
- The script assembly must resolve those references to the *already loaded* assembly in the
  extension's load context, not load a second copy. This needs a custom resolver hooked into Roslyn's
  `InteractiveAssemblyLoader`. **Do this as a technical spike in E0** (§10); it is the riskiest part
  of the design.
- Typed handles from extensions work with `World.Find<T>` and `World.Get<T>` and with `Create<T>`
  (through the handle registry, as today).

### 7.3 Persistence

- Extension objects serialize exactly like built-ins: type key, tagged properties, references,
  behaviors. Runtime-only (`Persisted = false`) properties are skipped.
- Format version 2 adds:
  - `typeVersion` per object.
  - A top-level `requires: [{ "extension": "acme.data", "minVersion": "1.2" }]`, computed on save
    from the types in use.
  - A migration from format 1 that sets `typeVersion: 1`.
- On load, a missing or disabled extension gives the existing placeholder behavior, plus a clear
  message naming the extension and version needed (from `requires` and the manifest list).

### 7.4 Secrets

- `ISecretStore` holds named secrets: connection strings, API keys, tokens. On Windows it is backed by
  DPAPI-encrypted entries under `%LOCALAPPDATA%/ObjectWorld/secrets`. On other platforms the user keychain is used where
  available, otherwise a clearly labelled plain local file.
- Properties marked `Secret` store only the secret *name* (`"prod-orders-db"`). The inspector shows
  a picker and a "Set value…" dialog, and never displays the value.
- **Tools → Secrets** lists names (not values) and lets the user add, update or delete them.
- Scripts can resolve secrets through `World.Secrets` only when the world is trusted. Secret values are
  never written to world files, diagnostics or the workspace output (logs mask them).
- Sharing a world shares secret *names*. Each user supplies their own values. This is also how
  dev/test/prod switching works.

### 7.5 Diagnostics and failure isolation

| Failure | Result |
|---|---|
| Extension fails to load or register | App starts; extension marked failed in Help → Extensions; diagnostic with exception summary |
| Renderer throws | That object shows a placeholder; diagnostic with object and type |
| Runtime method throws | Exception surfaced to the caller (script, action); logged; no crash |
| Runtime ignores cancellation on close | Bounded wait, then diagnostic; the existing "restart recommended" path |
| Extension crashes the process (stack overflow, native fault) | Not recoverable in-process; next launch: `--no-extensions`, or disable via the dialog |

## 8. Built-in extensions to ship (proving the API)

Ship these as separate extension projects in the repository, built and loaded through exactly the
same mechanism as any other extension. If they need anything non-public, the API is incomplete.

### 8.1 SQL: SQL Server and PostgreSQL

Both databases share one ADO.NET-based implementation. Only the driver, the read-only strategy (§5.4)
and the type mapping differ.

| Extension | Driver | Types |
|---|---|---|
| `objectworld.sql` (shared library, not an extension by itself) | `System.Data.Common` | Base runtime for connection and query, parameter binding, `DbDataReader` → `DataResult` with row cap and cancellation |
| `objectworld.mssql` | `Microsoft.Data.SqlClient` | `mssql.connection`, `mssql.query` |
| `objectworld.postgres` | `Npgsql` | `pg.connection`, `pg.query` |

- **Connection** properties: `connectionString` (a `Secret`: the secret name),
  `readOnly` (default true), `commandTimeoutSec` (default 30), `maxRows` (default 100,000).
  Action: **Test connection**, which opens the connection, runs `SELECT 1` and reports server version
  and elapsed time.
- **Query** properties: `sql`, `parameters` (a map of name to value, sent as real parameters, never
  string-concatenated), and a reference `connection`. Runtime-only: `lastRunAt`, `rowCount`,
  `elapsedMs`, `lastError`. Action: **Run**. Handle: `RunAsync(ct)` returning `DataResult`, plus
  `RunAsync(parameters, ct)` overriding parameters per call. Events: `Completed` (`{rows, elapsedMs,
  truncated}`) and `Failed` (`{message}`). The runtime is an `IDataSource`, so a grid can bind to it.
- **Type mapping** to `WorldValue`:
  - integers → Int
  - `float`/`real` → Double
  - `decimal`/`numeric`/`money` → Double, or String when outside double precision
  - text types and GUIDs → String
  - `date`, `datetime*` and `timestamptz` → DateTime (naive types treated as UTC)
  - `bit`/`boolean` → Bool
  - `NULL` → Null
  - JSON → String
  - Postgres arrays → List
  - binary types → the placeholder string `"<binary N bytes>"`

  The per-provider tables live in each connector's README.
- Connection pooling is the driver's own. Each connection object's runtime keeps its configuration
  and opens a pooled connection per query, so there's no long-lived connection to go stale.

### 8.2 Redis

Redis is a key-value store, not tables. Results come back as `WorldValue`s, and a tabular view is
offered where one makes sense.

| Extension | Driver | Types |
|---|---|---|
| `objectworld.redis` | `StackExchange.Redis` | `redis.connection`, `redis.command` |

- **Connection** properties: `configuration` (a `Secret`: StackExchange.Redis configuration string
  such as `host:6379,password=…,ssl=true`), `database` (default 0), `readOnly` (default true, using
  the allowlist from §5.4). The runtime holds one `ConnectionMultiplexer`, which is designed to be
  shared and long-lived. It is created on first use and disposed with the runtime. Action:
  **Test connection**, which runs `PING` and reports latency.
- **Command** properties: `command` (e.g. `HGETALL`), `args` (list), reference `connection`. Handle:
  `ExecuteAsync(ct)` returning a `WorldValue`. Redis strings map to String, integers to Int, arrays to
  List, nil to Null, and RESP3 maps to Map.
- **Tabular projections**, so a grid can show Redis data (the runtime is an `IDataSource`):
  - `HGETALL` gives columns field and value.
  - `ZRANGE … WITHSCORES` gives member and score.
  - `SCAN`/`KEYS`-style results give key, plus type and TTL when `describeKeys` is true.
  - Lists and sets give a single value column.
  - Anything else gives one row with the formatted value.
- `SCAN` is iterated by the runtime up to `maxRows`. `KEYS` is rejected even in read-only mode
  because it blocks the server, and the error message points to `SCAN`.
- Typed convenience methods on the connection handle cover common reads without building commands:
  `GetAsync(key)`, `HashGetAllAsync(key)`, `ScanAsync(pattern, max)`.
- Pub/sub is out of scope for the first version. It would be a natural `MessageReceived` event later.

### 8.3 Grid and HTTP

| Extension | Types | Purpose |
|---|---|---|
| `objectworld.datagrid` | `grid.datagrid` (visual: `source` reference, visible columns, sort column and direction) | Read-only, virtualized grid bound to any `IDataSource`: SQL queries, Redis commands, HTTP requests. Shows row count, truncation and last-run time in a footer. Event: `RowSelected` with the row as a map. Copy selected rows as tab-separated text. |
| `objectworld.http` | `http.endpoint` (base URL, auth header from a secret, default headers), `http.request` (method, path, body template, last status) | REST calls. `SendAsync()` returns status and the JSON body as a `WorldValue`, and a `DataResult` when the body is a JSON array of objects. Events: `Completed`, `Failed`. Lower priority than SQL and Redis. |

### 8.4 Testing the connectors

- **Unit tests** run with no infrastructure:
  - The shared SQL base is tested against SQLite (`Microsoft.Data.Sqlite`) through the same ADO.NET
    code path: reader conversion, row caps, cancellation, parameters.
  - Redis result mapping is tested against recorded `RedisResult` values.
- **Integration tests** run against real SQL Server, PostgreSQL and Redis in Docker, using
  Testcontainers. They are tagged `Category=Integration` and skipped automatically when Docker is
  not available, so `dotnet test` on a clean clone still passes. They verify the read-only
  enforcement in §5.4 for real: a write attempted under `readOnly = true` must not persist.

## 9. Authoring experience

With a single author (§11), the first version keeps this minimal:

- Extension projects live in this repository under `extensions/` and reference the SDK projects
  directly (`ProjectReference` with `Private=false`, so SDK assemblies are never copied next to the
  extension).
- An MSBuild target (`ObjectWorldDeployOnBuild=true`, on by default for Debug) copies each
  extension's output and manifest into `%LOCALAPPDATA%/ObjectWorld/Extensions/<id>/`. Build, then
  restart the app.
- **Developer approval:** `--trust-extension-folder <dir>` (or a setting) pre-approves everything
  under one folder. Then rebuilding an extension (which changes its hash) does not re-prompt.
  Everywhere else, approval works as in §6.4.
- Test utilities (headless world, deterministic dispatcher, fake time, fake secret store) live in a
  shared test project the extension tests reference.
- **Later**, if extensions go to other people: SDK NuGet packages, a `dotnet new` template, a
  separate test-helper package and an authoring guide.

## 10. Implementation milestones

Each milestone keeps the app runnable and all tests green, like the MVP.

| Milestone | Scope | Done when |
|---|---|---|
| **E0: SDK split and spikes** | Create `ObjectWorld.Extensibility` and `.Avalonia`. Move `ObjectView` and the renderer registry contract. Re-register built-ins through the builder. **Spike:** load a test extension into its own load context and use one of its handle types from a Roslyn script. | Built-ins register via the public builder; spike test passes; no behavior change |
| **E1: Loading** | Discovery, manifests, SDK checks, load contexts with shared assemblies, approval store and dialog, `--no-extensions`, `--extensions`, Help → Extensions | A test extension dropped in a folder appears in the palette after approval; collisions, bad manifests and SDK mismatches are rejected without affecting startup |
| **E2: Nonvisual runtime** | Runtime companions and lifecycle, generalized events with `Data`, inspector actions, runtime-only properties, schema versions, format v2 with `requires` | A test nonvisual type does IO in a runtime, raises an event that runs a behavior, and is disposed on delete and close; world files round-trip |
| **E3: Data** | `DataResult`, `IDataSource`, source references, concurrent awaiting on the script scheduler | A fake data source drives a test grid view; long awaits no longer block other behaviors |
| **E4: Secrets and grid** | Secret store and UI, `objectworld.datagrid`, deploy-on-build target, developer folder approval | A fake data source drives the real grid; secret values never appear in files or logs (asserted) |
| **E5: SQL** | Shared `objectworld.sql` base, `objectworld.mssql`, `objectworld.postgres`, read-only enforcement, SQLite-backed unit tests, Testcontainers integration tests | Query to grid end to end against both servers; writes under `readOnly` don't persist; sample "orders" world in `samples/` |
| **E6: Redis** | `objectworld.redis`: connection, command, tabular projections, read allowlist | `HGETALL` and `SCAN` results shown in the grid; disallowed commands rejected; integration tests against Redis |
| **E7: HTTP** (lower priority) | `objectworld.http` | REST call against a local test server, JSON array shown in the grid |

## 11. Decisions

Answered by the product owner on 2026-12-03:

| # | Question | Decision | Effect on this design |
|---|---|---|---|
| 1 | Which databases and APIs first? | **SQL Server, PostgreSQL, Redis** | §8.1–8.2; SQL and Redis come before HTTP (§10) |
| 2 | Editable grids with write-back? | **No: read-only to start** | Grid is read-only; connections default to `readOnly = true` (§5.4); write-back is a non-goal (§1.2) |
| 3 | Who writes extensions? | **Only the product owner, for now** | No signing, marketplace, template or SDK NuGet packages yet; in-repo extensions with deploy-on-build and developer folder approval (§9) |
| 4 | Shared worlds across users? | **Not yet** | Per-user secret names are sufficient; `requires` only warns, never blocks (§7.3) |
| 5 | Restart acceptable after install or update? | **Yes** | Non-collectible load contexts; no hot reload (§6.3) |
| 6 | Platforms? | **Windows only for now** | Secrets use DPAPI only (§7.4); keychain support is deferred |

Resolved later:

- **Host UI extensions:** extensions needed their own panes and menu items, e.g. a database schema
  browser. SDK 1.2 adds panels and Tools-menu commands (architecture.md, "Host UI").


## Object-menu commands (Spec 40.16)

An extension adds commands to the right-click menu of its type's objects, after the built-in entries:

```csharp
builder.AddType(Definition).WithHandle((world, id) => new ChartObject(world, id))
    .WithCommand<ChartObject>("kind-line", "Show as line",
        chart => { chart.Kind = "line"; return Task.CompletedTask; },
        when: chart => chart.Kind != "line");
```

A command gets the object's typed handle, so it can do no more than a script can. `when` hides it where it doesn't apply (a condition that throws hides the command, not the menu). Ids are unique per type. The charts extension uses this for "Show as column, bar, line, pie, scatter, stat".
