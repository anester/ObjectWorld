---
id: types/applauncher
types: applauncher
path: Built-in types
keywords: app, launcher, icon, launch, desktop icon
order: 23
---
# App launcher

An icon that opens an [app](help:types/app): it shows the app's icon and title. Double-click it (or
press Enter on it) in interact mode or run mode to launch a new instance. In design mode it selects,
drags and [docks](help:shell/docking) like other controls.

**Apps → + App** puts a launcher on the desktop for you. To make another, add one from
**Apps → + App launcher** and pick its `app` in the inspector. Deleting a launcher leaves the app;
an app can't be deleted while a launcher still points at it.

```csharp
var launcher = World.Find<AppLauncherObject>("App launcher");
launcher.App?.Launch();
```
