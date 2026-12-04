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
