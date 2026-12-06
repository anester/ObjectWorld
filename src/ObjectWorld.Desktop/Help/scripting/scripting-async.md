---
id: scripting/async
path: Scripting
keywords: async, await, thread, cancellation, cancellationtoken, timeout, delay, blocking
order: 50
---
# Async and cancellation

Scripts run on a background script thread, never on the UI thread. Changes to objects are passed to
the UI thread and applied in order, so the window stays responsive.

- **One at a time:** only one piece of script code runs at a time. An `await` (a query, an HTTP call,
  `Task.Delay`) lets other behaviors run meanwhile.
- **Don't block:** `Thread.Sleep`, `.Result` or a busy loop holds up every other script. Await
  instead.
- **Not transactional:** each write is applied on its own. If a script fails halfway, the changes it
  made before the failure stay.

```csharp
var status = World.Find<LabelObject>("Status");
status.Text = "Working…";
await Task.Delay(1000, CancellationToken);
status.Text = "Done";
```

## Cancellation

`CancellationToken` is signalled 5 seconds after a behavior's code starts, when the world closes, and
when you press Cancel in the workspace. Pass it to anything that accepts one, and check it in long
loops:

```csharp
for (var i = 0; i < 1000; i++)
{
    CancellationToken.ThrowIfCancellationRequested();
    await Task.Yield();
}
```

It's a request, **not a hard timeout**: code that ignores it keeps running. If such code is still
running when a world closes, the status bar suggests restarting the app.
