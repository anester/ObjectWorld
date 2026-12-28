# Autopilot log

Unattended runs working through Spec 2 (controls) and Spec 3 (run mode). Newest entries last.

## 2026-12-04

- Started: no log yet, clean tree, no `ObjectWorld.Desktop` running.
- Added a status table to `docs/archive/spec-0002-00-controls.md` to track progress.
- Note: `dotnet test` reports 24 skipped tests. They are the existing SQL and Redis integration
  tests, which skip unless the k3s test databases are up; they were skipped before this work too.
- **Check box** (Spec 2 §3): `checkbox` type with `text`, `checked`, `style = checkbox | switch`,
  `CheckBoxObject` handle, `CheckBoxView`, `PropertyDefinition.OneOf`, automation names, tests.
  Commit 21d0f82.
- **Dropdown and radio group**: `items` list + `selected`, with a new cross-property hook
  `ObjectTypeDefinition.NormalizeProperties` (selected must be an item; dangling selection is
  cleared without Changed). Commit 81d04a1.
- **Number box, slider, progress bar**: shared `value`/`min`/`max` rule (reject out of range, clamp
  on range change), `RangeObject.SetRange`. Slider commits and raises Changed on release. The
  placeholder test that used `slider` as an unknown type now uses `future.gauge`. Commit 3f0e3d5.
- Next: hyperlink and image (need a URL opener and the world's folder from the host), then date
  picker.

## 2026-12-04 (second run)

- Leftovers: the interrupted run had left image and hyperlink fully coded and tested but
  uncommitted. Build and tests were green, so I added docs and committed them: `IRenderContext`
  gained `WorldFolder` and `OpenUrl`, and the host supplies a browser launcher (tests never start a
  browser). Commit cb28f0d.
- **Date picker**: nullable UTC `value` plus `includeTime`. Date-only picks are stored at 00:00 UTC;
  with time, the view works in local time. `PropertyDefinition.Validate` now converts every
  DateTime value to UTC. A normalize hook could not do this, because `DateTimeValue` equality
  compares instants. Commit f6046ba.
- **Group box**: titled-border container. New and pasted objects now go into any selected
  user-creatable visual container, not only a panel. Commit 1be0475.
- **Text box changes**: `placeholder`, `multiline`, `readOnly` and `changeOn`. The text box schema
  is now version 2, and version 1 objects migrate to `keystroke`, which keeps the old Changed on
  every change. In `commit` mode the view raises Changed on Enter or focus loss. A string
  `Event.Data` also fills `Event.Text`, so the orders sample's `Event.Text` behavior still works.
  Samples regenerated. Commit 733ad03.
- **Stat tile and list**: built-in data views using `DataSourceBinding`. The `source` slot and the
  `data-source` capability moved to Core (`BuiltInTypes`), and `DataSources` refers to them. Tests
  use a fake data source. Commit f2c824e.
- **Scrollable panels**: `scroll` plus runtime-only `scrollX`/`scrollY` (`ScrollTo`), using
  `ExtentCanvas` and `ScrollingChildHost`. The counter sample generator now serializes with the
  registry, as the app does, so runtime-only state stays out of the sample. Commit 00e09a6.
- **Tabs**: `tabs`, `selectedIndex` and SelectionChanged. The per-child `tab` index is part of the
  shared geometry properties rather than a new attached-property mechanism; that is recorded as a
  deviation in architecture.md. Commit 5f9b0ff.
- **UI Automation check** (Spec 2 §5): `scripts/uia-check-controls.ps1`, run from a copy in
  %TEMP% with a scratch library and settings under %TEMP%. No `ObjectWorld.Desktop` was running
  beforehand. It creates every control from the ribbon, operates them through UIA patterns (never
  the hyperlink, which would start the browser), closes the window and checks the saved world: 29
  of 29 pass. Ribbon items needed automation names for this. Afterwards no app process was left,
  and the scratch folders were deleted. Commits 11c5b07 and 1fed32b.
- **Spec 2 is complete.** Next: Spec 3 (run mode).
- **Spec 3, options and runScale**: `StartupOptions` parses `--run`, `--trust` and `--locked`, and
  the world root gets `runScale`. Commit 268e01e.
- **Spec 3, run mode in the window**: `RunModeViewModel`, `DocumentViewModel.SavingSuspended`,
  `PaneFrame.CanvasOnly`, the thin bar, and F5/Esc. Commit cb98c69.
- **Spec 3, --run, Reload, File → Run world…**: Reload keeps trust while the behavior code is
  unchanged, because the library's trust hash covers behavior code, as Spec 1b defines trust.
  Commit 16bfa80.
- **Spec 3, scaling and window size**: `RunScaling.Scale` (fit is capped at 2x) applied through a
  `LayoutTransformControl`; run-mode window sizes are kept per world ID in the settings file (at
  most 200). Commit 73da518.
- **Spec 3, message toasts**: warnings and errors from the world's diagnostics while running, at
  most 3 shown, each fading after 5 s; the ☰ menu's Messages lists them. Commit 1102b9b.
- **Spec 3, UI Automation check**: `scripts/uia-check-run-mode.ps1`, run from a copy in %TEMP%
  with a scratch library and settings under %TEMP%. No `ObjectWorld.Desktop` was running
  beforehand. `--run <file>` imports untrusted with the editor hidden; Trust, then Increment twice,
  shows 2; the world file's hash is unchanged after closing; `--run "Counter sample" --locked`
  offers Exit but neither Edit this world nor Open…. 12 of 12 pass. No app process was left, and
  the scratch folder was deleted. The run.bat usage line was committed with it. Commit cc9f079.
- **Spec 3 is complete; both specs are done.** Build clean and all 14 test assemblies green.
  Next: `docs/SPECS-DONE.md`, which ends the scheduled runs.
- **Both specs done**: `docs/SPECS-DONE.md` written with the summary and the deviations; this ends
  the scheduled runs. Next: nothing; the autopilot stops here.

## 2026-12-06: Specs 4-7 agreed

- Specs 2 and 3's summary moved to `docs/archive/specs-0002-0003-summary.md`, so the scheduled runs resume.
- New work, in order: `docs/archive/spec-0006-00-explorer-tree.md`, `docs/archive/spec-0007-00-files-extension.md`,
  `docs/archive/spec-0005-00-help.md`, `docs/archive/spec-0004-00-intellisense.md`. Each has a task table.
- Next: Spec 6, task 6.1.


## 2026-12-06: Spec 6 (explorer tree)

- No `ObjectWorld.Desktop` was running at the start; the tree was clean.
- **6.1 chevrons and counts**: `ExplorerNode.IsExpandable/IsExpanded/DescendantCount`; `Rebuild`
  skips collapsed descendants. Commit 1bac011.
- **6.2 navigation**: Collapse all / Expand all in the pane header, →/←/keypad *, and selecting a
  hidden object expands its ancestors and scrolls it into view. Headings aren't selectable, so ← on
  an object at the top of a group stays put. Commit 4049973.
- **6.3 memory**: `ShellLayout.ExplorerCollapsed` per world ID (at most 200, oldest first), saved
  by `PaneLayoutViewModel` on each change, restored on load. Commit 6a130d5.
- **6.4 drag and drop**: fitted in two steps, so done rather than deferred. Pointer capture inside
  the list (not system drag and drop); drops become a `ReparentCommand` through `ShellViewModel.Run`.
  Headless tests drive the real mouse path. Commit b4e281a.
- **6.5 UI Automation check**: `scripts/uia-check-explorer.ps1`, run from a copy in %TEMP% with a
  scratch library and settings under %TEMP%: 11 of 11 pass. No app process was left; the scratch
  folder and script copy were deleted.
- **Spec 6 is complete.** Build clean, all test assemblies green (Sql/Redis integration tests skip
  without the cluster, as before). Next: Spec 7, task 7.1.

## 2026-12-06: Spec 7 (files extension), first steps

- **7.1 path hints**: `PropertyDefinition.PathHint`/`FileFilter`, file and folder pickers on
  `IDialogService`, and a Browse… button in the inspector; the Image's `path` uses it. The picker
  starts in the current value's folder only if it exists, and never creates one. Commit 8bc364b.
- **7.2 extension and File**: `extensions/ObjectWorld.Extensions.Files` (SDK 1.3) with its own
  test project, all test files under %TEMP%. SDK 1.3 adds `IExtensionServices.IsTrusted` and
  `TrustChanged`, fed from trust and safe mode, so the runtime never touches the disk untrusted.
  Deviation: the handle has `FileName`/`FileExists`, because `ObjectHandle` already defines `Name`
  and `Exists`. Commit 3145549.
- Next: 7.3, the Folder type and the folder as a data source.
- **7.3 Folder**: listing with patterns, recursion, maxItems; hidden, system and reparse points
  skipped (a junction loop test uses `mklink /J` inside the %TEMP% scratch folder). The Files
  category gets its own ribbon group before the data-source rule. A first test run hung because
  the tests awaited work that writes through the manual dispatcher without pumping it; fixed in
  the tests (`FilesTestWorld.Run`). Commit e34c7d1.
- **7.4 File as a table**: RFC 4180 CSV, delimiter sniffing, type inference; JSON rules copied from
  the HTTP extension. Commit fcae7bd.
- **7.5 watching**: debounced 500 ms, 64 per world, trusted only, `Changed` slot. Commit a6f89e2.
- **7.6 Image `file` slot**: commit dc67eac.
- **7.7 sample, help, UIA**: "Photo folder sample" (offered only with the extension loaded) and
  embedded help Markdown for Spec 5 (commit 4257986). `scripts/uia-check-files.ps1` ran from a copy
  in %TEMP%; the app got `USERPROFILE` pointing at a scratch profile under %TEMP%, a copy of the
  extension with `--trust-extension-folder`, and scratch library and settings.
  `%LOCALAPPDATA%\ObjectWorld\Extensions` doesn't exist here, so nothing needed approval and nothing
  was written outside %TEMP%. The first run found the sample's Folder had `autoRun` off (its
  default), so the list stayed empty; the sample now turns it on. Second run: 10 of 10 pass. No app
  process was left; scratch folders deleted.
- **Spec 7 is complete.** Build clean, 15 test assemblies green. Next: Spec 5, task 5.1.
- **5.1 SDK help**: `HelpTopic`, `IHelpProvider`, `AddHelp`, `AddHelpResources` (embedded `Help.*.md`
  with optional front matter, read lazily); SDK 1.4; host catalog keeps the providers; the files
  extension registers its two topics. Build clean, 15 test assemblies green. Commit 182f956.
  Stopped here to stay within the run's budget. Next: Spec 5, task 5.2 (help catalog).

## 2026-12-06: Spec 5.2 and 5.3

- **5.2 help catalog**: `ObjectWorld.Hosting.Help.HelpCatalog : IHelp`, lazy; ID rules (host:
  `start/`, `shell/`, `scripting/`, `types/`; extensions: `<id>/`); a bad provider is logged under
  `Help` and skipped whole. Generated type reference per type, appended to a hand-written topic that
  names the type. `PropertyDefinition.Rule` describes `OneOf`/`Range`/`MaxLength` validators for the
  "Allowed values" column; `ObjectTypeDefinition.Description` added (optional). Search is a sorted
  token index with prefix matching; 300 topics well under 20 ms. Commit c85f532.
- **5.3 XML docs**: doc files on for Core, the SDK assemblies and extensions; CS1591 and CS1573
  suppressed (CS1573 fired 31 times on partly documented records). `XmlDocs` (shared with Spec 4's
  hover) and `HandleMembers`; checked that `dotnet publish` copies the `.xml` files (scratch folder
  in %TEMP%, deleted). The coverage test requiring summaries on every handle member is left for
  5.8, where the spec lists the coverage tests. Commit f836837.
- Next: 5.4, the Markdown renderer.

## 2026-12-06: Spec 5.4

- **Leftovers:** the previous run left `Views/Markdown/` (parser and view) uncommitted and not
  building (a `??` between a delegate and a lambda, and a missing `Avalonia.Input.Platform` using
  for the clipboard extension). Fixed and finished rather than stashed.
- **5.4 Markdown**: our own parser and renderer, no library. Markdig would only save the parsing
  half, and the subset is small. 25 parser tests (one per construct, odd input never throws) and 4
  headless render tests (blocks, links, images, Copy). Commit c42372e.
- Next: 5.5, the help pane.

## 2026-12-06: two flaky tests, Spec 5.5

- **Flaky tests** (seen only when the whole solution's tests run in parallel; checked on the
  unchanged HEAD too, so not caused by 5.5):
  - `SampleWorldTests.Sample_LoadsFromFile…` timed out: a behavior's 5 s `CancelAfter` began at
    enqueue, so a slow Roslyn compile under load got cancelled and the click was lost. The budget
    now starts when the body runs; a regression test fills the worker slots past the budget and
    fails without the fix. Commit de82be0.
  - `AutoRefreshTrustTests` waited only 10 s for a thread-pool work item; now 60 s like
    `PumpUntil`. Commit 193a56d. Three full-solution runs green afterwards.
- **5.5 help pane**: help column right of the inspector in `PaneFrame` (hidden by default, width in
  `ShellLayout`), `HelpViewModel` (tree, search, Back/Forward), `HelpView` (wide: tree beside the
  topic, narrow: above), F1 and Help → Help topics, F1 in code editors (marked with the
  `code-editor` class) opens scripting help, run mode's F1 and ☰ → Help open a separate window.
  Host topics embedded from `src/ObjectWorld.Desktop/Help` (`HostHelp`); one welcome topic so far.
  Deviation for now: `help-image:` resolution is a stub because nothing ships images. 12 tests.
  Commit e756c67.
- Next: 5.6, the written topics (getting started, the shell, scripting, built-in types).
- **5.6 written topics**: 25 topics for getting started, the shell and scripting (commit cb00e2e),
  then one per built-in type plus World settings (commit 331ac4e). The sample
  compile and link tests from 5.8 were written now, to check these topics as they were written;
  the coverage test for user-creatable types covers built-ins (extensions follow in 5.7). The
  `Help` script global is documented with 5.8, when it exists. Full suite green twice.
- Next: 5.7, topics for every extension.
- **5.7 extension topics**: overview + per-type topics for all eight shipped extensions (Files got
  its missing overview), manifests bumped to SDK 1.4 since they now call `AddHelpResources`.
  `ExtensionHelpTests` loads every extension from its build output (copied under %TEMP%) and checks
  overviews, type coverage, `help:` links and that every C# sample compiles with the extensions'
  script assemblies; it caught one wrong API in a sample. Desktop.Tests now also builds Redis and
  MsSql first (build order only). Commit b765956. Full suite green twice.
- Next: 5.8, the `Help` script global, Help → Export help…, and the remaining coverage tests
  (property descriptions, handle member summaries).
- **5.8**: `ScriptHelp` (`Help.Search`, `Help.Get`) for behaviors and the workspace, Help → Export
  help…, and the coverage tests for property descriptions and handle-member summaries. They found 40
  properties without a `Description` and 100 handle members without a `<summary>` (built-ins and
  extensions); all filled in. Commit d1b4216. Full suite green twice.
- Next: 5.9, the UI Automation check of the help pane in the running app.
- **5.9 UIA check**: `scripts/uia-check-help.ps1`, run from a copy in %TEMP% with scratch library
  and settings: 15 of 15 pass (first run: Windows PowerShell 5 misread a non-ASCII arrow in the
  BOM-less script, and one check matched the hit list's text instead of the topic; both fixed). No
  app process left; scratch folder deleted. Commit b9de480.
- **Spec 5 is complete.** Deviation: `help-image:` images aren't resolved yet (nothing ships images),
  so they show their alt text. Next: Spec 4 (IntelliSense), task 4.1.

## 2026-12-06: Spec 4.1, code editor

- Added `Avalonia.AvaloniaEdit` 12.0.0 (MIT; it depends only on Avalonia), pinned in
  `Directory.Packages.props`, with the lock files updated and an entry in THIRD-PARTY-NOTICES.md.
- `Views/Code/CodeEditor` is now used by the workspace (commit 615263a), the behavior source and
  Multiline properties (commit 64aee6a).
- Bracket matching: `BracketHighlighter`.
- Window shortcuts check `CodeEditor.IsTextInput`.
- Ctrl+Enter and Escape are tunnelling handlers.
- Headless test findings:
  - a key event must be raised on the editor's `TextArea` after a layout pass;
  - the workspace's async run needs `Dispatcher.UIThread.RunJobs()` pumped as well as the world.
- `uia-check-help.ps1` passes 15 of 15 against the real app; no user instance was running.
- Deviations:
  - SQL boxes have no highlighting;
  - bracket matching doesn't skip strings or comments;
  - auto-indent is AvaloniaEdit's default (it keeps the previous line's indent).
- Next: 4.2, a Roslyn document per editor.

## 2026-12-06: Spec 4.2, language service (commit 0cd9dd5)

- Added `Microsoft.CodeAnalysis.CSharp.Features` and `Workspaces.Common` 5.12.0, the same version as
  the scripting package. They and their transitive packages are all MIT; they are listed in
  THIRD-PARTY-NOTICES.md. A forced restore also dropped stale Roslyn entries from the Http.Tests lock
  file.
- `ScriptLanguageService` builds its projects from `ScriptCompiler.CreateCompilation`, the
  compiler's own script compilation. Tests compare its diagnostics with the compiler's for both
  globals types.
- `ScriptingViewModel.Language` is lazy; warm-up is opt-in through `WarmUpLanguage`, which
  Program.cs sets.
- Full suite green. The only skips are the existing database integration tests, which need the
  cluster.
- Next: 4.3, the completion list.

## 2026-12-06: Spec 4.3, completion list (commit 11f30c8)

- The service wraps Roslyn's `CompletionService`, covering trigger rules, items with kinds,
  descriptions and changes.
- `Views/Code/CodeCompletion` uses AvaloniaEdit's `CompletionWindow` in the workspace and behavior
  editors. Requests run on the thread pool, each cancels the last, and a stale result is dropped.
- Headless tests:
  - "." opens the list;
  - accepting inserts the item;
  - a result is dropped when the text changes first;
  - closing the window closes the service document.
- Testing note: `CompletionList.SelectItem(text)` doesn't select in headless mode, so the test sets
  `SelectedItem`.
- Smoke check: `uia-check-help.ps1` still passes 15 of 15 with the startup warm-up.
- Deviations:
  - filtering is AvaloniaEdit's matching, not Roslyn's;
  - the kind icons are letter glyphs;
  - the 200 ms target isn't measured.
- Next: 4.4, signature help.

## 2026-12-06: Spec 4.4, signature help (commit a2ec1e2)

- Roslyn's `SignatureHelpService` isn't public, so signatures are built from the semantic model (see
  architecture.md).
- `OverloadInsightWindow` sits in `CodeCompletion`.
- Tests:
  - service: overloads, the argument index, null outside a list;
  - headless: opens on `(`, keeps the picked overload on refresh, closes after `)`.
- Full suite green.
- Deviation: XML docs appear only where Roslyn's references carry them.
- Next: 4.5, live error squiggles (`GetDiagnosticsAsync` exists; needs a TextMarker renderer and
  debounce).

## 2026-12-06: Spec 4.5, squiggles (commit 73db0d5)

- `GetMarkersAsync`, `SquiggleRenderer`, the 500 ms debounce and hover messages in `CodeCompletion`.
- Tests:
  - service: an error span, a CS1030 warning, a missing `;` at the end;
  - headless: an error is marked and cleared after the fix.
- Note: a script may end with an expression and no `;`, so `Print(1)` alone is not an error.
- Full suite green.
- Next: 4.6, hover info and F1 to help.

## 2026-12-06: Spec 4.6, part 1: hover info (commit ed10876)

- `GetQuickInfoAsync` (signature, summary, parameter docs, containing type) and a 500 ms hover
  tooltip in `CodeEditor`. Tests in Scripting.Tests and Desktop.Tests. Full suite green, 15 of 15
  assemblies. The only skips are the existing database integration tests, which need the cluster.
- **Stopping here: the budget is nearly used up.** The tree is clean and committed.
- **Next run:**
  1. 4.6 F1 on a symbol. In `MainWindow.ShowHelp`, when the source is in a `CodeEditor` with a
     `CodeCompletion`:
     - get `GetQuickInfoAsync` at the caret;
     - map `ContainingType` (or the symbol's own type) to a type key through the handle types the
       help catalog knows (`HelpCatalog` builds `types/<key>` topics);
     - open that topic, else fall back to `OpenScripting()`.
     `ShowHelp` is synchronous today, so make it async or fire-and-forget.
  2. 4.7, world-aware completion in strings.
  3. 4.8, a UIA check of the editor in the running app. AvaloniaEdit's automation peer may not
     expose ValuePattern; check that first.
  4. docs/SPECS-DONE.md, only once 4.6 to 4.8 are done.
- Scratch: `%TEMP%\ow-autopilot` holds my helper scripts (it's mine to delete). `%TEMP%\ow-uia-help`
  has been removed.

## 2026-12-06: Spec 4.6 done, F1 on a symbol (commit 3f99eac)

- `ScriptQuickInfo.HelpTypes`, `IHelp.ForHandleType` (a default interface member returning null, so
  other `IHelp` implementations still compile), `HelpViewModel.OpenForCode`, and
  `MainWindow.ShowHelpAsync`.
- Top-level script `var`s are fields of `Submission#0`, so they are handled as their type.
- Tests: the language service ranks the help types; the headless test opens the Label topic from F1 on
  `l.Text`; a string falls back to scripting help.
- Full suite green.
- Next: 4.7, world-aware completion in strings.

## 2026-12-06: Spec 4.7 done, world-aware completion in strings (commit abc362a)

- Leftover from the last run: `CompletionAttributes.cs` (untracked) was finished and committed
  with this step.
- Attributes on `IWorldRuntime.Find`/`Find<T>`/`FindAll`, `ObjectHandle.GetProperty`/`SetProperty`,
  `ScriptSecrets.Get`/`Has` and `SqlQueryObject.SetParameter` (`SqlParameterNames`).
- `WorldCompletion` in Scripting/Language, with a `WorldCompletionContext` built on the UI thread by
  `ScriptingViewModel.CompletionContext` and passed through `CodeCompletion.WorldContext`.
- Tests: every row of §7 (Scripting.Tests and Extensibility.Sql.Tests) plus a headless editor test.
  Full suite green.
- Next: 4.8, the UIA check in the running app.

## 2026-12-06: Spec 4.8 and the §8 tests; all specs done

- 4.8 (commit b795565): `CodeEditorAutomationPeer` (Edit, ValuePattern, ExpandCollapsePattern) and
  `scripts/uia-check-intellisense.ps1`.
  - No user instance of the app was running.
  - First run: 8 of 9 checks passed. `ListObjects` is below the visible rows of the virtualized
    list, so the check now looks for `FindAll` and `Create`.
  - Second run: 9 of 9 checks pass.
  - The scratch folder `%TEMP%\ow-uia-intellisense` was deleted, and no app process was left.
- §8 test gaps closed (commit 5367a59):
  - completion after `World.` and `Event.`, and on an extension handle;
  - the properties completion offers compile;
  - cancellation;
  - the warm speed test (89 ms);
  - Esc and Tab in the headless editor.
- Full suite green.
- `docs/SPECS-DONE.md` written: all four specs are done. This ends the scheduled runs.

## 2026-12-09: new batch, Specs 8 to 12 (set up by hand, not an autopilot run)

- Agreed: `docs/archive/spec-0008-00-full-screen.md`, `docs/archive/spec-0009-00-docking.md`,
  `docs/archive/spec-0010-00-window-container.md`, `docs/archive/spec-0011-00-browser.md`, `docs/archive/spec-0012-00-apps.md`.
- The old `docs/SPECS-DONE.md` is now `docs/archive/specs-0004-0007-summary.md`, so the scheduled runs start
  again. `scripts/autopilot-prompt.md` lists the new specs and the browser's loopback-only and
  profile rules.
- This machine has the WebView2 Runtime (158.0.4370.61).
- Next: Spec 8, task 8.1.

## 2026-12-09: Spec 8.1 and 8.2

- 8.1 (commit f5ca5cc): View → Full screen (F11) and ☰ → Full screen; `MainWindow.SetFullScreen`
  keeps the placement from before, and closing in full screen saves that placement.
- 8.2 (commit f5648f5): `RunBarAutoHide` (300 ms show, 1 s hide, menu keeps it open, tested with
  `FakeTimeProvider`); in full screen the run bar floats over the desktop. Esc leaves full screen
  before run mode; locked run mode ignores Esc and F11 and hides ☰ → Full screen.
- No user instance of the app was running. Full suite green.
- Next: 8.3, `desktopSize = stretch`.

## 2026-12-09: Spec 8.3 to 8.5; Spec 8 done

- 8.3 (commit 040c764): `desktopSize` on the world, `minWidth`/`minHeight` and the `Resized` slot
  on the desktop; `DesktopSizing`, `WorldViewHost.Viewport`, `WorldRuntime.DesktopActualSize`,
  `DesktopObject.ActualWidth`/`ActualHeight` (`IWorldRuntime.Desktop` is now typed
  `DesktopObject`). The inspector disables `runScale` with a hint. Samples regenerated (new default
  properties only).
  - Interpretation: `Resized` is raised in interact mode only (where behaviors run), so design-mode
    pane resizing never runs scripts that could change the world.
- 8.4 (commit 3e2f7c6): `--fullscreen`; `WindowSize.FullScreen` per world; `ShellLayout.FullScreen`
  for the editor, restored at startup.
- 8.5: help topics `shell/full-screen` and `types/desktop`, plus updates to world, keyboard,
  run mode and command line topics. The hidden run bar now slides above the top edge (still in the
  automation tree) instead of collapsing. `scripts/uia-check-full-screen.ps1`: 7 of 7 checks pass
  on the first run (monitor 3440 × 1440). No user instance was running; the app was closed and
  `%TEMP%\ow-uia-fullscreen` deleted.
- Full suite green.
- Next: Spec 9, task 9.1 (`DockLayout` as a pure, tested function).

## 2026-12-09: Spec 9.1 and 9.2

- 9.1 (commit f6349c7): `dock`/`margin` in `Geometry(…)`, `padding` on the desktop, Panel, Group
  box and Tabs (`BuiltInTypes.PaddingProperty()` for extension containers); `DockLayout.Arrange`,
  a pure function with unit tests. A `center` after a `fill` is centered in the fill's area.
- 9.2 (commit ee4149f): `DockHost` per child canvas; `WorldRuntime.SetActualBounds`/
  `TryGetActualBounds` (runtime-only); undocking keeps the shown bounds in one command and one
  undo step. Headless view tests.
- Full suite green.
- Next: 9.3, design mode (dock picker, free-edge resize, no dragging).

## 2026-12-09: Spec 9.3 to 9.5; Spec 9 done

- 9.3 (commit 1ce6f8f): the inspector's dock picker, a design-mode canvas context menu with Dock
  (right-click selects), no dragging of docked objects (status message), free-edge resize handle,
  and the "No room left" note in the inspector.
  - Deviation: `center` has one corner handle that resizes symmetrically, not four handles.
- 9.4 (commit 99650c2): `Dock`, `Margin`, `ActualX/Y/Width/Height` on `VisualObject`;
  `ContainerObject` (Panel, Group box, Tabs) and `DesktopObject` get `Padding`;
  `CompletionValuesAttribute` offers fixed values in strings assigned to a property.
- 9.5: the App layout sample (`samples/app-layout.oworld.json`), the `shell/docking` help topic and
  a Layout section in each visual type's topic, `scripts/uia-check-docking.ps1` (9 of 9 pass; the
  first run's layout checks were swallowed by a PowerShell function's return value, fixed).
  - Deviation: the sample fills the rest with a Panel rather than a data grid, so it needs no
    extension.
- No user instance was running; scratch folders deleted. Full suite green.
- Next: Spec 10, task 10.1.

## 2026-12-09: Spec 10.1 and 10.2

- Commit 8524b39: the `window` type (with an extra `restoreState` property, Advanced section, so
  restoring a minimized window returns to normal or maximized even after a reload), the
  `WindowObject` handle (a script's `Close()` applies closeAction directly, without `Closing`),
  `WindowView` (title bar, buttons per `can…`, accent for the frontmost window, client area with
  scrolling and docking), a Window icon and help topic.
- Full suite green.
- Next: 10.3, interact mode: move by the title bar, resize by edges, bring to front.

## 2026-12-09: Spec 10.3 and 10.4

- 10.3 (commit 936dcde): title-bar move and edge resize in interact mode, previewed in the view and
  written as one `SetPropertiesCommand` on release via the new `IRenderContext.RunUserEdit` (so it is
  undoable in the editor); bring to front on click; double-click maximizes/restores; `WindowDrag`
  is the pure geometry (reachability, minimum size).
- 10.4 (commit 026a355): desktop icon tiles (auto slots, drag stores `iconX`/`iconY`), maximize
  above siblings following the container, `BehaviorEvent.Cancel` and
  `BehaviorEngine.RaiseCancellableAsync` for `Closing` (10 s safety timeout in the view), hide or
  delete, `Closed`. Save/reload test for state and icon place.
- Full suite green.
- Next: 10.5, keyboard (Ctrl+F4, Alt+Space menu, Ctrl+Tab) and UI Automation peers
  (WindowPattern, TransformPattern, the icon as a button).

## 2026-12-09: Spec 10.5 and 10.6 (Spec 10 done)

- 10.5 (commit d2988b9): `WindowKeys` handles Ctrl+F4 (close the active window), Alt+Space (window
  menu: Restore, Minimize, Maximize, Close) and Ctrl+Tab / Ctrl+Shift+Tab (next window of the same
  container) on the interactive canvas. Deviation: Avalonia 12.2.1 has no Window or Transform
  automation providers, so `WindowViewAutomationPeer` is a UIA Window element named after the title
  whose ValuePattern reads/sets `normal`, `minimized`, `maximized` or `closed`; desktop icons
  (`DesktopIconTile`) are invokable buttons. No keyboard Move/Size in the window menu.
- 10.6 (commit e81eb17): Desktop sample (`samples/desktop.oworld.json`: stretching desktop, Notes
  text box, Orders note (not a data grid, to stay built-in only), Clock saved minimized), help topic
  `shell/windows` ("Windows and desktop icons"), `scripts/uia-check-window.ps1`: 10/10 passed in the
  real app (no user instance was running; scratch folder under %TEMP% deleted; app closed).
- Full suite green (build 0 warnings).
- Next: Spec 11.1, the WebView2 spike (loopback-only pages, profile under %TEMP%).

## 2026-12-09: Spec 11.1 and 11.2

- 11.1 (commit dbc9056): the WebView2 spike passed (findings in Spec 11 §1.1); `ObjectWorld.Desktop`
  got an `app.manifest`. The run that did it ended without a log entry.
- Leftovers: that run had also left the 11.2 extension project uncommitted. Finished it (a test used
  a non-existent `Slots` property; added the overview help topic and the extension to
  `ExtensionHelpTests`), build and tests green.
- 11.2 (commit 735d5df): `objectworld.browser`, the Browser type and `BrowserObject` handle,
  `BrowserUrls` (pure URL rules) with tests, a design-mode stand-in view.
- No user instance was running.
- Next: 11.3, the live view (WebView2 in a `NativeControlHost` behind an `IWebViewHost`
  abstraction), address bar and navigation.

## 2026-12-09: Spec 11.3, the browser's behavior and live view

- Part 1 (commit 370aa20): `BrowserController` behind `IWebViewHost`, tested with a fake web view.
- Part 2 (commit a60b07c): `WebView2Window` (child HWND + controller), `BrowserHost`
  (NativeControlHost: clipping, run-mode zoom, parking), the address bar and ⋯ menu, design-mode
  stand-in with snapshot, missing-runtime notice. `Microsoft.Web.WebView2` 1.0.3179.45 pinned
  (BSD-3-Clause, in THIRD-PARTY-NOTICES). SDK 1.5: `IRenderContext.BrowserDataFolder`; the app
  returns null for now, so no browser starts in the real app until 11.4 adds `--browser-data`.
- Integration tests ran the real WebView2 (Runtime 158 installed) against a loopback
  `HttpListener` with profiles under %TEMP% (deleted afterwards). No real-app check yet.
- Full suite green, 0 warnings.
- Next: rest of 11.3, airspace (inspector overlap warning, snapshot while a Window overlaps).

## 2026-12-09: Spec 11.3 (airspace), 11.4 and 11.5

- 11.3 part 3 (commit d489ed0): `ObjectView.IsNativeSurface`; inspector warning "Shown behind the
  browser in interact mode"; a browser covered by a Window above its own shows its snapshot.
- 11.4 (commit 98ea2ec): trust gate (Load this page), safe mode, downloads blocked, pop-ups in the
  same control, external schemes refused, permissions denied, no host objects or web messages;
  `--browser-data` and the profile-folder rule; Clear browsing data with a confirmation.
  SDK 1.5 adds `IRenderContext.IsTrusted`/`IsSafeMode`. Integration tests (real WebView2,
  loopback pages, %TEMP% profiles) cover the blocked download and the pop-up.
- 11.5 (commit 4491028): `BrowserObject` methods through `LiveBrowsers`; help for scripts and
  events and a "What the browser won't do" topic.
- Full suite green, 0 warnings. No user instance running.
- Next: 11.6, the Docs browser sample and `scripts/uia-check-browser.ps1` (real app, with
  `--library`, `--settings` and `--browser-data` under %TEMP%, a loopback page).

## 2026-12-09: Spec 11.6 (Spec 11 done)

- 11.6 (commit f77a63f): Docs browser sample (`samples/docs-browser.oworld.json`),
  `AddressBox` (UIA SetValue navigates), help overview link, `scripts/uia-check-browser.ps1`.
- Real-app check: no user instance was running; app started with `--library`, `--settings` and
  `--browser-data` under `%TEMP%\ow-uia-browser`, pages from a loopback listener only; 10/10
  passed; app exited, listener stopped, scratch folder deleted; nothing created under
  `%LOCALAPPDATA%\ObjectWorld\Browser`.
- Full suite green, 0 warnings.
- Next: Spec 12, task 12.1.

## 2026-12-09: Spec 12.1

- Leftovers: an interrupted run had left 12.1 uncommitted. Finished it (it lacked a help topic and
  the ribbon test didn't know the Apps group; pasting an app from another world now disables the
  behaviors inside it too).
- 12.1 (commit 564a874): the `app` type, `AppDocument`, `SetAppDocumentCommand`, file format 3.
- Full suite green, 0 warnings. No user instance was running.
- For 12.6: the behavior hash that trust is recorded against must include app documents' behaviors.
- Next: 12.2 step 1, the app editor (canvas, explorer, inspector).

## 2026-12-09: Spec 12.2

- Step 1 (commit b3fdec1): the app editor as a two-level document stack
  (`ShellViewModel.Apps.cs`): canvas, explorer, inspector, ribbon, breadcrumb, window frame, own
  undo history, saved with the host.
- Step 2: workspace text and behaviors in the app's own session; F5 runs the app and discards the
  run's changes.
- Still open in 12.2: the "N instances running an older version: Restart them" notice, which needs
  12.3's instances.
- Next: 12.3, `AppHost` and instances.

## 2026-12-09: Spec 12.3

- Part 1 (commit c561378): `AppHost`/`AppInstance` (Hosting, which now references Scripting),
  launch limits, closing with a cancellable `Closing` slot on the app's world, restart of outdated
  instances, `AppObject.Launch/Instances/CloseAll`, and the §6 isolation tests.
- Part 2: instance windows (`InstanceWindows`: real Window objects in a private chrome world),
  `launchTarget`, the Launch inspector action, the app editor's restart notice. 12.2 and 12.3 done.
- Full suite green, 0 warnings.
- Next: 12.4, the `applauncher` type (Insert → App also places one).

## 2026-12-09: Spec 12.4 and 12.5

- 12.4 (commit 2f7d651): the `applauncher` type and view; Apps → + App places one.
- 12.5: the `App` global (`ScriptApp`; in the app editor a stand-in that only keeps the title),
  the ⋯ Diagnostics menu on instance windows, isolation tests in `AppHostTests`.
- Full suite green, 0 warnings.
- Next: 12.6 (trust hash must cover app behaviors, untrusted banner, safe mode, run mode), then
  12.7 (sample, help, `scripts/uia-check-apps.ps1`).

## 2026-12-09: Spec 12.6 and 12.7; all specs done

- 12.6 (commit 98234fa): the behavior hash covers app documents, untrusted/safe-mode banner on
  instance windows.
- 12.7: Mini apps sample, `shell/apps` help, `scripts/uia-check-apps.ps1`. New instance windows
  start at x = 200 so they don't cover launchers.
- Real-app check: no user instance was running; app started with `--library`, `--settings` and
  `--browser-data` under `%TEMP%\ow-uia-apps`; 7/7 passed; app exited, scratch folder deleted.
- Full suite green, 0 warnings.
- `docs/SPECS-DONE.md` written; this ends the scheduled runs.

## 2026-12-11: new batch, Specs 13 to 16 (set up by hand, not an autopilot run)

- Specs 13 (shared code), 14 (message bus), 15 (taskbar) and 16 (sharing apps) agreed and committed.
- `docs/SPECS-DONE.md` renamed to `docs/archive/specs-0008-0012-summary.md`, so scheduled runs start again.
- `scripts/autopilot-prompt.md` updated for the new specs.
- Build clean and full suite green before the batch starts.
- Next: 13.1, the shared code spike.

## 2026-12-11: Spec 13.1

- The static leak was real (a behavior's static field printed 1 then 2 across runs). Fixed: mutable
  statics are error OW0001 in behaviors and the workspace (commit e5d6bda). Choice: DateTime,
  TimeSpan, Guid etc., enums and tuples of allowed types also count as immutable.
- Replacing the library works first time (commit 6c3ad3d): each distinct source is its own in-memory
  assembly; `ScriptCompiler.CompileLibrary` and `Compile(..., library:)`. Old assemblies stay loaded.
- Full suite green, 0 warnings.
- Next: 13.2, code files in the world file.

## 2026-12-11: Spec 13.2 and 13.3

- 13.2: code files on the world root object (app documents' roots too), file format 4, samples
  regenerated.
- 13.3 (commit be04097): `SharedCode` per session, last good version, broken-behavior list in
  Diagnostics, app instances and the app editor inherit the world's code.
- Choice: a behavior that fails only because shared code is unavailable (errors on open) is logged
  but not disabled.
- Full suite green, 0 warnings.
- Next: 13.4, the code editor (explorer heading, Add/Rename/Delete, completion).

## 2026-12-11: Spec 13.4

- Language service knows shared code (3163276; that commit didn't build on its own, fixed in
  6224377). Explorer heading, Shared code developer tab, Ctrl+S, undo (f705684).
- Choice: the editor is a developer-tools tab. Inside the app editor, files can only be added to an
  app that already has its own (a first file would hide the world's code from the app).
- Full suite green, 0 warnings.
- Next: 13.5, the Variable object.

## 2026-12-11: Spec 13.5 to 13.7 (Spec 13 done)

- 13.5 (f6f5ec8): Variable type (`kind` text/number/truefalse/json, value stored as text), `Vars`
  global, Changed behavior on any value change, help topic. Variables are per world, so app
  instances have their own (tested).
- 13.6 (54357b9): shared code is in the trust hash (worlds without code hash as before), sample
  "Shared code and variables", help topic `scripting/shared-code` (`csharp shared` blocks in help
  are compiled as code files).
- 13.7 (bac62ab): `"kind": "library"` manifests, SDK 1.7. A library must say sdk 1.7 or later (the
  spec's example said 1.5; that's the deviation the task asked for). Shared code assemblies load
  in their own context so they can see library assemblies from extension contexts.
- Real-app check `scripts/uia-check-shared-code.ps1`: 9/9 passed. A published copy
  (artifacts\publish) was running and was left alone; only my own process was driven, then closed.
- Choices: no completion of variable names inside `Vars["…"]` (not asked); Variables, code and
  libraries need nothing from outside %TEMP%.
- Full suite green, 0 warnings.
- Next: Spec 14.1 (message bus: queues).

## 2026-12-11: Spec 14.1 and 14.2

- 14.1 (910b3e4): Queue objects, `Bus.Publish`/`Bus.Subscribe`, message queues, `Started` slot.
- 14.2: `--data <folder>` option (a `--settings` file other than the default puts it beside that file as
  `<name>.data`, so a test instance never reaches `%LOCALAPPDATA%`). Durable store: `IBusStore`,
  `SqliteBusStore` (Hosting, Microsoft.Data.Sqlite 11.0.0, MIT, listed in THIRD-PARTY-NOTICES; file is
  created on first use), standard queue delivery with round-robin, 3 failures to the Failed list,
  release on close, 10,000 limit. Tests use only `%TEMP%` folders.
- Choices: Retry puts a message at the end of the queue; in-flight messages are tracked in memory only.
  Deleting a Queue object does not yet delete its messages (14.5/14.6).
- Full suite green, 0 warnings.
- Next: 14.3 app storage.

## 2026-12-11: Spec 14.3

- App storage: `App.Store` (`ScriptStore`), values in the durable store table `store`, scope
  `app:<app id>` or `world`; 1 MB cap; deleting the app deletes its scope. Help in `types/queue`.
- Choice: the indexer takes text, numbers and true/false (implicit conversions); records and lists
  go in with `Set(key, value)`. Reads give a `BusData` (`Get<T>(key, fallback)` for typed reads).
- Full suite green, 0 warnings.
- Next: 14.4 stream queues.

## 2026-12-11: Spec 14.4

- Stream queues: window by `keepCount`/`keepDays`, offsets from a per-queue counter, replay from
  `StreamOffset.Start`/`New` or a saved offset; subscribers' positions live in memory (the script
  saves its own offset in `App.Store`, as the spec says). A failing handler is logged and skipped.
- `StreamOffset` moved to ObjectWorld.Core so scripts see it without a new default import.
- Next: 14.5 Bus pane.

## 2026-12-11: Spec 14.5

- Bus tab in the developer pane (`BusViewModel`/`BusView`), `MessageBus` gained `LiveSubscribers`,
  `LastSent`, `Recent`, `SendTest`, `Purge`, `Retry`. Tests in `BusPaneTests`.
- Choices: code scanning is a regex over literal names (non-literal names listed as run-time);
  "clicking opens the code" selects the object holding the call (the App for calls inside apps).
  Recent messages of a message queue are remembered in memory only (last 20).
- UI Automation check of the pane comes with 14.6, which adds the sample world with queues.
- Full suite green, 0 warnings.
- Next: 14.6 limits, trust, safe mode, sample, help, queue deletion, UIA check.

## 2026-12-11: Spec 14.6 (Spec 14 done)

- Limits: 64 KB (tested), 10,000 waiting (tested), chain depth 8 via `BusChain` (tested, stops ping-pong).
  Safe mode: send/receive nothing, durable messages wait (tested). Sample "Message bus"
  (`samples/message-bus.oworld.json`), help (`types/queue`, globals rows), README, architecture.
- Real-app check `scripts/uia-check-bus.ps1`: 12/12 passed (scratch under %TEMP%, `--data` given, the user's
  published copy was left running and untouched; only my own process was driven).
- Deviation: deleting a Queue object deletes its stored messages without a second question (Delete is
  the explicit act and the app's delete is one undoable step); undo brings back the object, not the messages.
- Choice: the chain limit reuses the behavior limit's number (8) as its own constant.
- Full suite green, 0 warnings.
- Next: Spec 15 (taskbar). Read docs/archive/spec-0015-00-taskbar.md.

## 2026-12-11: Spec 15.1

- Finished leftover taskbar work from an interrupted run (4 compile errors fixed): `taskbar` world setting,
  `TaskbarView`, `ShellViewModel.TaskbarOn`, minimized windows go to the bar. Tests in `TaskbarTests` and
  `InstanceWindowTests`. Sample files regenerated (they now carry the `taskbar` default).
- Choices: nested windows inside an instance aren't listed; the bar polls every 300 ms.
- The Start menu was already drafted in `TaskbarView` (tested for the list); 15.2 still needs a launch test.
- Next: 15.2 Start menu, 15.3 help, sample, UIA check.

## 2026-12-11: Spec 15.2 and 15.3 (Spec 15 done)

- 15.2: Start menu (`TaskbarView.StartMenuItems`), apps sorted by title, click launches; tested.
- 15.3: help topic `shell/taskbar`, `taskbar` row in `types/world`, Mini apps sample has the bar on,
  `scripts/uia-check-taskbar.ps1`: 7/7 passed (scratch under %TEMP%, deleted afterwards; the user's published
  copy was left running and untouched).
- Full suite green, 0 warnings.
- Next: Spec 16 (sharing apps). Read docs/archive/spec-0016-00-sharing-apps.md.

## 2026-12-11: Spec 16 (done)

- 16.1/16.2: `AppFiles` (app file = header + a world document holding the App object, so `requires`, migration and
  validation are the world format's), `AppLibrary` (`Apps` folder, `<id>.oapp.json`, `apps.json` origins); App
  properties `libraryId`, `libraryVersion`, `libraryHash`; samples regenerated.
- 16.3: `AppSharingViewModel` (save, insert as one undo step, update with confirm when edited, import, export),
  `SetAppDocumentCommand` is now undoable in `UndoManager`; inspector actions "Save to library" and "Update to
  version N"; `AppLibraryWindow` and ribbon command "App library…" (World group). `IDialogService` gained
  `PickAppSavePathAsync`.
- 16.4: help `shell/app-library`, README, architecture, `scripts/uia-check-app-library.ps1`: 9/9 passed (scratch
  under %TEMP%, deleted; the user's published copy was left running and untouched).
- Choices/deviations: "App → Save to library" and "Insert → Apps → From library…" are the inspector action and the
  ribbon's **World → App library…** (no App menu exists). Import…/Export… are in the library window and Import adds to
  the library (insert is a second step). Importing an older or equal version of an app already in the library is
  refused. Queue types come from Queue objects of the same name in the saving world (else standard). The edit
  fingerprint ignores revisions, behavior on/off and the app's own code files. Extensions an app needs are listed in the
  file; a missing one is reported (insert may fail with a message naming it).
- `docs/SPECS-DONE.md` written; this ends the scheduled runs.

## 2026-12-13: new batch, Specs 17 to 20 (set up by hand, not an autopilot run)

- Specs 17 (dashboard foundations), 18 (Kubernetes), 19 (operations) and 20 (observability) agreed.
  Spec 21 (bash) is a draft and not part of this batch.
- `docs/SPECS-DONE.md` renamed to `docs/archive/specs-0013-0016-summary.md`, so scheduled runs start again.
- `scripts/autopilot-prompt.md` updated, with stricter rules for the cluster.
- Next: 17.1, bindings.

## 2026-12-13: Spec 17.1 (bindings) done

- Commits 827444f (model, parser, cycles, rename, format 5), 3cc0f25 (engine), and the inspector commit after them.
- Full suite green, 0 warnings.
- Choices where the spec was open:
  - Only objects whose names are C# identifiers can be named in a binding; renaming to a non-identifier
    leaves the old text (which then shows an error).
  - A name shared by two objects is an error in a binding, and renaming one of them rewrites nothing.
  - A data source member is a column first, then a property; before the first result the binding waits.
  - Scripts may still set a bound property; the next change of a source overwrites it.
  - Expression bindings are treated like behaviors for trust (switched off on foreign paste and app
    import); plain paths are not.
  - World format bumped to 5 (samples regenerated).
- Not yet checked in the real app (planned with 17.8's UI Automation check).
- Next: 17.2, live data sources that push changes.

## 2026-12-13: Spec 17.2 (live data) done

- `LiveDataSourceRuntime`, `ILiveDataSource`, `DataSources.LiveProperties`; SDK 1.8. Full suite green.
- Choices: live sources are started by the existing `DataRefreshScheduler` through `IRefreshable`
  (autoRun is on by default for them); a state `off` when not running; at most one result per 250 ms;
  retry after 1, 2, 5, 10, then every 30 s. No built-in live type yet: the first users are the views
  and Kubernetes (Spec 18).
- Next: 17.3, data grid: filtering, status colours, selected row.

## 2026-12-13: Spec 17.3 (data grid) done

- Filter box and per-column filters (saved properties `filter`, `columnFilters`, so bindings can set them),
  `colorRules`, `keyColumn`, runtime-only `row`, `rowActions` with the `RowAction` slot, live-source state in
  the footer. Data grid extension 1.1.0, needs SDK 1.8. Orders sample regenerated. Suite green.
- Choices: rule syntax `column = value -> colour` (tinted row); key column defaults to `id`, `name`, first;
  `row` follows the grid's view, so it needs the grid to exist on screen (it does, hidden pages included).
- Next: 17.4, log viewer.

## 2026-12-13: Spec 17.4 (log viewer) done

- Built-in `logview` type, `LogBuffer`/`ILogSource` (Core, part of SDK 1.8), `LogViewerView`, help topic. Suite green.
- Choices: `source` takes objects with the `log-source` capability (pod logs, Loki); without one, scripts
  append. `search` filters, `highlight` marks. Level = first level word near the line's start. Follow is a
  toggle (scrolling up doesn't switch it off).
- Note: in 17.3 one commit went in with a failing test (0eb4104 fixed it); check the exit code before committing.
- Next: 17.5, time-series chart.

## 2026-12-13: Spec 17.5 (time-series chart) done

- Charts extension 1.1.0: `kind` `time`, `seriesColumn`, `window` (`15m`/`6h`/`7d` before the newest point, or
  `from..to`), hover values, click raises `PointSelected` with `time` and `values`. Suite green.
- Choices: a kind of the existing chart rather than a new type; no `aggregate` for time charts; numbers are
  taken as times only in a named `xColumn`.
- Fixed a flaky test: `LogViewerTests.Levels` ran the class's UI-building constructor off the UI thread.
  `HelpCatalogTests.Search_300Topics_IsFast` failed once under load (76 ms, limit 20) and passed on re-run.
- Next: 17.6, alerts, pop-ups and confirm dialogs.

## 2026-12-13: Spec 17.6 (alerts, pop-ups, confirm) done

- `AlertCenter` on each `WorldRuntime` (so islands can't share it; test in AppHostTests), built-in
  `alertlist` type, `Alerts`/`Notify`/`Confirm` in scripts, toast plus a Windows notification through a
  short-lived tray icon (no registration, no sound). Suite green.
- Choices: severities Info, Warning, Critical; key defaults to the title; `popup:` overrides the
  critical-only default (for the rules of Specs 18 and 20); `Notify` also sends the Windows notification;
  at most one Windows notification per 3 s; `Confirm` restores a minimized window and pauses the
  behavior's time limit. Extensions raise through `Context.World.Alerts`.
- To check by hand: that the Windows notification appears (the UIA check can't see it).
- Next: 17.7, `enabled`, `tooltip`, colours and Status light.

## 2026-12-13: Spec 17.7 (enabled, tooltip, colours, status light) done

- `enabled` and `tooltip` on every object with geometry (extensions get them too), `color`/`background` on
  label, button and stat tile, built-in `statuslight`, inspector "Appearance" section. Samples
  regenerated. Suite green.
- Choices: colours are names or `#RRGGBB`, unknown text keeps the theme colour; `enabled` doesn't apply
  in design mode.
- Next: 17.8, sample, help and the UI Automation check.

## 2026-12-13: Spec 17.8 done, so Spec 17 is complete

- `samples/dashboard.oworld.json` (generated by DashboardSampleTests), help for the new types, and a UI
  Automation run of the real app under %TEMP%: bindings, grid selection, bound light and button, confirm
  dialog, alerts and log all behaved. Suite green.
- Deviation: added a built-in "Text table" data source (CSV text), because nothing else could feed a
  sample without a server.
- To check by hand: the Windows notification on a critical alert, also with the window minimized.
- Next: Spec 18.1.

## 2026-12-13: Spec 18.1 (cluster object, typed queries) done

- New extension `objectworld.kubernetes` (KubernetesClient 17.0.14, Apache-2.0; notices and lock file),
  `k8s.cluster`, typed queries, tests against a fake cluster. SDK: `OnePerWorld`, `NamesWindow`. Suite green.
- Choices: the extension only issues GETs; API calls go through the client's HttpClient as JSON.
- No cluster was contacted yet.
- Next: 18.2, live resource tables (`LiveDataSourceRuntime`, list then watch).

## 2026-12-13: Spec 18.2 (live resource tables) done

- `k8s.resources`: list then watch, key names only for secrets/config maps, tests with the fake cluster. Suite green.
- Next: 18.3, pod logs and details.

## 2026-12-13: Spec 18.3 (pod logs, details) done

- `k8s.logs` (log-source) and `k8s.details` (yaml, events). Secret values and annotations hidden. Suite green.
- Next: 18.4, health and alerts.

## 2026-12-13: Spec 18.4 (health, alerts, Argo CD) done

- `k8s.health` with a mode per rule; pure rule evaluation tested with made-up data. Suite green.
- Choices: polls every 15 s; restarts and warning events stay listed for 10 minutes; a `namespace` setting.
- Next: 18.5, port-forward.

## 2026-12-13: Spec 18.5 (port-forward) done

- `k8s.portforward`. Found while testing it: runtimes were only created when asked for, so health, details and
  port-forward would not have started in the app. SDK flag `StartsWithWorld` fixes that. Suite green.
- Next: 18.6, sample, help and cluster checks.

## 2026-12-13: Spec 18.6 done, so Spec 18 is complete

- Sample `samples/kubernetes.oworld.json`; live test (`OBJECTWORLD_K8S_LIVE=1`) and a real-app UIA run against
  objectworld-test with `scripts/k8s-test-workload.ps1` (taken down afterwards). The cluster check passed.
  Grid, title, logs, YAML, health and alerts were seen working; port-forward passed in the live test.
- Found and fixed: the extension lacked its assembly attribute; crash-loop alerts flapped.
- Not checked against a real cluster: node and Argo CD rules (fake data only, as required).
- Next: Spec 19.1.

## 2026-12-13: Spec 19.1 (writable clusters, confirmations) done

- `readOnly` (default on), `confirmByName`, one `ChangeAsync` path, `ActivityLog` written to `--data`/activity.log.
  `RestartAsync`, `ScaleAsync`, `DeleteAsync` (19.4; row menu comes with the sample). Waiting for the user no
  longer counts against a behavior, whoever asks. Suite green.
- Next: 19.3 apply YAML.

## 2026-12-13: Spec 19.3 (apply YAML) done

- `PreviewAsync`/`ApplyAsync` for a file or folder: server-side dry run, line diff in the confirmation, Argo CD
  warning. Kinds limited to the ones the extension knows (namespaced). Suite green.
- Next: 19.2 secret form.

## 2026-12-13: Spec 19.2 (secret form) and 19.4 (row actions) done

- `k8s.secretform`: masked keys, values typed or from the secret store, preview of key names, confirmed and logged.
- Sample grid offers "Delete pod". Checked in the real app against the test namespace (made-up values): delete and
  save both ask; no value reached the activity log or the world file. Test objects removed.
- Next: 19.5 script runner.

## 2026-12-13: Spec 19.5 (script runner) and 19.6 done; Spec 19 complete

- Built-in `scriptrunner` (a log source), help topic, README, architecture; the Kubernetes sample has one with an empty
  folder. Checked in the real app with a script written under %TEMP%.
- Choices: `-ExecutionPolicy RemoteSigned`; parameters named like secrets are masked and left out of the log;
  securestring parameters are not supported.
- Next: Spec 20.

## 2026-12-13: Spec 20.1 to 20.3 done, 20.4 sample and help

- Extension `objectworld.observability`, tests against made-up answers, `samples/observability.oworld.json`.
- Choices: Loki follow is polling, not the WebSocket tail; thresholds are text such as "> 1000" (RabbitMQ: one line per
  queue with "for N" minutes).
- Next: check against test servers in the test namespace, then SPECS-DONE.

## 2026-12-13: Spec 20.4 done

- The sample was checked in the real app against a loopback fake with made-up answers.
- Not done: test servers for Prometheus, Loki and RabbitMQ. Pulling their images needs a disk space check first, and
  that means reading node statistics, which this run may not do. So the three were never run against real servers.
- Noted: the app reads secret key names from the user's secret store (`--data` does not move it); the secret-form check
  will have done so. Nothing was written or printed.

## 2026-12-13: all four specs done

- Added the island test for cluster connections and `docs/SPECS-DONE.md`. The temporary kubeconfig was deleted.

## 2026-12-14: Specs 22 to 26 agreed

- `docs/SPECS-DONE.md` renamed to `docs/archive/specs-0017-0020-summary.md`, so scheduled runs start again.
- Next: Spec 22.1, completion when adding a binding.

## 2026-12-14: Spec 22.1 (binding completion) done

- `BindingCompletion` (Scripting) and `BindingPromptView` (the Bind… dialog). Suite green.
- Choices: the world and desktop are named objects, so they are offered; `sum` etc. are written as `sum("")` with the
  caret between the quotes (column names inside the quotes are not completed); names two objects share are not offered.
- The user's published copy was running; it locks nothing.
- Next: 22.2 dropdown fed by a source.

## 2026-12-14: Spec 22.2 (dropdown fed by a source) done

- `source`, `column`, `labelColumn`; `ObjectTypeDefinition.NormalizeUnlessReference` switches the items rule off while
  a source is set. Kubernetes dashboard sample regenerated (two new default properties).
- Choices: the view clears a missing selection (also in design mode, outside undo); a bound `selected` is left alone;
  empty values are not listed; at most 1000 choices; `SelectedIndex` still refers to `items`.
- Next: 22.3 autocomplete box.

## 2026-12-14: Spec 22.3 (autocomplete box) done

- New `autocomplete` type, view, script handle and help topic.
- Choices: no `labelColumn`; new data never clears `selected` (a server search would lose it on each keystroke); at most
  50 suggestions shown; a script setting `Selected` also fills the box.
- Fixed on the way (a real bug, shown by `HttpEndToEndTests.Cancellation_AndTimeout_StopSlowCalls` failing in full
  runs): a compile cancelled part-way was cached with its exception, so the same script could not be compiled again.
  The 22.2 commit (c322bc4) went in during that failure because the commit did not depend on the test result; commits
  now do.
- Next: 22.4 source editor.

## 2026-12-14: Spec 22.4 (source editor) done

- New `sourceeditor` type, view, script handle, help topic and our own YAML highlighting.
- Choices: typing is stored (not only announced) on the pause or on leaving; `text` up to 1,000,000 characters;
  `selectedText` is a runtime-only property; `Submitted` carries the whole text.
- Next: 22.5 container picker for pod logs.

## 2026-12-14: Spec 22.5 (pod log containers) done

- `ILogChoices` (SDK 1.9), pod container lookup in `PodLogsRuntime`, a container list in the log viewer. Fake cluster
  only; never run against a real one.
- Choices: a pick is not saved and changes no property; for a deployment the containers are those of its first pod; a
  typed `container` is the default for every pod it is set with.
- Seen once: `ClusterTests.PodLogs_FollowEveryPodOfADeployment` timed out in a full run before this change.
- Next: 22.6 sample, help, UI Automation check (needs `--secrets` first for the app check).

## 2026-12-14: Spec 22.6 done, so Spec 22 is complete

- `samples/inputs.oworld.json`, help for binding completion, `--secrets <file>`.
- UIA check of the sample in the running app (no extensions, everything under %TEMP%): completion list and picking
  from it, dropdown, autocomplete pick, typing in the source editor (saved to the world), read-only editor. Passed.
- Found and fixed: the binding list didn't open for text set through UI Automation (caret stayed at the start).
- Not checked in the app: Ctrl+Enter (needs a keystroke; headless test only) and the pod container list (fake cluster
  only).
- Noticed, not changed: explorer list items have their record's `ToString` as UI Automation name.
- Next: Spec 23.1 (Docker).

## 2026-12-14: Spec 23 (Docker) done

- Commits `cc4d722` (connection), `2987014` (tables), `32ed428` (logs, details), `8e10e01` (changes), `9eeadfe` (health),
  `2f37760` (sample, help, docs).
- **The live checks didn't run: Docker wasn't running** (no engine pipe), so it was not started. `LiveEngineTests` has
  never run against a real engine; run it with `OBJECTWORLD_DOCKER_LIVE=1`.
- UIA check of `samples/docker.oworld.json` in the real app against a fake engine on `127.0.0.1`
  (`DOCKER_HOST=tcp://...`): tables, health alert and light, selected container's log and details with environment values
  hidden, readOnly turned off in the inspector, Stop from the row button, confirmation, activity log. Passed.
- Choices: the engine address comes only from `DOCKER_HOST`, never a property; no Docker contexts, TLS or SSH. Health
  rules are fixed (no per-rule modes); exit codes 137 and 143 don't count unless out of memory; "keeps restarting" is 3+
  automatic restarts and still restarting or started in the last 10 minutes; `ignored` leaves containers out. Row actions
  are a data grid's `rowActions` with a script, as in the Kubernetes sample. Remove never forces or deletes volumes.
- Next: Spec 25.1 (GitHub Actions).

## 2026-12-14: Spec 25 (GitHub Actions) done

- Commits `e29e915`, `8dd72f7`, `10f5b12`, `e5821cc`, `13ee52c` and this one. Nothing was ever sent to GitHub: tests
  and the app check used a fake server on `127.0.0.1`.
- UIA check of `samples/github.oworld.json`: runs, failure alert, jobs and steps of the selected run, the log's "needs a
  token" line, readOnly off, Re-run failed with confirmation and activity log. Passed. A job log with a token was only
  tested against the fake in unit tests.
- Found by that check and fixed: a far-off rate-limit reset gave a pause too long for `Task.Delay`, so polling retried
  in a loop; the wait is now at most an hour.
- Choices: one GitHub object per world; at most 20 repositories; alerts look only at the runs listed, and cancelled or
  skipped runs don't change them; artifacts are saved as zips by a script call (`DownloadArtifactsAsync`), prefixed
  `artifact-`, never over an existing file.
- Next: Spec 24.1 (Git).

## 2026-12-14: Spec 24 (Git) done

- Commits `657746d`, `0abd490` and this one. Only repositories made under `%TEMP%` were used, with their own git settings.
- UIA check of `samples/git.oworld.json`: the table (uncommitted, behind), history of the selected repository, a diff,
  Pull all (one pulled, one refused for uncommitted changes), activity log. Passed.
- Choices: repositories up to 4 folders down, at most 100, links not followed; untracked files count as uncommitted and
  refuse a pull; pull is fetch then `merge --ff-only`; no confirmation for fetch or pull (the spec asks for none);
  history and changes accept any repository folder; there is no connection object, so nothing to keep apart between
  world and app (each object is its own world's).
- Next: Spec 26.1 (SSH hosts).

## 2026-12-14: note on a failed full test run

- One full `dotnet test` run failed with many `OutOfMemoryException`s: another program on this computer held most of the
  commit memory. Nothing was stopped or changed; `dotnet test ObjectWorld.sln -m:1` (one test project at a time) was
  fully green. A real bug in one new Git test (changing the world after an `await`) was fixed in the same commit.

## 2026-12-14: Spec 26 (SSH hosts) done

- Commits `f41b202`, `fbe4c92` and this one. The real `ssh` was never run and `~/.ssh` never read: tests use a fake, and the
  app check set `OBJECTWORLD_SSH` to a script under `%TEMP%`.
- UIA check of `samples/ssh.oworld.json`: disks, services, health alert, the selected service's journal, readOnly off,
  restart and saved command each confirmed with the full script, activity log. Passed.
- Choices: dependent objects refer to their SSH host with a `host` reference; the script goes to `sh -s` on standard
  input; fields are quoted shell variables set before the command (not placeholders); restart uses `sudo -n` unless root;
  health thresholds are disk and memory percent, load over twice the processors, failed and required services. A status
  table picks up a changed host address at its next look (up to 30 s).
- Also: GitHub run and job numbers are now text columns, so grids don't add thousands separators.

## 2026-12-15: Spec 27.1 (explorer tabs) done

- Tabs Objects, Queries (connections first), Other (also shared code files), each with a count. Group headings are gone
  from the model (their collapsed keys are no longer saved). Search filters the current tab; the tab labels show matches
  per tab. Selecting an object switches to its tab. Dropping on the empty part of the Objects tab moves to the screen
  (`DropOnScreen`), replacing the "Screen" heading drop.
- Choice: tab labels show matches (not totals) while searching, instead of a separate hint line.
- Tests updated; Desktop tests green. Real-app UIA walk not yet done for the tabs (a published copy is running; I'll
  start my own with temp paths when 27.3 is done).
- Next: 27.2 compact rows and the density setting.

## 2026-12-15: Spec 27.2 (compact rows) done

- Compact rows (min height 20, 1 px margin top and bottom, indent 12, type as a dimmer run on the same line) and a
  density switch. There is no Settings window yet, so the choice is **View → Comfortable explorer rows**, kept in the
  layout settings (`ExplorerComfortable`). Status dot on the icon: rows had none before, so none added.
- Next: 27.3 remember tab and scroll, then the UIA walk, then push and wait for the build.

## 2026-12-15: Spec 27 done (27.3 and the UIA walk)

- Tab and scroll are remembered per world in the layout settings (`explorerViews`, oldest first, 200 worlds), next to the
  collapsed rows. Kept in settings, not the state store; moving it after Spec 29 stays optional.
- `scripts/uia-check-explorer.ps1` rewritten for tabs; run against my own instance with every path under `%TEMP%`: all
  15 checks passed (counts, collapse, Other tab switch on creating a counter, tab saved). The published copy was left alone.
- Not done: a 500-object timing test (the list is virtualized; no timing assertion, per the CI rule).
- Next: push Spec 27, wait for the build, then Spec 28.

- Spec 27 pushed at f0e346a, build not confirmed yet.
- Spec 27 build green (f0e346a). Note: wait-for-build.ps1 needs the full SHA, a short one finds no run.

## 2026-12-15: Spec 28.1 (Tools panel) done

- `ToolsTreeViewModel` and `ToolsView`: a tree of the creatable types by category, search, Enter and double click create.
  It sits as a **Tools tab next to Explorer** in the existing left dock `TabControl` (that tab strip is the "switch at the
  top"; extension panels still open as further tabs). Choice: category order is the ribbon's fixed groups, Files, extension
  categories A to Z, Other.
- Next: 28.2 (remember the choice, Ctrl+D1/D2, drag a tool onto the canvas).

## 2026-12-15: Spec 28.2 (swap with the explorer) done

- The Explorer | Tools choice is saved (`leftTools` in the layout). **Ctrl+D1 / Ctrl+D2** show Explorer / Tools (opening the
  dock; the same key again collapses it). So **the inspector moved from Ctrl+D2 to Ctrl+D3** (needed by the spec's keys);
  menu, help, README and tooltips updated.
- Drag a tool onto the canvas: system drag (`ToolDrag`), drop handler on the desktop canvas creates it at the drop point
  on the desktop (`CreateFromPalette(typeKey, at)`); only tested at the model level, drag and drop itself needs a
  hand check (UI Automation can't drag).
- Next: 28.3 (configurable ribbon).

## 2026-12-15: Spec 28 done (28.3 to 28.5)

- Ribbon is one row of what the user put there (tool, category dropdown, separator), saved as `ribbon` in settings
  (`RibbonSettings`), default = every type category. Drag from the Tools panel to add, drag within to reorder, right-click
  to remove / reset / icons only / separator. The old favorites row, stars and overflow are gone (the old favorites stay in
  the settings file, unused). World, Mode, Edit, Arrange and Tools moved to menus: new **Mode** menu; Arrange commands
  and Snap to grid at the top of **Tools**; **App library…** in File. A test walks every host command to its menu item.
- Deviations: "drag off the ribbon to remove" is not built (a cancelled drag can't be told from a drop outside, so it
  would remove on Esc); use the context menu. Category order in the Tools tree puts Files after Queries.
- `scripts/uia-check-tools.ps1` passed against my own instance (Tools tab, search, menus, ribbon create, tab saved).
  `uia-check-controls.ps1` and `uia-check-files.ps1` now switch to interact mode through the Mode menu (not re-run).
  Drag and drop (canvas, ribbon) is only unit tested: **needs a hand check**.
- Next: push Spec 28, wait for the build, then Spec 29.

- Spec 28 pushed at e2c203b98bfed1205bc9a0efda80b8a86c78e1dd, build not confirmed yet.
- Spec 28 build green (e2c203b).

## 2026-12-15: Spec 29 done (with deferrals)

- State database per world in `<library>/state`, `State` script global (keys per object, shared, tables), copy on Duplicate,
  removal on Delete forever, island test (apps have no state), World menu: World state… / Export state… / Import state….
- Simplest choices, as the spec leaves open: the "State page" is a confirm dialog showing size, key count and each table's
  rows with a Clear all button (no per-table clear, no Open folder); Export with state in the export dialog not built.
- Deferred: bindings `state:<object>.<key>` and a table as a grid/chart `source` (need engine plumbing), 29.4 (optional).
- Next: full test run, push Spec 29, wait for the build, then Spec 30.

- Spec 29 pushed at bc7448f0ede7703b738e233f10212f8b4b79867b, build not confirmed yet.
- Spec 29 build green (bc7448f).

## 2026-12-15: Spec 30 (partly)

- One shared `ObjectMenu` (Do part, Object part) shown by the canvas (design mode) and the Explorer; window commands in design mode; title-bar buttons and title-bar menu work in every mode.
- Deferred: extension commands (30.4, no extension command API yet), actions for dropdown/chart/grid/browser/timer, Tools panel row menu, interact-mode canvas menu (controls keep their own menus), Properties item.
- Not done: the "caused by menu" label in the Activity log (events are raised exactly like interact mode).
- Next: full test run, push Spec 30, wait for build, then Spec 31.

## 2026-12-15: Spec 31 (partly)

- Charts extension: kinds `area`, `stackedColumn`, `stackedBar`, `stackedArea`, `pie`, `donut`, drawn by hand in `ChartPlot` (no new package); pie folds slices after the 11th into "Other", refuses negatives and all-zero data with a message on the chart; hover/click work for slices; stacked axis covers the totals. Model tests plus a view test that switching `kind` keeps the source.
- Deferred, to stay small: scatter, bubble, histogram, gauge, stat; the new properties (`sizeColumn`, `bins`, `min`, `max`, `warnAt`, `dangerAt`, `trendColumn`, `showLegend`, `showValues`) since only deferred kinds need them; Tools panel shortcuts per kind; charts sample world; chart right-click actions; image comparison tests. Drawing of the new kinds **needs a hand check** (headless tests don't render).
- Next: full tests, push 30+31 together (31 is not a separate push gate if green), wait for the build, write SPECS-DONE.

- Specs 30 and 31 pushed together at a95973862dc56164e6715e0edbee30a59d172746 (each committed on its own), build not confirmed yet.
- Specs 30 and 31 build green (a959738). SPECS-DONE.md pushed at 959b3707701c96dee309708e38dae4ba18fb2397, build not confirmed yet.
- SPECS-DONE build green (959b370). All five specs finished.

## 2026-12-17: Spec 32.1 (state bindings) done

- A binding hole `{state:Object.key}` / `{state:shared.key}` reads the world's state (`BindingEngine.State`, set by the session; apps have none). Rewrites on `ValueChanged`; missing key = empty/default with note "no value yet" (shown in the inspector); renaming the object rewrites the hole; the hole isn't a dependency, so no false cycle.
- Simplest choices: read only (there is no two-way binding in the product, so "writing from a control" has nothing to attach to); no key completion in Bind… (not built). Untrusted: bindings are off and the inspector says why.
- Next: 32.2 (State table data source).

## 2026-12-17: Spec 32.2 (State table data source) done

- New nonvisual type `statetable` (Data, with the queries): `table`, `where` + `parameters` (@name), `orderBy`, `limit` (1000). `StateTableRuntime` queries through `IWorldState.Query` (same checks as Spec 29), refreshes 150 ms after `IWorldState.TableChanged` (new event, raised by insert/update/delete/clear/import), so a burst makes one refresh. State reaches it only via `ExtensionServices.StateProvider`, which apps don't set (island). Untrusted world: no rows. Bad names/clauses: no rows and a diagnostics warning.
- Choice: an empty or missing table has no columns until it has a row.
- Next: 32.3 (export with state, attach on import).

## 2026-12-17: Spec 32.3 and 32.4 done

- Export world: when the world has state, a confirm "Include its state too?" (asked after the file is chosen: the export has no options dialog, so the simplest fit) writes `<base>.oworld-state` beside the world file. Import: a state file with the same base name asks "Import its state too?" and `ImportFrom`s it into the new world (Inspect checks first). 
- World state…: new `IDialogService.ChooseAsync` (button per choice + Close); choices Clear all, Clear table X, Open folder (explorer /select; injectable `OpenStateFolder`, not run in tests). Each clear is confirmed.
- Next: full tests, 32.5 (explorer state into state database), then push Spec 32 and wait for the build.

## 2026-12-17: Spec 32.5 (explorer memory in state) done

- `ExplorerMemory` stores tab/scroll/collapsed rows in each world's state file under scope `app:explorer` (keys `view`, `collapsed`); scripts' scopes are `obj:`, `shared`, `workspace`, so they can't reach it (tested). It opens the file per call, so it works for the world being left. Old settings entries are read once, moved, removed from settings. State can't be opened = forgets. Nothing remembered = no file made. Without a state folder (tests, no library) the old settings path stays. Key counts on the State page ignore `app:` keys.
- Choice: Clear all (and importing state) also clears the explorer memory, since they replace the whole file.
- Next: full tests, commit, push Spec 32, wait for the build.

- Spec 32 pushed at 35bd74ac3ccf454a77773a6f92e76e9f3b345731, build not confirmed yet.
- Spec 32 build green (35bd74a).

## 2026-12-17: Spec 33.1 and 33.2 done

- `WorldViewHost` records a right-click with a tunnel handler (handled events too): selects the innermost `ObjectView` under the pointer in both modes (the old per-view selection in design mode made the outermost win, so it was removed), remembers the point and the container; the context menu is now `ObjectMenu.For(id, at)` (+ Dock only when the object has `dock`) or, on empty desktop, `ObjectMenu.ForCanvas` (Paste, Add here by category at the point). Containers' own menus also get Add here, which creates inside them (`CreateFromPalette(type, at, inside)`). Menu key / Shift+F10 open the menu for the selection.
- Choices: no Select all (nothing to select many with); empty-desktop Dock choice omitted (the desktop has none). Real-app check by UI Automation not done: right-click can't be sent through UIA; covered by headless mouse tests.
- Next: 33.3 (custom ribbon sections).

## 2026-12-17: Spec 33.3 and 33.4 done

- Settings: `RibbonSettings.Sections` (name → `RibbonSection(icon, tool ids)`), entry `sec:<name>` in the ribbon list; unavailable tools are hidden but kept. `RibbonViewModel`: AddSection / RenameSection / SetSectionIcon / DeleteSection(keep) / AddToSection / AddCategoryToSection / RemoveFromSection / MoveInSection / CopyCategoryToSection, names checked (empty, duplicate case-insensitively, 40 chars). `RibbonView`: section button + flyout ("Drag tools here" when empty), right-click menus, `DropPayload` puts a drop on a section's button inside it and between entries on the ribbon; tools in a section can be dragged (new `sectionTool:` payload) to reorder or out.
- Choices: icon list is every app icon; dropping on a section's open flyout items is wired but a drag can't start while a flyout is open, so it is the reorder path that matters. Highlight of the drop target not built. Real drag and drop needs a hand check (headless can't drag).
- Next: 33.5 (menu actions for dropdown, chart, grid, browser, timer; Properties), 33.6 (Tools panel row menu).

## 2026-12-17: Spec 33.5 and 33.6 done (33.5 in part)

- `ObjectMenu`: Choose / Clear selection (drop-down, list, radio), clock Run now / Pause / Resume, and for any object with a `source` reference: Copy as CSV (`ObjectMenu.Csv`), Copy selected row (when `row` is a map), Refresh (when the source is `IRefreshable`); Properties opens the inspector (`showProperties`). Tools panel rows: `ToolsTreeViewModel.RowMenu` (Create here, Add to ribbon ▸ Ribbon / sections), attached as context menus in `ToolsView`.
- Deferred (needs an extension command API, as 30.4): browser Back/Forward/Reload, chart Copy as image / Clear selection, behaviors' Run now; "caused by menu" label.
- Next: full tests, push Spec 33, wait for the build, then Spec 34.

- Spec 33 pushed at 15b62edb03978a138ae7e0290437e9b102fa7ac5, build not confirmed yet.

- Spec 33 build green (15b62ed).

## 2026-12-17 (Spec 34)
- Spec 34 done: Document and Document editor types, 2 MB / 20 MB / table limits, content kept exactly (4 MiB string ceiling, per-property limits), `Docs` script global, `{doc:Name.content}` bindings, table documents as data sources, editor view (source + preview, XML check and Format, typed grid, CSV export), secret warning, Open in editor menu item, samples/documents.oworld.json, help topics.
- Simplest choices / deviations: a table stores `columns` as `name:type` lines and rows as header-less CSV in `content` (not a separate `rows` property); the HTML preview is a safe subset converted to Markdown (scripts, styles, frames dropped, images as alt text, only http/https links); no world-format version bump (older builds keep unknown types as placeholders); the Explorer double-click is replaced by the object menu item "Open in editor".
- Not built (marked in the spec table): CSV import dialog (the import logic and type guessing exist and are tested), cell copy/paste, column rename/reorder UI, frozen column, drag-split divider.
- Next: push, wait for the build, then Spec 35.

- Spec 34 pushed at 29e069f42fce8c6e8651da144a23128578cdd1d9, build not confirmed yet.
- Spec 34 build green (29e069f).

## 2026-12-17 (Spec 35)
- Spec 35 done: Form type and FormView (fields as JSON, six field types, per-field rules with messages that name the limit, secret fields), submit to a table document (append, update by key, upsert; refusals keep the typed values), Submitted event with typed values and an answer through `message`/`error`, double-click guard (Submit off until answered or 2 s), live `values` for bindings, edit the selected row via `rowSource` with New, samples/forms.oworld.json, help topic.
- Simplest choices / deviations: fields are edited as JSON in the inspector (no Fields… dialog); no `Validate` event; Escape doesn't reset; unsaved changes are kept with a message instead of a confirm dialog; dates are typed as text yyyy-MM-dd; the untrusted-world message is built but not tested; no UI Automation walk (headless tests only).
- Next: push, wait for the build, then write docs/SPECS-DONE.md.

- Spec 35 pushed at ce363d9cfe27a50c06a534ccc7f45c738966f0c3, build not confirmed yet.

- Spec 35 build green (ce363d9). SPECS-DONE.md written.

## 2026-12-19 (Spec 36)
- 36.1 and 36.2 done: `World.Create(..., parent)` (both forms), `ContainerObject.Children` (handles; hides the id list on containers, two Dock tests now use `Snapshot.Children`), `handle.MoveTo(parent, index)` using the existing create/reparent commands. Tests in `ScriptedContainerTests`.
- Next: 36.3 (Clone; move Copy/Paste logic from Desktop into core).

- 36.3 done: `SubtreeCopy` in core (new IDs, inside references follow, external kept, code enabled/disabled, unique names, offset); `EditOperations.Paste` now calls it; `World.Clone(source, name, parent)` (one `RestoreObjectsCommand` = one undo step; 500-object clone limit, 20,000 world limit). Simplest choices: the 2,000 app limit isn't checked in Clone itself (the existing app-document validation still applies when an app is saved); an explicit clone name is also made unique with a suffix.
- Next: halfway push (after this commit), wait for build, then 36.4 (sample without the pool).

- Spec 36 halfway (36.1-36.3) pushed at c73be9c5a32413dc6095f5086da25adbb5a3f4d6, build not confirmed yet.

- Halfway build green (c73be9c).
- 36.4 and 36.5 done: sample rebuilt around a hidden `DocTemplate` window cloned per document (tests: make/open/close/reopen/delete, ninth window, save and reopen); help + architecture + completion test. No UI Automation walk.
- Next: push, wait for the build, then SPECS-DONE.md was written with this commit.
- Spec 36 pushed at 5a506f29efc3042de021e1651a2671c05885068e, build not confirmed yet.
- Spec 36 build FAILED at 5a506f2 (step: dotnet test, Release). Could not reproduce on a fresh clone under %TEMP% (CI=true, two cores, affinity 2): full suite green. SPECS-DONE.md removed until the build is green. Re-pushing to see whether it was a flake (attempt 1).
- Build green at 4b902e1 (the earlier failure was a flake). SPECS-DONE.md written again.
- Spec 36 final build green (e00e249). All done.

## 2026-12-19 (Spec 37.0.1)
- 37.0.1 done: new extension `objectworld.spreadsheet` (project, manifest, solution, lock files, help, tests project, Desktop.Tests wiring and help test), `Spreadsheet` type (`workbook` JSON string, `readOnly`), `Workbook`/`Sheet`/`Cell`/`CellStyle` model, `WorkbookSerializer` (fixed order, shared styles, unknown keys kept, newer version refused, strict checks), `SpreadsheetLimits`, `CellAddress`. 37 tests; full suite green.
- Simplest choices: the property validator only checks size (parsing 25 MB on every set would be slow); a workbook JSON must list `styles` before `sheets` (our writer does); output is compact JSON, not one cell per line; borders are kept as unknown style keys until 37.0.7 types them.
- Next: 37.0.2 (the grid control: model for selection and scrolling first, then the drawing).

## 2026-12-19 (Spec 37.0.2)
- 37.0.2 done: `GridModel.cs` (`CellRange` with name-box parsing, `GridGeometry` that measures the whole Excel-sized grid from only the size overrides, `GridSelection` with ranges/headers/all), `SheetGridControl` (self-drawn headers, cells, overflow text, `####`, selection, wheel and drag-scroll, scroll extent = used range + a screenful growing as you scroll; input through public methods so tests drive it), `SelectionStats`, `SpreadsheetView` (renderer: name box, scrollbars, status bar, `workbook` reference slot, capability `spreadsheet` on the Spreadsheet type), help topic, tests (model, control, loaded-extension view in Desktop.Tests). Full suite green.
- Simplest choices: view shows the first sheet until 37.0.6; drag-scroll happens per pointer move (no timer); Ctrl+End and keys come in 37.0.3; no UI Automation walk yet.
- Next: 37.0.3 (keyboard, cell editing, formula bar, name box).

## 2026-12-19 (Spec 37.0.3)
- 37.0.3 done: `CellInput` (typed text → number/percent/currency/date/boolean/formula/text, edit text with `'` guard), `GridNavigator` (Ctrl+Arrow jumps, Ctrl+End, hidden lines), editing in `SheetGridControl.Editing.cs` (keys, typing, F2/double-click, Enter/Tab rules incl. return to the row start, Esc, Alt+Enter, Ctrl+Enter fill, Delete, Backspace, Ctrl+;, Ctrl+B/I/U, read-only, refusals keep the edit open), formula bar in `SpreadsheetView`, saving the workbook back through `SetPropertyCommand` (view doesn't reload its own write). Tests in `EditingTests.cs` and a Desktop test for write-back. Full suite green.
- Simplest choices: the in-cell editor is drawn by the control (own caret, Left/Right/Home/End/Back/Delete only, no selection inside the text); formulas are stored unchecked until part 01 (no syntax check, point mode, reference colours or F4 yet); typing a formula keeps the cell's value empty until the evaluator exists; Ctrl+Z/Y and Ctrl+F/H wait for 37.0.4 and 37.0.8; no UI Automation walk yet.
- Next: 37.0.4 (clipboard, fill, undo and redo).

## 2026-12-19 (Spec 37.0.4)
- 37.0.4 done: `UndoLog` (one step per user action, all-or-nothing rollback, 100+ steps within 20 MB, per workbook), `SheetGridControl.Clipboard.cs` (Copy/Cut as tab-separated text plus an in-app clip with formulas and formats, `PasteText` with modes All/Values/Formulas/Formats and transpose, tiling, refusal whole), `FormulaReferences` (text scan that shifts references on paste and follows them on cut), `SeriesFill` (numbers, weekdays, months, `Item 1`), fill handle (drag, Ctrl toggle, double-click, Ctrl+D/R), marching ants, keys Ctrl+C/X/V/Z/Y. Tests in `ClipboardFillUndoTests.cs`. Full suite green.
- Simplest choices: Ctrl+Alt+V pastes values (no dialog); cut across two sheets doesn't make references follow; reference scan stays until the parser of part 01; scripts' undo steps come with the script API (37.2).
- Next: 37.0.5 (rows and columns: size, insert, delete, hide, freeze).

## 2026-12-19 (Spec 37.0.5)
- 37.0.5 done: `SheetGridControl.Structure.cs` (insert/delete rows and columns with cells, sizes, frozen counts and formulas in every sheet following, #REF! and shrinking ranges; size, hide/unhide, autofit; freeze; all one undo step through `UndoLog.Record` side effects), pointer resize on header borders (several selected lines at once, double-click autofit, cursors), right-click menu, keys (Ctrl+Plus/Minus, Ctrl+9/0), frozen panes drawn in bands (`ScreenX/ScreenY`, `FrozenWidth/Height`), `Notice` shown above the grid. `FormulaReferences.Rewrite` now understands ranges. Tests in `StructureTests.cs`.
- Simplest choices: no Width…/Height… dialogs; Ctrl+Plus on plain cells inserts whole rows; defined names aren't rewritten; autofit of a row means back to the default height until wrap text exists (37.0.7).
- Next: 37.0.6 (sheet tabs).

## 2026-12-19 (Spec 37.0.6)
- 37.0.6 done: `SheetGridControl.Sheets.cs` (add, rename, delete with confirm, move, tab colour, hide; formulas and defined names follow renames and deletes; all undoable via `UndoLog.Record`), tab strip in `SpreadsheetView` (click, double-click rename, drag reorder, context menu, +, Ctrl+PageUp/Down), `FormulaReferences.QuoteSheet`. Tests in `SheetsTests.cs` and a Desktop view test.
- Simplest choices: confirm for deleting a sheet with data is "choose Delete again"; selection and scroll reset when switching sheets.
- Next: 37.0.7 (formatting and number formats).

## 2026-12-19 (Spec 37.0.7)
- 37.0.7 done: `NumberFormat` (General, digit patterns, thousands, percent, scientific, quoted text, sections with `[Red]`, dates and times with AM/PM, `@`), cells drawn with their style (font, colour, fill, borders, alignment, indent, wrap, `####`), `SheetGridControl.Format.cs` (`FormatCells` and the named operations, whole rows/columns keep a line style that later typing inherits, format painter, row autofit for wrapped text), `SpreadsheetToolbar`, copy gives formatted text, edit text shows `12%` and dates as typed. Tests: `NumberFormatTests`, `FormattingTests`, a headless render test in Desktop.Tests.
- Simplest choices: no Format cells… dialog (toolbar plus a custom-pattern box); default colours aren't theme-aware; borders are `thin` or `thick` black; wrap sets row height once (no live regrow when a column is resized); `?` in patterns acts like `#`.
- Next: 37.0.8 (sort, find and replace), then push part 00 and wait for the build.

## 2026-12-19 (Spec 37.0.8)
- 37.0.8 done: `SheetGridControl.Sort.cs` (current region, header detection, stable multi-key sort, formulas shift with their row, one undo step), `SheetGridControl.Find.cs` (find all/next/previous, whole cell, case, formulas, workbook, replace one/all as one step, typed replacement values), `SpreadsheetFindPanel`, Sort buttons and flyout in the toolbar, Ctrl+F/H. Tests in `SortFindTests.cs` and a Desktop panel test.
- Simplest choices: multi-column sort is a text box (`B, C desc`) in a flyout; Find All shows 500 results at most; sorting formulas only shifts relative row references (the parser of part 01 may refine).
- Spec 37 part 00 is complete. Next: full tests, push, wait for the build, then part 01 (formulas).

- Spec 37 part 00 (37.0.1-37.0.8) pushed at 0e0a080a13872ff19eec14e64853d5846b70b914, build not confirmed yet.

- Spec 37 part 00 build green (e9b8351).

## 2026-12-19 (Spec 37.1.1-37.1.5)
- Done: `Formulas/` (parser with positions, standard-form writer, evaluator, 58 functions, `WorkbookEngine` with dependency graph, topological recalculation, `#CIRCULAR!`, 10,000 chain limit, volatile functions), `FormulaReferences` on the AST (copy, fill, cut, insert, delete, sort, sheet rename), names from the name box, `FormulaHelp` (suggestions and argument marker), F4, pointing, reference outlines. Tests: `FormulaTests`, `EngineTests`, `NamesAndHelpTests`; full solution tests green.
- Simplest choices: calculation is synchronous (no Calculating mark; 50,000 formulas are fast); whole-column ranges are exempt from the 1,000,000-cell range limit (only stored cells are visited); the 50,000-formula test is not chained because of the 10,000 chain limit (a separate 12,000 chain test checks the limit); everything is recalculated on load; formulas are stored in standard form; pointing with a mouse drag extends the range, arrow keys move one cell (no shift-extend).
- Next: push part 01, wait for the build, then part 02.


- Spec 37 part 01 (37.1.1-37.1.5) pushed at c75d98ce0008bc986a3515f53fa2dfc711a3ebdf, build not confirmed yet.

- Spec 37 part 01 build green (6af9503).

## 2026-12-19 (Spec 37 part 02, partly)
- Done: `SpreadsheetScripting.cs` (`SpreadsheetObject` handle: `Sheet`, `AddSheet`, `RemoveSheet`, `SheetNames`; `SheetHandle`: `Get`, `Set`, `Range`, `UsedRange`, `ImportCsv`, `ExportCsv`; `RangeHandle`: `Values`, `Clear`, `Fill`, `Format`), `CsvFormat` (quotes, line breaks, BOM, tab), help topic `spreadsheet-scripting`. Tests: `CsvTests`, a Desktop test driving the handle (all members, a 100,000-cell write).
- Deferred and why: bindings `{sheet:...}`, data sources and charts from a range need a binding/data-source hook in Core that doesn't exist (`{doc:}` is hard-coded there); the `Sheets` global and `Changed` event need plumbing through three script engines; CSV import dialog, table-document conversion, sample world and the Document workspace kind were not done. Simplest choice: scripts use `World.Find<SpreadsheetObject>(name)`.
- Next: part 03 (xlsx), then Spec 39.


- Spec 37 part 02 (partly, see above) pushed at a77770f4f1852f786cfcb45b4c2ec57051b028e8, build not confirmed yet.

- Spec 37 part 02 build green (bda18d8).

## 2026-12-19 (Spec 37 part 03, partly)
- Done: `XlsxReader.cs`/`XlsxWriter.cs` (`Xlsx.Read`, `Xlsx.Write`, `XlsxReport`, `XlsxException`): zip limits, DTD prohibited and no resolver, macros refused, unsafe names ignored, shared strings, inline strings, 1904 dates, shared formulas expanded, array formulas kept as values, unsupported formulas kept as value plus text (`x` in the cell) and written back, styles and number formats, widths, heights, hidden, freeze, tab colour, names. Script `ImportXlsx(bytes)`/`ExportXlsx()`. Tests in `XlsxTests.cs` (round trip, refusals, DTD with a file in %TEMP% not read, 200,000 cells, structure) and the Desktop script test.
- Not done: menu and dialogs in the view, fods, borders in xlsx, checked-in sample files, streaming. Hand check needed: open an exported file in Excel or LibreOffice.
- Next: push part 03, wait for the build, then Spec 39.


- Spec 37 part 03 (partly, see above) pushed at 5fdbbac3baad1daab45d47ff2a0beb4527f6deba, build not confirmed yet.

- Spec 37 part 03 build green (454f6af). Spec 37 is complete with the deferrals listed in the part logs.

## 2026-12-19 (Spec 39)
- Spec 39 tasks 39.1-39.5 done (see the spec's table for the small gaps): `ExplorerTab` on types, new tabs, vertical strip with rotated labels, type groups, search counts, `ExplorerSectionsTests`. Build and full tests green.
- Not done: UI Automation walk (an ObjectWorld.Desktop process was already running, so no real-app check this run); 5,000-object test.
- Next: push, wait for the build, then `docs/SPECS-DONE.md`.

## 2026-12-20
- Committed the leftover from an interrupted run (right-click inside a running app, two Desktop tests); full solution tests green.
- Spec 39 (with the Spec 36/37 commits ahead of origin) pushed, build not confirmed yet. Next: Spec 40, task 40.1 (flaky test).

## 2026-12-20 (40.1)
- The Spec 39 push failed CI on the known flaky test (`Imports_AreUntrusted_...`): it wrote files into `objectworld-tests\library`, a shared folder that only exists when some other test creates it. Fix: `DocumentTests` now has its own `_scratch` folder (unique, created and deleted by the class). `SharedFolderGuardTests` fails if a test uses a fixed folder under `objectworld-tests` or a `".."` parent. Desktop tests green 5 times, and once with `CI=true` on two processors.
- Next: push, wait for the build, then 40.2.

- Group A (40.1) pushed at 48af4c6, build green (and the Spec 39 build is covered by it). Next: group B, 40.2 (`Sheets` global and `Changed` event).

## 2026-12-20 (40.2)
- 40.2 done: `Sheets` script global (`ScriptSheets`: indexer, `Exists`, `Names`; wired into workspace and behavior globals), and the `Changed` event on Spreadsheet. Core got a small hook, `ObjectTypeDefinition.DescribeChange`; `BehaviorEngine` batches those changes (100 ms) and raises `Changed` with `sheet`, `range`, `by` (`user` or `script`), `count`, `changes`. Workspace runs now tag their edits as the script's. Test in `SpreadsheetExtensionTests`; full solution green.
- Simplest choices: `Sheets[...]` is `dynamic` (the extension's handle type isn't visible to Scripting, so no completion of its members); the loop stop is the existing 8-hop chain limit, not 20 rounds; "range" is the bounding box of differing cells.
- Next: 40.3 (`{sheet:…}` bindings and range data sources).

## 2026-12-20 (40.3)
- 40.3 done: Core binding hook (`TypeRegistry.RegisterBindingSource`, `BindingTemplate.SourcePathOf` for `{prefix:Object!rest}`; the object is a dependency and follows renames), `AddBindingSource` in Extensibility (carried by the catalog as a feature), the `sheet:` source (`#REF!`, `#NAME?`, `#VALUE!` for a range; recovers when the sheet is back), `SheetDataRuntime` (a Spreadsheet is a data source of its first sheet's used range; new type `spreadsheet.range` with `workbook`, `range`, `header`), help topic, tests (Core binding parse and rename; Desktop bindings, data sources, island).
- Simplest choices: values from `{sheet:…}` are the displayed text (a string); refresh 100 ms after a change; the object itself uses the first sheet and header always; a bad range publishes nothing.
- Next: 40.4 (charts from a range).

## 2026-12-20 (40.4)
- 40.4 done: charts already take any data source, so a Spreadsheet or Spreadsheet range works as `source` (40.3); added "Insert chart from selection" to the cell menu (makes a `spreadsheet.range` and a `charts.chart` beside the view, source bound, x and y columns set). Desktop test with both extensions loaded.
- Next: 40.5 (CSV import dialog, table-document conversion).

## 2026-12-20 (40.5)
- 40.5 done: `CsvImport` (decode with BOM and UTF-8, UTF-16, Windows-1252, Latin-1; separator detection; text columns; 50-row preview), `CsvImportDialog`, `SheetGridControl.ImportCsvText` and `PutInputs` (one undo step, refused whole when it doesn't fit, fields starting with `=` stay text), `SheetTables` (range to table document with typed columns and back), a "Data" button in the toolbar (Import CSV, Make table document from selection, Fill from table document). Tests: `CsvImportTests` and a Desktop test.
- Simplest choices: a table's first row is a header only when all of it is text; the used range is taken when one cell is selected; the file picker isn't tested (hand check).
- Next: 40.6 (sample world, then the document-workspace Spreadsheet kind).

## 2026-12-20 (40.6)
- 40.6 done: `samples/spreadsheet.oworld.json` (made-up budget: Plan and Log sheets, formulas, formats, a name, a chart on a range, a label bound to the Total, a button that appends an expense) with a generator test and a test that runs the button; the document workspace sample's New list has `spreadsheet` (a hidden `SheetTemplate` window cloned per spreadsheet; scripts use generic handles, so they compile without the extension), with a test for make, open, raise, close and delete.
- Group B (40.2 to 40.6) is complete. Next: full tests, push, wait for the build, then group C (40.7).

- Group B (40.2-40.6) pushed at 4b6d73ea757bc9c7aeeff2ccf8cf574aaf1044a8, build not confirmed yet.

- Group B build green (4b6d73e). Next: group C, 40.7 (formula editing).

## 2026-12-20 (40.7)
- 40.7: checked the code first. Point mode (click, drag, arrows), coloured reference outlines, F4 and the refused unreadable formula (stays in edit mode, message with the character position) were already built (37.1.x) and tested. Missing was Shift+arrow extending the pointed range: added, with tests for arrows and for click and drag while pointing.
- Simplest choice: references are outlined in distinct colours on the grid; the text in the edit box isn't coloured.
- Next: 40.8 (dialogs).

## 2026-12-20 (40.8)
- 40.8 done: `SheetDialog` base with `PasteSpecialDialog` (Ctrl+Alt+V, menu), `LineSizeDialog` (Column width…, Row height…), `FormatCellsDialog` (Ctrl+1, menu; number, font, fill, border, alignment; `ApplyFormat` is one undo step), `SortDialog` (three keys, replaces the `B, C desc` box), `ConfirmDialog` for deleting a sheet with data (`RequestDeleteSheetAsync`). Transpose now also works for pasted plain text. Tests: `DialogModelTests` and a Desktop test (dialogs read and written through reflection; no window means a refused delete).
- Simplest choices: borders in Format cells apply one kind at a time (or leave as they are); colours are the toolbar palette; the dialogs themselves are checked by hand (UI Automation walk in 40.21).
- Next: 40.9.

## 2026-12-20 (40.9)
- 40.9 done: defined names are rewritten on insert and delete of rows and columns (undoable; a deleted target shows `#REF!`); `GridColours` light and dark sets chosen from the theme (`DarkOverride` for tests); each sheet keeps its selection and scroll in the view; a timer keeps scrolling while the pointer is held past the edge. Also fixed a bug found on the way: extending a selection by dragging used to scroll straight back to the anchor cell (`ScrollIntoView` on every change), so dragging past the edge never scrolled.
- Simplest choices: the remembered selection is the last range (not every Ctrl range); the headless renderer keeps no pixels, so the dark colours are checked by property, and drawing doesn't throw.
- Next: 40.10 (xlsx in the view).

## 2026-12-20 (40.10)
- 40.10 done: borders are read and written in xlsx (thick and medium become thick, other lines thin; colours are not kept). Data menu: Import… (xlsx adds sheets or replaces, as one undo step; csv/tsv/text go to the CSV dialog), Export workbook / this sheet, an import report dialog with Copy, safe write through a temporary name. A 250,000-cell round trip test passes without a memory problem, so no streaming.
- Deviations: the rejects (`../` entry, compression bomb, macro file) were already tested with in-memory files in `XlsxTests`, so no binary xlsx files are checked in. "Spreadsheet from file…" in the Add menu is not built (needs the shell's Add menu); import into an existing spreadsheet covers it. 
- Next: 40.11 is optional and skipped; run the full build and tests, then push group C.

- Group C pushed at 543bc9b7d189e5b45a997e507792fb130bdbcdd0, build not confirmed yet.
- Group C build green (543bc9b). Next: group D (40.12 explorerTab in manifests).

## 2026-12-20 (40.12)
- 40.12 done: `explorerTabs` in the manifest (type key to tab, validated against `types`), carried on `ExtensionSource` and applied by the catalog when the type sets no `ExplorerTab` itself (`ExplorerTab` is now `set`, not `init`). Test: every registered non-visual type lands in a real tab except `world`, `files.file`, `files.folder` (listed as deliberately Other).
- Simplest choice: shipped extensions still set the tab in code; the manifest key is for authors who prefer it.
- Next: 40.13.

## 2026-12-20 (40.13)
- 40.13 done: Collapse all and Expand all act on the current tab (also from a right-click on the tab button); groups opened in a crowded tab are saved with the collapsed keys as `open:group:...` entries (no storage change); the tab strip drops the rotated names and keeps icons when the explorer is too short (`ExplorerView.IconsOnly`, buttons keep their automation names and tooltips). Test with 5,000 objects.
- Observed, not fixed: the explorer rebuilds on every structural change, so creating 5,000 objects one by one takes about 20 s (O(n squared)); one rebuild after a bulk load is fast. Worth coalescing later.
- Next: group D is done; run the full build and tests, push, wait for the build. Then group E (40.14).

- Group D pushed at 514a95dcb0bae3c813737ff277454fcf25a69f9d, build not confirmed yet.
- Group D build green (514a95d). Next: group E (40.14 chart kinds).

## 2026-12-20 (40.14)
- 40.14 done: chart kinds `scatter`, `bubble`, `histogram`, `gauge`, `stat` with properties `sizeColumn`, `bins`, `min`, `max`, `bands`; models in `ChartShapes.cs` (`ScatterModel`, `HistogramModel`, `GaugeModel`, `StatModel`) drawn by hand by `ShapePlot` (no new package). Tests: `ChartShapeTests` (bins, scales, clipping, bands, trend) and a Desktop test that switches every new kind over a fake source and renders it without throwing.
- Simplest choices: gauge bands are one or two thresholds (good, warning, bad), not arbitrary coloured ranges; stat's trend is the change from the previous row; scatter, bubble and histogram don't raise `PointSelected` yet. Nothing renders headless, so the drawing is for the user's hand check.
- Next: 40.15.

## 2026-12-20 (40.15)
- 40.15 partly done: `samples/charts.oworld.json` (one chart of each of 12 kinds over made-up numbers in a Spreadsheet, each reading a `spreadsheet.range`; generated and checked by `ChartsSampleTests`), and `showValues` (value labels at the ends of column and bar charts, skipped when the bars are under 8 px thick). 
- Deferred to 40.16 because they need the extension command API: the chart right-click actions (Copy as image, Change kind, Clear selection). Tools panel shortcuts per kind are not built (the palette already creates a chart, and `kind` is one dropdown in the inspector).
- Next: 40.16.

## 2026-12-20 (40.16, 40.17)
- 40.16 partly done: `ObjectCommandDefinition` and `WithCommand<THandle>(id, label, run, when, icon)` on a type registration; `ExtensionCatalog.CommandsFor`; `ObjectMenu` lists them after the built-in entries (a failing command shows a status error; a failing condition hides the command). The charts extension declares "Show as column, bar, line, pie, scatter, stat". Test in `ChartExtensionTests`.
- Deviations: the browser Back/Forward/Reload, behavior Run now, chart Copy as image / Clear selection and the spreadsheet Insert chart / Export commands are not done: each needs the live view (navigation, rendering, the grid), and a command only gets the handle, as a script would. Commands are not yet listed in help or completion.
- 40.17 (Tools panel row menu, drag highlight on ribbon sections) deferred: UI-only work that can't be checked headless; listed for the hand check.
- Next: group F's push, then 40.18.

- Groups E and F pushed at b87204cf6c91f4feef68b981ed3cfb4807c57c89, build not confirmed yet.

## 2026-12-20 (40.18)
- 40.18 done: the Bind... dialog completes `{state:` with object names and `shared`, then, after the dot, the keys stored for that object (`BindingCompletion.At(..., state)`; keys only, no value is read; in an app, with no state, only the names). A state table as a grid's or chart's `source` already worked (it is a data source); a test now says so. Writable state bindings are out of scope, as the spec says.
- Next: 40.19.

## 2026-12-20 (40.19)
- 40.19 done in the document editor's table grid: Import CSV button (a file picker, read only, up to 20 MB; comma, semicolon or tab found from the first line; the first line names the columns; a column of numbers becomes a number column; replaces an empty table, otherwise replaces when the table has no rows and adds under the rows when the width matches), `ImportCsv`, `CopyRange` and `PasteAt` (tab-separated, all or nothing; Ctrl+V in a cell pastes a range when the clipboard holds tabs or lines), column rename and move left/right (right-click a column title), and a Freeze first column toggle.
- Deviation: the Spreadsheet's CSV import dialog (with preview) lives in the Spreadsheet extension and the Desktop can't use it, so the table document has the button without a preview dialog. The grid has no cell selection, so range copy is a method (and the Export CSV button) rather than Ctrl+C over a drag. Hand check: the frozen column's rows line up with the others (fixed 34 px rows).
- Next: 40.20.

## 2026-12-20 (40.20)
- 40.20 done: a Fields... dialog (right-click a form; add, remove, reorder, name, label, type, required, default, choices; the other settings of a field are kept; the JSON is checked before OK closes it), a `Validate` event (raised when a field is left and passes, and on Submit, with the field and the non-secret values) answered by the new `invalid` property (non-empty refuses Submit with that message), and Escape resets the form. Tests in `FormTests`.
- Deviations: the answer to Validate is a property the behavior sets, not a return value (behaviors run apart from the UI), so Submit uses the answer to the values last seen; the prompt on closing a form with unsaved changes is not built (switching rows with unsaved changes already refuses with a message, as before).
- Next: group G is done; full build and tests, push, wait; then 40.21.

- Group G pushed at 04e05462f334fd6a76e56fb746fdce5c08d89024, build not confirmed yet.
- Group G build green (04e0546). Next: 40.17 (Create here), then 40.21 and SPECS-DONE.

## 2026-12-20 (40.17, 40.21)
- 40.17: "Create here" in the Tools panel row menu already existed with a test (`RibbonSectionTests`); added the drop highlight: while a tool is dragged over the ribbon its frame turns accent blue (`RibbonView.IsDropTarget`). The real drag is for the hand check.
- 40.21: no user `ObjectWorld.Desktop` was running. Re-ran `scripts/uia-check-explorer.ps1` against the Debug build: all tab and collapse checks pass; its last check was stale (it looked for the tab in the settings file, but the explorer view has been kept in the world state since Spec 32), now it checks the state file. New walks for Specs 33, 34, 35 and 37 were not written (cost and the risk of an unattended UI script against an extension build); they are listed for the hand check in `docs/SPECS-DONE.md`.
- Next: full build and tests, push group H, wait for the build, then write `docs/SPECS-DONE.md`.

- Group H build green (664a93f). Spec 40 is finished; docs/SPECS-DONE.md written.

## 2026-12-27 (new queue, set up with the user)
- Specs 41, 44, 42 and 43 are agreed and queued, **in that order**. The Spec 36 to 40 summary moved to `docs/archive/specs-0040-summary.md`.
- Next: 41.1, the content store.

## 2026-12-27 (41.1)
- 41.1 done: `IContentStore` (`Add`, `Open`, `Exists`, `Delete`, `List`) with `ContentRef` (hash, size) and `InMemoryContentStore` in `ObjectWorld.Core/Files`; `DiskContentStore` in Persistence (temporary file, flush, move). Tests: `ContentStoreTests`, stopping a write at each step included.
- Simplest choices: the methods are synchronous (callers use a background thread for big files); the temporary file is in the store's own folder, not the two-letter one, because the hash is only known at the end (same volume, so the move is still one step). Adding contents that are already there checks them and replaces a damaged copy; it also marks them recent, so clean-up can't remove what is about to be named.
- Next: 41.2, the file tree.

## 2026-12-27 (41.2)
- 41.2 done: `FileTree`, `FileEntry`, `WorldPath` (names and paths), the file commands with one `FileCommandApplier`, `WorldFileLimits`, `FileReference` and `PropertyDefinition.WorldFile` in `ObjectWorld.Core/Files`. The tree is on `WorldSnapshot.Files` and `WorldRuntime.Files`; `WorldRuntime.Contents` is the content store. Undo puts the changed entries back as they were (`SetFileEntriesCommand`) and can say which contents it needs. Tests: `FileTreeTests`, `FileUndoTests`.
- An untitled world that only holds files is no longer thrown away on leaving it.
- Simplest choices: the time of a change is part of the command; deleting for good can be undone too (clean-up keeps the contents meanwhile); something whose folder is gone is restored to the top; limits refuse growth only. A reference is `file:<id>` for the document the object is in, and `world-file:<id>` for a file of the world used inside an app.
- Next: 41.3, saving.

## 2026-12-27 (41.3)
- 41.3 done. The world format is version 6 already (it had to name files to save them): `"files"` in a world and in an app document (`FileTreeJson`). `WorldLibrary.Contents(id)` is a world's store; a world naming contents that were never stored isn't saved; `Files/<id>/index.json` keeps the names; Recover files… in the library window; Duplicate copies contents with hard links, or copies, behind a progress window with Cancel; clean-up on leaving a world. Tests: `WorldFilesTests` (a save stopped at each step, clean-up kept from each place that names contents, five kinds of damaged history), `WorldFilesDocumentTests`. All samples regenerated for the new number.
- Clean-up looks for anything that looks like a hash anywhere in the saved documents, so it can only err towards keeping. It reads every file in the history folder, sub-folders included.
- Note for 41.15: builds between now and then write version 6 without converting documents, so converting must go by what is in the world (the Document type's schema version), not by the format number.
- Not done: contents left by a crash in the middle of Duplicate or import (a folder without an index) are not removed by anything.
- Tests are now run locally as separate processes at the same time (same 2,300+ tests, under a minute instead of three); GitHub still runs them with `-m:1`.
- Next: 41.4, export and import.

## 2026-12-27 (41.4)
- 41.4 done: `ZipPackage` (the document plus `files/<hash>`), `WorldLibrary.PrepareImport`/`FinishImport`/`Export`, `.oworld.zip` and `.oapp.zip` in the dialogs, the app library stores either. App files are format 2. Refused whole, with nothing left behind: unexpected or repeated names, wrong hash or size, missing or extra contents, lies about sizes, over a limit (the message names the setting). A world document that names contents it doesn't carry is refused too. Tests: `PackageTests`.
- Simplest choice: an imported world gets a new ID when the library still has files of a world with its ID, so files kept for recovery aren't mixed in.
- Next: 41.5, limits and the settings page.

## 2026-12-27 (41.5)
- 41.5 done: the limits are in the user settings (`UserSettingsStore.WorldFiles`), edited in Tools > Settings > World files… (`WorldFilesWindow`), which also shows the open world's size, its largest files and the space older versions use, with Clean up and Check files. The status bar shows the size from the warning limit on. Applied to the open world, its app instances and imports at once.
- Simplest choices: there was no Settings menu, so Tools > Settings has this one page. A limit outside its range is brought into it rather than refused.
- Group A is finished.

- Spec 41 group A pushed at f13dba9f8d2a5acdf1448bca603040a8dceac0cf, build not confirmed yet.

Spec 41 group A build green (f13dba9).

41.6: file types from extensions (`AddFileType`, viewer, editor, thumbnail; SDK 1.10), manifest `fileTypes`, `FileTypeCatalog`,
`FileViewRegistry`, `FileView` and `WorldFileContext`. A saved world lists the file types it needs, so a file without its extension is
kept and says what it needs. Full run green, 2,397 tests.

Choices: the message names the extension's ID (a world doesn't store extension names); Open with… is remembered per file extension in the
user's settings, not in the world; an extension may only add views for types it registered itself; the types and views have no menu yet
(the Files pane, 41.8, uses them). Only fake extensions tested.

41.7: built-in file types with a text editor (highlighting, Markdown and HTML preview, JSON and XML check and format, secret warning), the
table editor on `.owtable` files (Spec 34's grid, moved to its own control `TableGrid`), and a picture viewer with zoom, fit and
thumbnails. One shared text per file; encoding and line endings are kept. Full run green, 2,425 tests; locked restore passes.

Choices: `.owtable` is JSON; a file that isn't valid UTF-8 or UTF-16 is not shown or changed, only kept and exported; closing without
answering "Load the new version / Keep mine" keeps both, the typing in a file "name (my changes)"; Export CSV on a table file makes a CSV
file beside it; a picture is decoded at most 8,192 pixels wide or high; shell scripts have no highlighting (AvaloniaEdit has none).

To check by hand: how the editors, the choice bar and pictures look. Headless tests don't decode pictures, so real sizes, zoom and
thumbnails are untested. The Document editor still edits the object's own text until 41.13.

Spec 41 group B build green (9ee6e1d).

41.8: the Files pane, a third tab beside Explorer and Tools: folder tree (when the pane is wide enough), list or icons with thumbnails,
path bar, back, forward, up, search, sorting, New, import, cut, copy, paste, duplicate, delete, recycle bin, Open with…, properties, keys
and drag and drop. A file opens in its own window. The Files extension's ribbon group is now "Computer files". Every test passes: 2,437 in
the full run, where one test that counted two tabs failed; it was corrected and its class run again.

Choices: the tree hides below 460 pixels; icons show at most 500 files (the list is virtualized and has no such limit); pasting a name
that is taken numbers the copy; Import a file… takes one file (drag in several); a pinned "Files" ribbon category has to be pinned again.

Left for 41.13 and 41.14, which it needs: dragging an image or table file onto the canvas.

To check by hand: how the pane, icons and thumbnails look; dragging inside the pane and from Windows; the import progress window.

41.9: Edit in another program and Export from the Files pane. The copy is in `%TEMP%\ObjectWorld\Edits\<id>\`, looked at every second, and a
save is taken once the copy has stayed the same for a second. Programs, scripts and shortcuts are refused (one list, `ExternalEdits.Refused`).
Only `Program` turns it on, so no test window can start a program. 26 new tests, all with a fake launcher.

Choices: "imported" is every world that wasn't made here or from a sample, so a duplicate asks too; closing the world with changes on both
sides keeps both, the other program's as "name (edited)"; when the last save can't be stored its copy is kept for good and a message says
where; Export asks once for all files that are already there, not one by one.

To check by hand: opening a file in a real program (never done here), and that a program that saves by replacing the file works.

41.10: the File browser control (`filebrowser`, `FileBrowserObject`): `folder`, `view`, `allowEdit`, `fileTypes`, `selected`, and the
events SelectionChanged and FileOpened. It uses the pane's view model and view. A help page for it. Every test passes: 2,467 in the full
run, where one ribbon test that lists the Data views group failed; it was corrected and its class run again. Locked restore passes.

Choices: `allowEdit` is off by default, and then files open read-only too; a folder that isn't there shows a message, never the folders
above it; `selected` isn't saved. In an app the control shows the app's own files until 41.12.

To check by hand: how the control looks on a desktop, in a window and docked.

41.11: the `Files` global (workspace and behaviors), `FilesChanged` on the world, and `{file:/path}` bindings. A help page.

Choices: a chain of handlers that keep writing files is stopped by the existing limit of 8 behavior-triggered steps, not a new one of 20
rounds: the same rule as every other event. `WriteText` keeps the encoding of a file that is there. `Move` and `Copy` never replace. A path
with a `}` can't be used in a binding. Completion of paths comes with 41.16, whose task names it.

41.12: `filesAccess` on the App object (full, read, none; full by default, also for apps saved before), enforced in `WorldFileAccess`, the
object an instance is given; it covers the API, bindings, events, the File browser and the windows it opened, and applies to open apps at
once. `App.Files` is the app's own files. Tests cover each level, the live change, and that nothing but files crosses. Adding an app says
what it may do with the world's files. Three samples were regenerated (only the new property).

Full run: 2,481 tests, where the three sample comparisons and one new test failed; the samples were regenerated, and a file window now also
opens when the main window is hidden. Those test classes were run again and pass (183).

Left for 41.13 and 41.14: copying an App with files between worlds takes only the entries, not yet the contents from the other world's
store; objects in an app that use a file from either place (nothing uses file references yet).

To check by hand: the message when adding an app, and World files in the App's inspector.

Groups A to D of Spec 41 (41.1 to 41.12) are pushed, and GitHub's builds of f13dba9, 9ee6e1d, 279ca25 and b521a15 are green. The last full run
here: all 2,481 tests pass, and the locked restore passes. No check in the real app has been run for Spec 41 yet; that is part of 41.16.

This run stops here, for its budget. Next is group E (41.13 to 41.15), in this order: the kept original in `History/<world id>/original/`, its
restore and the converter first, with tests; then each kind of object switches to files in the same commit as its conversion, so that no commit
opens an old world without its documents. The conversion goes by what is in the world (the type's `SchemaVersion`), not by format number 6,
which worlds without converted documents already have.

## 2026-12-27, Spec 41 group E

addc63e, 41.15 first part: links between objects and files (`LinkedFileDefinition`), the kept original in `History/<id>/original/`, its restore as
"Before files", and the converter for worlds, apps, imports and old versions. That commit was tested before one small later edit to the
inspector's file choices; the full run for d37e4cb covers it.

d37e4cb, 41.13: a Document is a link to a file. Real worlds from before (five old samples, kept in `OldWorlds`) open, import, save and restore with
every property, reference, behavior and binding the same. Three samples were regenerated. Full run: all 2,511 tests pass; the locked
restore passes.

Choices: a new file is named after the object, in `/Documents`, with the object's ID; renaming the object doesn't rename the file, changing
the kind changes its extension; a copy is written as UTF-8 in a file of its own; `readOnly` is the file's own mark; the columns of a text
document stay in the object; rows that don't fit their columns are kept in the table file as "unfinished"; a missing or unreadable file
refuses writes; a Document in an app uses only the app's own files; a converted world is saved at once; an object that wouldn't come back the
same keeps its contents, with a warning; restoring "Before files" converts again; undoing a new document removes its file, not the folder.

Next: 41.14, spreadsheets as `.owsheet` files, the Image's `file`, Copy into world, and dragging files to the canvas.

288600d, 41.14 and 41.15: a Spreadsheet is a link to an `.owsheet` file; Image shows a file of the world; Copy into world; dragging pictures and
tables to the desktop. Five old samples convert with every value the same, an old spreadsheet waits for a missing extension, and every
sample imports with its files. Two samples were regenerated. Full run: all 2,522 tests pass; then 23 more conversion and sample cases were
added to one test class, which was run by itself and passes. The locked restore passes.

Choices: Image's property is `worldFile`, because `file` was already its reference to a File object; the order is worldFile, file, path. Copy
into world puts the picture in `/Images` and leaves `path` as it was. Only pictures and `.owtable` files can be dropped on the desktop, others are
named in the status line. An `.xlsx` offers Import, which makes an `.owsheet` beside it.

Found on the way, older than this spec: when a spreadsheet edit couldn't be saved, the message went away at once. It now stays until a save works.

Seen once, not explained: `ChoiceSourceTests.Dropdown_KeepsItsSelection…` failed in one full run while Avalonia's headless platform was starting
("a different thread owns it", in the test framework's own set-up). It passed in the four runs after that. If a build fails with that, start here.

To check by hand: the spreadsheet window opened from the Files pane, dragging from the Files pane to the desktop, and Copy into world.

Spec 41 group E pushed at e5daa23, build not confirmed yet.

Spec 41 group E build green (e5daa23).

da0046a, 41.16: `samples/files.oworld.json` (also in the Samples menu), a help page for the Files pane, completion of paths in `Files` calls and in
`{file:}` bindings, and `scripts/uia-check-world-files.ps1`, which passed all its checks in the real app with scratch folders under %TEMP%.
Full run: 2,551 tests pass and one help test failed (a new page had the wrong heading path); it was corrected and the help tests run again
and pass. The locked restore passes.

Choice: the Files pane got a button with the same actions as a right-click, for touch and for people without a mouse; the walk uses it.

To check by hand for Spec 41: the look of the Files pane, file windows and the File browser; dragging between Windows, the pane and the desktop;
editing in a real other program; a big import with Cancel; and opening a copy of a real older world, then "Before files".

Spec 41 pushed at fe824fa, build not confirmed yet.

Spec 41 build green (`fe824fa`). Next: Spec 44, group A.

## 2026-12-27: Spec 44, group A (the shared layer)

**44.1** `SqlReadOnlyCheck` (tokenizer and rules per dialect, `SqlTextRules`) runs before every read-only query, before a connection is opened.
`allowProcedures` on connections; a transaction that ended by itself is an error. All 24 test runs passed (2,636 tests, and the regenerated orders sample).
Choices: a dialect's defaults are the strict ones. Without required semicolons (SQL Server) words such as `COMMIT` and `EXEC` are refused anywhere, so an
unquoted column with such a name needs quotes. Also refused: `OPENQUERY`, `OPENROWSET` and `OPENDATASOURCE` (they send text the check can't read), `NEXT VALUE FOR` (it isn't rolled back),
`EXEC ('text')` even with `allowProcedures`, `SELECT … FOR UPDATE`, `SET` of anything but a @variable (so `SET NOCOUNT ON` too), and text that a server setting could read in two ways.
**For the release notes:** read-only connections no longer call procedures unless `allowProcedures` is on, and a write is now refused instead of rolled back.
By hand (needs servers): `ReadOnly_WritesNeverPersist` in the SQL integration tests, for both databases.

**44.2** `SqlCatalog` and the dialects' catalog queries (columns with length, precision, nullable, computed; keys; indexes; foreign keys; notes). The SQL schema panel shows keys
and links under each table. Choices: an index on an expression is left out; a unique index over some rows counts as not unique. SQL Server hides what a login may not see without
saying so, so only PostgreSQL can count what is left out. By hand (needs servers): the catalog queries of both databases, and the look of the panel.

**44.3** `SqlSelect` (query builder), `SqlExactValue` (keys as the driver gave them, and typed text turned into the column's type) and `SelectAsync` (read-only, limited, 5 seconds for locks, 4 at once).
Choices: numbers of more than 28 digits travel as text; types the PostgreSQL driver can't type (enums, json, money) are compared as text, so without their index.
**44.4** `SqlDialectConformance`: SQLite passes it on every build; both servers run the same class in the integration tests, which skip without one. Help page "Adding another database". SDK 1.12.
By hand (needs servers): `SqlServerConformanceTests` and `PostgresConformanceTests`; set `OBJECTWORLD_TEST_MSSQL` / `OBJECTWORLD_TEST_POSTGRES` or start Docker.

Spec 44 group A pushed at f353a0f, build not confirmed yet.

Spec 44 group A build green (`f353a0f`). Next: group B, 44.5 (the data map).

## 2026-12-27: Spec 44, group B (the data map)

**44.5** (5888087) `DataMap` (`.owdatamap`, JSON) and `MappedDatabase`, which lays it over a database. Choices: foreign keys between tables of the map are used without being
stored, and come into the file when they are named or followed by a section; a table that isn't there under its schema is looked for by name, and used with a note when there is just one, so
that one map fits both databases; a file with anything unknown in it is refused rather than losing it at the next save.
**44.6** (f3c4322) The editor, `IFileContext.World` (SDK 1.13) and a help page. Choices: an accepted suggestion keeps the origin "suggested, accepted"; taking a foreign key out of a map is remembered like
a dismissed suggestion; sections are named, ordered and removed here, and made in the Record explorer (44.9). Built queries are refused in a world that isn't trusted.
Full run: 2,736 tests pass, 57 skip (servers); the locked restore passes. By hand: the look of the editor.

Spec 44 group B pushed at f3c4322, build not confirmed yet.

Spec 44 group B build green (`f3c4322`).

## 2026-12-27: Spec 44, group C (investigating)

**44.7 to 44.11** (c415de8, one commit, since the control needs them together) `RecordQueries`, `RecordSnapshot`, `RecordExplorerRuntime` and its view, help and tests against the
made-up shop, with and without foreign keys. Full run: 2,766 tests pass, 57 skip (servers); the locked restore passes.
Choices: nothing is read until **Read the map** is pressed; besides the map's sections there is one for every other link; a section starts from the record's key and joins its first step, so the
conditions of links are the database's to judge; at most 1,000 rows a section; a count is only asked when there are more, with 5 seconds; comparing by key reads every section again; Show SQL
writes the values into the text, for people only; a query object made here has empty parameters, because keys aren't written into the world; events leave out whatever a database's message quotes.
By hand: the look of the explorer; both real databases, with Cancel on the server; the literals of Show SQL pasted into each database's own tool.

Spec 44 group C pushed at c415de8, build not confirmed yet.

Spec 44 group C build green (`c415de8`). Next: group D, 44.12 (New data page).

## 2026-12-27: Spec 44, group D (pages)

**44.12 to 44.14** (743cfa6) New data page (File menu, World group of the ribbon, schema panel), `sqltools.rows`, `sqltools.table`, `sqltools.connectionbar`, `environment` and `environmentColor`, SDK 1.14
(`IToolContext.BeginUserEdit`, `MenuCommandDefinition.IsWorldCommand`). Full run: 2,784 tests pass, 57 skip (servers); the locked restore passes.
Deviations and choices: the grids of a page read from **Record rows** objects, not from query objects with bound parameters, because a bound `parameters` value is saved with the world and keys never may be (§6);
for the same reason the input boxes are the ones of the Record explorer and the Table view, not text boxes. On the desktop a page is a panel, so it can be moved and removed as one. A page's connection bar switches everything
in its container and the sources shown there, and offers only connections that all of them can use. An app gets the one connection chosen. A new map takes the tables up to two links away, 40 at most.
A table with no key has one page. Production asks once for loadAll, and at each search without an index.
By hand: the look of the window, the pages, the bar and its colours; paging and filters on both real databases.

Spec 44 group D pushed at d034744, build not confirmed yet.

Spec 44 group D build green (`d034744`).

## 2026-12-27: Spec 44, group E (finish)

**44.15** (269fc5e) `samples/data-page.oworld.json` and `samples/data-page.sql` (one script for both databases), in the Samples menu when the extensions are loaded; Export asks when a world names tables;
`docs/release-notes.md`; tests: no row value in the saved world, its files or the log after a session, the shared code names no database, the sample's script and map fit each other (run in SQLite).
Full run: 2,791 tests pass, 57 skip (servers); the locked restore passes. One run hung in the shell after every test host had ended; that project (Observability) was run again by itself and passed.
UI Automation walk of the real app without a server: File → New data page… says there is no connection; the sample opens with its environment in sight; the window offers its connections. Not walked: the map editor and
the window's preview, which needs a catalog (both are covered by headless tests).
Choices: the third, made-up dialect of the checks is the tests' SQLite one, which nothing shared knows; completion knows the new objects and their members, but not a map's starting points, since completion sees no files.
By hand, for all of Spec 44: both real servers (`ReadOnly_WritesNeverPersist`, `SqlServerConformanceTests`, `PostgresConformanceTests`), the sample on both, Cancel on the server, Show SQL pasted into each tool,
a large real schema, speed, locks, and the look of the schema panel, map editor, explorer, New data page window, Table view and Connection bar.

Spec 44 pushed at b1ffa44, build not confirmed yet. Next: Spec 42, 42.1.

## 2026-12-27: Spec 42

**42.1** (2d11368) `IMountSource`, `FolderMountSource`, `MountPath`, `MountRules` in Core. Full run: 2,826 tests pass, 57 skip (servers). Choices: a file type that isn't wanted doesn't open either; files that a cloud drive
keeps as links are skipped like other links; a mounted folder may itself be reached over a link, since the user chose it; searching looks at names of files, not folders. Not tested: a dead network drive, and a swap for a link
between the check and the opening (the code asks the open file for its place). Next: 42.2, personal mounts in the Files pane.

**Spec 44 build green** (`b1ffa44`, run 52220123578). Spec 44 is done.

**42.2** (6501640) *On this computer* in the Files pane: add, browse, search, open, copy into world by menu or drag, rename, remove, show in Windows Explorer. 2,832 tests pass, 57 skip. Checked in the real app with UI
Automation: a mount of ObjectWorld's own folder is refused, a made-up one is listed, copied from and opened. Choices: the list is in the settings file; it is a folded section under the world's files, so that files can be
dragged up; a viewer gets a copy read in the background, at most 64 MB; problems are said in dialogs, not in the world's log; the rules are checked again each time a folder is shown; no thumbnails or sorting by column.
By hand: dragging to the list, the canvas and the inspector; Show in Windows Explorer; a slow network drive; how it looks. Next: 42.3, declared mounts.

**42.3** (aa63843, first part one commit earlier) Declared mounts: the `mounts` property of World and App, *Edit…* in the inspector, **Mounts** in the Files pane and the File browser, Choose folder… and Forget the folder,
`mounts.json` in the data folder, `--mount`. 2,839 tests pass, 57 skip. Checked in the real app with UI Automation: declared in the dialog, browsed with `--mount`; the real path is in no file of the library and
`--mount` saved nothing. Choices and deviations:
- The folder is chosen under **Mounts** in the Files pane, not in the settings dialog itself (§4 says "in the same settings"). An app's folder is chosen while the app is edited, or in its File browser.
- `--mount` goes for the own mounts of every world opened in that run, not for apps.
- An app added to another world asks again. A mount that is renamed asks again; the old choice stays in `mounts.json` until the world is deleted for good.
- The samples were regenerated: each world and app now has an empty `mounts`.
- `required` is saved and edited, but does nothing until 42.4.

By hand: Choose folder… with the real folder dialog, Mounts in a running app's File browser, dragging from Mounts, and how both sections look.

**Stopped here:** the budget of this run doesn't cover 42.4. Nothing of Spec 42 is pushed yet (the spec's first push is after 42.4); master is ahead of origin with green tests.
Next: 42.4, required mounts. For that run: every way in (Open, Recent, startup, `--run`, safe mode, samples, import, restore) has to ask before the world is loaded into the window, so look for the one place in
`DocumentViewModel` they share; `DeclaredMountsViewModel.ChooseFolderAsync` has the text and the checks for one folder; `MountChoices.Find` says what is set; `AppHost` launches apps, by click and by `Launch()`.

**42.4** (9119a7e) Required mounts. One gate (`MayShowAsync` in `DocumentViewModel`) before Open, Recent, startup, `--run`, import, samples, Duplicate, restoring a version and Reload; `RequiredMountsDialog`; apps by click,
by script, in the app editor (F5) and when restarted after an edit. 2,853 tests pass, 57 skip (servers); the locked restore passes. `scripts/uia-check-mounts.ps1` (new, to be extended in 42.8) passes in the real app.
Choices and deviations:
- Folders are looked at in the background for up to 3 seconds before the dialog shows, so a slow drive that is there usually asks nothing.
- Cancel at startup shows the library; closing that without opening a world leaves a new, empty one. It doesn't go on to the next recent world.
- Deleting the open world goes on to the most recent world that requires no mounts, so that deleting never asks.
- Cancelling an import keeps the world in the library, as the spec says, but a state file beside it isn't offered then: File → Import state… does it later.
- A folder chosen in the dialog is remembered even when the user then cancels.
- The mounts property is edited only with *Edit…* now, so that a mount that becomes required always asks. A script can still declare one; then the next opening asks.
- The *World* inside an app no longer shows `mounts` in the app editor, because it did nothing there: an app's mounts are on its App object.
- 42.3 said *Forget the folder* works for any mount; for a required one the world just asks the next time.
By hand: the real folder dialog from *Choose folder…*, an unplugged drive with Try again, a dead network drive at startup, and the look of the dialog.

Spec 42 up to 42.4 pushed at 9119a7e, build not confirmed yet.

Spec 42 up to 42.4: build green (9119a7e).

**42.5** (655d865) The `Mounts` global for worlds and apps: list, search, pick, `Changed`, references and `TryResolve`. 2,867 tests pass, 57 skip (servers).
Choices:
- A reference is tied to the declaring App object or world ID by a check, not a secret. A duplicated or re-imported world's own references stop resolving (quietly); an app's keep working through its own choice of folder.
- Every persisted property refuses a reference, also in running app instances and Variables. A saved world that already has one still opens.
- `Mounts` works only in trusted worlds, and an undeclared name is an error.
- `IsAvailable` and `TryResolve` wait at most 10 seconds for a drive. `TryReadText` and `TryReadBytes` read up to 2 MB unless told otherwise.
- `Changed` handlers run on the script queue, and a behavior's new run replaces those of its earlier runs.
- A folder that went is looked for every 3 seconds, also in the Files pane; the rules are asked again at most once a second.
By hand: the look of the pick dialog, `PickAsync` in the real app (only tested headless), and an unplugged drive.

Next: 42.6, test mounts.

**42.6** (78ca148) Test mounts: Missing, Empty, Scrambled and Vanishing, for the world or the app being edited. 2,882 tests pass, 57 skip (servers).
Choices and deviations:
- It is in the View menu, under *Run mode*: there is no Run menu.
- The world is saved first, then a copy with the same ID runs. When the test ends, the world is shown as it was, with its undo history; its scripts start again, as after Reload.
- Scrambled keeps the shape of the folder tree and the file extensions, and gives every file and folder a made-up name that stays the same during a test. The order changes within each page of 500.
- Without a folder, Scrambled and Vanishing use made-up text files, which get the mount's file types. A folder that is chosen but gone stays unavailable.
- The count has errors of scripts and failing bindings, of the world shown and of apps started from it. The bar's link shows the messages of this test.
- No folder is asked for during a test, also for required mounts. ⟳ starts the test again.
- In the app editor `App.Store` normally isn't available; in a test it is, in memory.
- Requests, secrets and other extensions work for real during a test; the help says so.
By hand: the look of the bar.

Next: 42.7, the "depends on this computer" note.

**42.7** (90456f7) The "Depends on this computer" note under a path in the inspector, and a list of such objects and of the declared mounts before an export. 2,884 tests pass, 57 skip (servers).
Choices:
- It goes for every property with a path hint: the Files extension's File and Folder, an Image's path, and also the picture paths of windows and apps. An Image that shows a file of the world has no note.
- Export asks once, together with the question about table names (Spec 44 §6), and only when there is something to say. Exporting from the library and from the app library say it too.
By hand: the look of the note and of the question.

Next: 42.8, the sample, completion of `Mounts["…"]`, the UI Automation walk and the remaining checks of §9.

**42.8** (8c6a332) `samples/mounts.oworld.json` ("Pictures of yours", also under Samples), completion in `Mounts["…"]`, help, and the walk `scripts/uia-check-mounts.ps1`, extended with browsing and Test mounts:
all 22 checks pass in the real app. A test uses a mount in every way and finds its place in no file but `mounts.json`. 2,888 tests pass, 57 skip (servers); the locked restore passes.
Choice: a favourite picture is kept in `App.Store` of the world, so that the sample shows saved references.
By hand for Spec 42: the look of the dialogs, the bar and the notes; the real folder dialog; `PickAsync` in the real app; an unplugged drive and a dead network drive; dragging from Mounts.

Spec 42 is complete.

Spec 42 pushed at 38b39ad, build not confirmed yet.

Spec 42 build green (38b39ad).

**43.1 and 43.2** (fa4759c) The Music extension with its audio file types, and decoders for all formats of §2. 2,912 tests pass, 57 skip (servers); the locked restore passes.
Packages: NAudio.Core and NAudio.Wasapi 2.4.0, NLayer 1.16.0, NVorbis 0.10.5, Concentus.OggFile 1.0.7 (MIT), Concentus 2.2.3 (BSD-3-Clause); OggVorbisEncoder 1.2.2 (MIT) for the tests only.
Choices and deviations:
- FLAC, AAC, ALAC and WMA are decoded by Windows: no managed FLAC decoder qualified. A WAV with anything but plain samples goes to Windows too.
- Windows' own MP4 reader crashed the whole process on some damaged m4a files. `Mp4Check` now refuses files whose structure doesn't add up before Windows sees them. About 39,000 damaged files gave no more crashes, but it is a guard, not a proof. It may also refuse unusual but valid files, and refuses fragmented MP4.
- Windows sometimes waits forever on a damaged file: after 10 seconds the file counts as damaged. The waiting thread can't be stopped and stays behind.
- Windows starts a FLAC file over wherever it is asked to go, so the part before the place is read away (300 seconds took about 0.2 s).
- NVorbis never came back from a seek to the very end, and Concentus.OggFile seeks by page; both are worked around.
- The tones of mp3, m4a and wma were made for this project with Windows' encoders; the other formats are generated in the tests.
By hand: real files of every format, mono Ogg Vorbis (the test encoder's mono isn't readable), FLAC and m4a of other encoders, ALAC (no test).

Next: 43.3, the playlist.

**43.3** (bc8609b) `Playlist` with `Track`, `ToText` and `Parse`, and the `m3u8` file type with a list editor. 2,921 tests pass, 57 skip (servers); the locked restore passes.
Choices:
- SDK 1.15: `IFileItem` (Core), which `WorldFile` and `MountItem` are, and `WorldRuntime.FindFile`, which finds one again by its reference. An extension couldn't take either before. It finds nothing outside this world or app; a mounted item only in a trusted world.
- Title and artist are kept in `#EXTINF` and `#EXTART` lines. A mounted track has a line of its own that marks it, and it counts only in `Playlist.Parse`, not in a playlist file.
- Paths in a playlist file must be whole paths of the world (`/Music/song.mp3`). Relative ones, as other programs write them, are shown as unusable.
- `Playlist.FromFolder` also takes a folder of a mount. `ToFileText` is `ToText` for a file of the world: it refuses mounted tracks.
By hand: the look of the list editor.

Next: 43.4, the playback engine with a fake output.

**43.4** (3c90e7d) The playback engine (`MusicEngine`) and the output through Windows (`WindowsOutput`, WASAPI). 2,933 tests pass, 57 skip (servers).
Choices:
- A sound device that is missing or fails is a pause with a message, never a failed track. When the default device changes, or the device is lost, it goes on once on the default one; if that fails before anything is heard, it pauses.
- A failed track is skipped until its playlist is loaded again, it is played by hand, or Play starts from a stop.
- Next plays, also from a pause. With *repeat one*, Next still goes on to the next track, and after the last one to the first.
- Volume is applied to the samples, so it never touches the volume of Windows or of ObjectWorld as a whole.
`WindowsOutput` itself has no test: it needs a sound device. By hand: real sound, unplugging headphones, changing the default device.

Next: 43.5, the Player control and its script handle.

**43.5** (cd376dd) The Music player control (`music.player`), its script handle `MusicPlayerObject`, and `PlayerRuntime`.
Choices:
- Volume goes from 0 to 100, and positions are in seconds. `muted` and `showControls` are additions; `muted` isn't saved.
- A script's `Play` throws in design mode, in safe mode and in a world that isn't trusted. Before the control exists it waits for it, so the start script of a trusted world can start music.
- Going to design mode, closing the control and safe mode pause it.
- The user's volume, shuffle and repeat are saved with the world, but aren't undo steps.

**43.6** (974bb0f) Audio files open in one player window, from the world's files and from any mount. SDK 1.16: `AddFileSetView`, for views that take several files.
Choices:
- The window plays at once, because the user opened the files. A folder means the audio files directly in it.
- It closes with the world or app its files are from, and stays for the user's own folders. A file that was moved while it is listed counts as gone.

**43.7** (9d7b4c5) `samples/music.oworld.json` ("Music" under Samples), its tests, help, and the walk `scripts/uia-check-music.ps1`. 2,957 tests pass, 57 skip (servers); the locked restore passes.
Choices:
- The sample's app runs once at a time, because what a search found is kept in `App.Store`: a saved property refuses references into a mount. It lists at most 500 songs.
- Saved playlists can be added and replaced, not removed.
Fixed on the way: tracks that were added to a new player before any `Load` never played.
Checked in the real app, at volume 0 with generated tones: the app asks for its folder, search, add, play, pause, next, save, stop, and closing while it plays. That also ran `WindowsOutput` on a real device for the first time, with silence.
By hand: real sound in every format, seeking, unplugging headphones or a drive while playing, changing the default device, long playlists; the look of the player, its compact form and the player window, which only headless tests have opened.

Next: push, and wait for the build.

Spec 43 pushed at e5ad770, build not confirmed yet.

Spec 43 build green (e5ad770). Specs 41, 44, 42 and 43 are done; `docs/SPECS-DONE.md` written.
