# Spec 14: Message bus

**Status:** agreed 2026-12-11. Depends on Spec 12.
**Idea:** the world and its apps talk through named queues. It is the only way out of an app's
island.

| Task | State |
|---|---|
| 14.1 Queue objects, `Bus.Publish` and `Bus.Subscribe`, Message queues | Not started |
| 14.2 Standard queues and the durable store | Not started |
| 14.3 App storage | Not started |
| 14.4 Stream queues | Not started |
| 14.5 The Bus pane: queues, publishers and subscribers | Not started |
| 14.6 Limits, trust, safe mode, sample and help | Not started |

## 1. Queue types

| Type | Who gets a message | If nobody is subscribed | Survives closing the world |
|---|---|---|---|
| **Standard** | **one** subscriber, in FIFO order | it waits | yes |
| **Message** | **every** current subscriber | it's gone | no |
| **Stream** | every subscriber, from the offset it asks for | it stays in the window | yes |

- **Standard:** for work that mustn't happen more than once. Several subscribers take turns, and
  each message goes to only one; when every subscriber should get it, use a Message queue. A message
  is removed once a handler finishes without error. After 3 failures it moves to the queue's Failed
  list. If a world or app closes while handling a message, the message goes back to the queue.
- **Stream:** keeps a window, by count (default 1,000) and age (default 7 days). Reading doesn't
  remove anything. Each message has an `Offset` that only goes up.

## 2. Creating queues

A queue is a nonvisual **Queue** object in the host world, so it's created, named and configured
like any object: `type`, and for a stream, `keepCount` and `keepDays`.

Apps use the host world's queues by name. Using a name that doesn't exist is an error that says so.

## 3. Publishing and subscribing

```csharp
Bus.Publish("orders", new { id = 42, customer = "Ann" });
```

```csharp
Bus.Subscribe("orders", message =>
{
    Print(message.Data["customer"]);
});
```

Streams say where to start, and the subscriber saves how far it got (§4):

```csharp
var next = App.Store.Get("prices.next", 0L);
Bus.Subscribe("prices", fromOffset: next, message =>
{
    …
    App.Store["prices.next"] = message.Offset + 1;
});
```

`StreamOffset.Start` replays the whole window; `StreamOffset.New` takes only new messages. The
subscriber is responsible for remembering its offset. A request older than the window starts at the
oldest message kept.

- The data is **copied** as a `WorldValue`. No handles or object references cross.
- `message` has `Data`, `Offset`, `Time` and `Sender` (instance ID and app title; null for the
  world).
- The usual place to subscribe is a new `Started` behavior on the world or app, which runs when it
  opens.
- A subscription lasts until its world or instance closes, or `Dispose()` is called on what
  `Subscribe` returned. Subscribing again from the same behavior to the same queue replaces the
  old one, so running it twice doesn't deliver twice.
- Handlers run one at a time per subscriber, on that world's script worker.

## 4. App storage

`App.Store` is a small set of named values that survives closing the app and the world.

```csharp
App.Store["prices.next"] = 120;
var next = App.Store.Get("prices.next", 0L);   // the second argument is used when nothing is saved
```

- One store per app, shared by all its instances. An app can't read another app's store or the
  world's. The world's own scripts get a store of their own the same way.
- Values are `WorldValue`s: text, numbers, true/false, lists and records. At most 1 MB per store.
- Kept in the durable store (§6), so it works in run mode and doesn't travel with a shared world or
  app.
- Deleting the App deletes its store.

## 5. The Bus pane

A pane listing every queue with its type and number of waiting messages. Selecting one shows:

- **Publishers** and **subscribers** found in the code: every behavior, in the world and in every
  app, that calls `Bus.Publish` or `Bus.Subscribe` with that name. Clicking one opens the code.
- **Live** subscribers, and when each publisher last sent.
- The recent messages, and the Failed list, with Retry and Delete.
- **Send a test message** and **Purge**.

Calls whose queue name isn't a literal string (a variable, or inside shared code that takes the name
as a parameter) are listed as "queue decided at run time". The live view still shows them.

Names used in code with no matching Queue object are flagged, with **Create queue**.

## 6. The durable store

Standard and stream messages, and app storage, are kept in a local file per world, outside the world file: saving or
sharing a world doesn't carry its messages, and run mode can use queues without writing the world.
Deleting a Queue object deletes its messages, after asking.

## 7. Limits and safety

- A message is at most 64 KB. A standard queue holds at most 10,000; past that, `Publish` throws.
- Message chains count toward the existing cascade depth limit, so two apps can't ping-pong forever.
- Untrusted worlds and safe mode send and receive nothing; durable messages wait.

## 8. Later

- Request and wait for a reply.
- Queues between worlds, or to an outside broker.
- Launch arguments.
