---
id: types/queue
types: queue
path: Built-in types
keywords: queue, message, bus, publish, subscribe, stream, standard, worker
order: 206
---
# Queue

A nonvisual object that names a queue of the message bus. The world and its apps talk through
queues; it is the only way a message gets out of an app. Its `queueType` says who gets a message:

| Type | Who gets a message | If nobody is subscribed |
|---|---|---|
| `standard` | one subscriber, in order | it waits |
| `message` | every current subscriber | it's gone |
| `stream` | every subscriber, from the offset it asks for | it stays for a while |

```csharp
Bus.Publish("orders", new { id = 42, customer = "Ann" });
```

```csharp
Bus.Subscribe("orders", message =>
{
    Print(message.Data["customer"]);
});
```

The data is copied: text, numbers, true/false, lists and records cross, but never an object or
handle. `message` has `Data`, `Offset`, `Time` and `Sender` (the app instance and its title; null for
the world). Subscribe from the **Started** behavior of the world or an app, which runs when it
opens. Using a queue name no Queue object has is an error that says so.
