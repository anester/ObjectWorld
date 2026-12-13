---
id: types/alertlist
types: alertlist
path: Built-in types
keywords: alert, alerts, problem, severity, critical, warning, popup, notification, notify, confirm, alertselected
order: 166
---
# Alerts list

Lists the current alerts, the most severe first. There is one alert per key, and it stays until
whatever raised it clears it. Alerts are not saved with the world, and each running app has its own.

Scripts raise and clear them:

```csharp
Alerts.Raise(AlertSeverity.Critical, "Shop is down", "no replicas are ready", key: "shop");
Alerts.Clear("shop");
```

- Without `key`, the title is the key: raising it again updates the alert.
- A **Critical** alert shows a message in the corner and a Windows notification when it is new, also
  when ObjectWorld is minimized. There is no sound. `popup: true` or `popup: false` overrides that.

Clicking an alert (in interact mode) raises **AlertSelected**; `Event.Data` has `key`, `severity`,
`title`, `detail` and `data`, the value given to `Raise`.

## Messages and questions

```csharp
Notify("The export finished", "Orders");      // a message in the corner and a Windows notification
if (await Confirm("Restart the shop?"))       // Yes or Cancel
    Print("restarting");
```

Time spent waiting for the answer doesn't count against a behavior's time limit.

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
