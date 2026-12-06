# Autopilot log

Unattended runs working through Spec 2 (controls) and Spec 3 (run mode). Newest entries last.

## 2026-12-04

- Started: no log yet, clean tree, no `ObjectWorld.Desktop` running.
- Added a status table to `docs/spec-2-controls.md` to track progress.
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

- Specs 2 and 3's summary moved to `docs/specs-2-3-summary.md`, so the scheduled runs resume.
- New work, in order: `docs/spec-6-explorer-tree.md`, `docs/spec-7-files-extension.md`,
  `docs/spec-5-help.md`, `docs/spec-4-intellisense.md`. Each has a task table.
- Next: Spec 6, task 6.1.

