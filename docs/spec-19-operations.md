# Spec 19: Operations (changing things)

**Status:** draft 2026-12-13. Not agreed. Depends on Specs 17 and 18.
**Idea:** do the everyday changes from the dashboard instead of a terminal, with the change shown
before it happens.

| Task | State |
|---|---|
| 19.1 Writable clusters and confirmations | Not started |
| 19.2 Secret form | Not started |
| 19.3 Apply YAML with a preview | Not started |
| 19.4 Restart, scale, delete | Not started |
| 19.5 Script runner | Not started |
| 19.6 Activity log, sample, help | Not started |

## 1. Rules for every change

- The Cluster is **read-only** until its `readOnly` is turned off.
- Each change asks for confirmation, naming the cluster, namespace and object.
- Each is recorded in an activity log: when, what, where, and whether it worked. Never secret values.

## 2. Secret form

Pick the cluster and namespace, name the secret, add keys and type or paste values into masked
boxes. Values can also come from ObjectWorld's secret store. Nothing typed is saved in the world or
logged. Shows which keys will be added, changed or removed.

## 3. Apply YAML

Pick a file or folder, see the differences against the cluster (a server-side dry run), then apply.
If Argo CD manages an object, warn that it may undo the change.

## 4. Restart, scale, delete

From a row's menu in Resources.

## 5. Script runner

Point it at a folder of PowerShell or bash scripts. It lists them, makes fields from their
parameters, runs one and streams its output into a log viewer. Scripts run with your full
permissions, so it only works in a trusted world, and it shows the full command before running.

## 6. Questions

- Should some clusters (e.g. production) ask you to type their name to confirm?
- Is bash needed, or only PowerShell to start with?
