---
id: scripting/events
path: Scripting
keywords: event, slot, click, changed, tick, selectionchanged, data, chain
order: 40
---
# Events and slots

A type declares **slots**, the events its objects raise. A behavior is the code bound to one slot.

| Slot | Raised by |
|---|---|
| `Click` | Buttons, hyperlinks, images and stat tiles, when clicked in interact mode. |
| `Changed` | Input controls, when the **user** changes the value. `Event.Data` holds the new value. |
| `SelectionChanged` | Lists and tabs, when the user picks a row or page. |
| `FileOpened` | File browsers, when the user opens a file. |
| `FilesChanged` | The world, when its [files](help:scripting/files) change. |
| `Tick` | Clocks, every `intervalMs` while running. |

Extensions add their own, such as `Completed` and `Failed` on queries and requests.

**Only the user raises Changed.** A script setting a check box's `Checked`, a dropdown's `Selected`
or a slider's `Value` doesn't fire Changed, so behaviors can't loop through each other by accident.
(A text box with `changeOn` = `keystroke` is the exception: it fires on every change.)

```csharp
// On a dropdown's Changed: show what was picked.
World.Find<LabelObject>("Choice").Text = Event.Data?.AsStringOrNull() ?? "(nothing)";
```

**Chains:** a behavior may cause other behaviors to run, e.g. by setting a keystroke text box. Each
hop increases `Event.Depth`; after 8 hops the chain is stopped with a diagnostic.
