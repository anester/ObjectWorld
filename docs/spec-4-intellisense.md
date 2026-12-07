# Spec 4: Autocomplete and IntelliSense

**Status:** agreed 2026-12-06. Built last, after Spec 5, so hover info can reuse the XML docs reader.

| Task | State |
|---|---|
| 4.1 Code editor control: AvaloniaEdit in every code box, with C# highlighting | Done |
| 4.2 Language service: a Roslyn document per editor, matching the compiler | Done |
| 4.3 Completion list | Done (filtering is AvaloniaEdit's prefix/substring matching, not Roslyn's; kind icons are letter glyphs; the 200 ms target isn't measured by a test) |
| 4.4 Signature help | Done (XML docs show only where Roslyn's references carry them; framework summaries are usually empty) |
| 4.5 Live error squiggles | Done (the 500 ms timer itself isn't covered by a headless test; the refresh it calls is) |
| 4.6 Hover info (and F1 to help) | Done (F1 maps to handle types only; other symbols, e.g. `Math.Max`, open the scripting topic) |
| 4.7 World-aware completion in strings | Done (receivers resolve only from `Self`/`Selected`, a literal-name lookup, or a variable set from one; the per-revision cache is a per-snapshot cache of named objects) |
| 4.8 UI Automation check in the running app | Done (`CodeEditorAutomationPeer` adds ValuePattern and ExpandCollapsePattern; the check reads items near the top because the list is virtualized) |

Each of 4.3–4.7 is its own commit (at least).

## 1. Code editor control (4.1)

- **Control:** `Avalonia.AvaloniaEdit` **12.0.0** (MIT; there's a release for Avalonia 12). It is
  added to `Directory.Packages.props` and to `THIRD-PARTY-NOTICES.md`.
- **Where:** a `CodeEditor` control in `ObjectWorld.Desktop/Views/Code/` replaces the TextBoxes used
  for code: the behavior editor (`InspectorView`), the workspace (`WorkspaceView`), and Multiline
  properties that hold code (SQL keeps plain highlighting or none; C# gets C#).
- **Features:** C# syntax highlighting, line numbers, the existing monospace font, Tab = 4 spaces,
  auto-indent, and bracket matching.
- **Must keep working:**
  - undo grouping (one entry per editing burst, as with the TextBox today);
  - the existing save and commit points: when behavior code is applied and when Changed fires;
  - the automation name, so UIA checks still find the editor. Check the existing UIA scripts and
    update them if the control type changes;
  - copy and paste;
  - the dark theme later: use theme resources, not hard-coded colors, where AvaloniaEdit allows.
- **Tests:** every existing headless test that types into a code TextBox must pass against the new
  control. Adapt the test helpers, not the assertions.

## 2. Language service (4.2)

- **Where:** `ObjectWorld.Scripting/Language/ScriptLanguageService`.
  - It keeps a Roslyn `AdhocWorkspace` with one script document (`SourceCodeKind.Script`) per open
    editor.
  - The document has the **same** references, imports and globals type as `ScriptCompiler`:
    `BehaviorGlobals` for behaviors and `WorkspaceGlobals` for the workspace.
  - Share that setup with `ScriptCompiler` rather than duplicating it, so completion can never
    disagree with the compiler.
- **Packages:** `Microsoft.CodeAnalysis.CSharp.Features` and `Microsoft.CodeAnalysis.Workspaces.Common`,
  at the **same version** as the existing `Microsoft.CodeAnalysis.CSharp.Scripting`. Mismatched
  Roslyn versions fail at run time.
- **Extension assemblies** are referenced the same way the compiler does, so their handles
  complete too.
- **Threading:**
  - All requests run off the UI thread, with a `CancellationToken` that the next keystroke
    cancels. Only the latest request's result is applied.
  - **Warm-up:** the first request after startup may take seconds. Warm up the workspace in the
    background when a world opens, and never block typing.
- **Text:** requests carry the editor text and caret offset. The service never reads the world on
  its own thread (see §7 for world data).

## 3. Completion list (4.3)

- **Opens** on `.`, on Ctrl+Space, and after typing the first letter of an identifier, when Roslyn's
  trigger rules say so.
- **Shows:** an icon per kind (method, property, field, type, namespace, keyword, local, snippet),
  the name, and the type on the right. It's filtered as you type, using Roslyn's matching.
- **Keys:** Tab or Enter accepts, Esc closes, and ↑/↓/PgUp/PgDn move. Typing a character that can't
  continue the name (e.g. `(`, `;`) accepts and then types it, like Visual Studio.
- **Description:** the selected item's description (Roslyn's, plus the XML summary) shows beside
  the list.
- **Target:** the list is visible within **200 ms** of the trigger on a warm workspace. A slower
  response that arrives after more typing is dropped.

## 4. Signature help (4.4)

- **Opens** on `(` and `,` inside an argument list, and on Ctrl+Shift+Space.
- **Shows:** the overloads (↑/↓ to cycle when there are several), with the current parameter in
  bold and its XML doc beneath.
- **Closes** on `)` past the list, on Esc, and when the caret leaves the parentheses.

## 5. Live error squiggles (4.5)

- **When:** 500 ms after typing stops, the service gets the document's diagnostics (errors and
  warnings, the same filter as `ScriptCompiler`).
- **Marks:** errors get a red squiggle and warnings a green one. Hovering a squiggle shows the
  message, which takes priority over hover info.
- **Diagnostics pane:** the existing compile diagnostics there are unchanged. Squiggles are a
  second, live view.

## 6. Hover info (4.6)

- **Shows:** hovering an identifier for 500 ms shows its signature (Roslyn's quick info), its XML
  summary and its parameters. The summary comes from the XML docs reader built for Spec 5 (§3 there).
- **F1** in the editor opens the help pane on that symbol's topic: the generated `types/<key>` topic
  for a handle type or its members, or else the scripting topic. This completes Spec 5 §5.

## 7. World-aware completion in strings (4.7)

A completion provider of our own, alongside Roslyn's, for string literals where the expected value
is something in the world:

| Context | Offers |
|---|---|
| `World.Find<T>("…")`, `World.Find("…")`, `World.Get<T>("…")` and other handle lookups by name | names of objects in the world, filtered to type `T` (and its kind) when given |
| `obj.Get("…")`, `obj.Set("…", …)` and other property access by key on a handle | the property keys of that handle's type, with kind and description |
| `query.SetParameter("…", …)` | that query's parameter names, when the handle's object is known (resolved from a `Find` with a literal name) |
| `Secrets.Get("…")` | secret **names** only, never values |

- **How it knows the methods:** the names of these methods and their argument positions come from
  an attribute on the handle API, e.g. `[WorldObjectName]` and `[PropertyKey]` on the parameter.
  That way extensions get the same treatment for their own methods without the service hard-coding
  them. Add the attribute to the existing APIs, and document it in the SDK and in help.
- **World data:** the shell gives the service a snapshot provider (`Func<WorldSnapshot>`), read on
  the UI thread and passed in with the request; snapshots are immutable. Results are cached per
  world revision.
- **Accepting** inserts the name inside the quotes and escapes it if needed.

## 8. Tests

- **Language service** (no UI):
  - completion after `World.`, `Self.` and `Event.`, and in an extension handle;
  - completions match what compiles;
  - cancellation drops stale results;
  - signature help overloads and the current parameter;
  - diagnostics match `ScriptCompiler`'s for the same text;
  - quick info includes the XML summary;
  - every row in §7's table.
- **Headless editor:**
  - typing `.` opens the list, Tab inserts, Esc closes;
  - squiggles appear after the delay;
  - existing code-editing tests still pass.
- **Speed:** a test that completion on a warm workspace returns within 500 ms. It's generous on
  purpose so it isn't flaky on CI, and it logs the actual time.
- **UI Automation** (`scripts/uia-check-intellisense.ps1`):
  - set the editor text through UIA's `ValuePattern` (no keystrokes);
  - put the caret after `World.` and open completion through the editor's automation peer, or a
    test-only command exposed to UIA;
  - check the popup's items.

  If AvaloniaEdit's automation peers can't do this, record it in the log and rely on the headless
  tests.
