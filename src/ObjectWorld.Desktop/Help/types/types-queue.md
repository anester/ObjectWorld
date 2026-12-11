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

## Standard queues

A message on a standard queue goes to one subscriber, oldest first; several subscribers take turns.
It waits while nobody is subscribed and is removed when a handler finishes without an error. After 3
failures it moves to the queue's Failed list. If the world or app closes while handling it, it goes
back to the queue. At most 10,000 messages wait; past that `Publish` throws. Messages are kept in a
file outside the world, so they survive closing it (`--data <folder>` chooses where).

## App storage

`App.Store` keeps named values that survive closing the app and the world. There is one store per app,
shared by its instances; the world's scripts have one of their own. Deleting the app deletes its store.

```csharp
App.Store["visits"] = App.Store.Get("visits", 0L) + 1;
App.Store.Set("last", new { when = "today", tags = new[] { "a", "b" } });
Print(App.Store["last"]["when"]);
```

Values are text, numbers, true/false, lists and records, at most 1 MB per store. `Has(key)`, `Remove(key)`
and `Keys` are there too.

## Streams

A stream keeps a window of messages, by count (`keepCount`, default 1,000) and age (`keepDays`, default 7).
Reading doesn't remove anything, and each message has an `Offset` that only goes up. Say where to start,
and save how far you got in the [app's store](help:types/queue):

```csharp
var next = App.Store.Get("prices.next", 0L);
Bus.Subscribe("prices", next, message =>
{
    Print(message.Data);
    App.Store["prices.next"] = message.Offset + 1;
});
```

`StreamOffset.Start` replays the whole window and `StreamOffset.New` takes only new messages (the default
without an offset). An offset older than the window starts at the oldest message kept.

## Limits and safety

- A message is at most 64 KB, and a standard queue holds at most 10,000 waiting messages.
- Messages that trigger each other count toward a chain limit of 8 hops, so two apps can't ping-pong
  forever; the send that would pass it throws.
- Untrusted worlds and safe mode send and receive nothing. Stored messages simply wait.
- Deleting a Queue object deletes its stored messages. The **Bus** tab in the developer tools shows
  queues, who sends and receives, the Failed list (Retry, Delete) and lets you send a test message or Purge.
- Open **File → Open sample world → Message bus** for a standard queue drained by an app.
