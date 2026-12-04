# Autopilot log

Unattended runs working through Spec 2 (controls) and Spec 3 (run mode). Newest entries last.

## 2026-12-04

- Started: no log yet, clean tree, no `ObjectWorld.Desktop` running.
- Added a status table to `docs/spec-2-controls.md` to track progress.
- Note: `dotnet test` reports 24 skipped tests. They are the existing SQL and Redis integration
  tests, which skip unless the k3s test databases are up; they were skipped before this work too.
- **Check box** (Spec 2 §3): `checkbox` type with `text`, `checked`, `style = checkbox | switch`,
  `CheckBoxObject` handle, `CheckBoxView`, `PropertyDefinition.OneOf`, automation names, tests.
  Commit: see below.
