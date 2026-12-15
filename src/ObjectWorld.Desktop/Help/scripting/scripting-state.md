---
id: scripting/state
path: Scripting
keywords: state, database, sqlite, remember, table, key, store
order: 95
---
# World state

Each world has a small database of its own for what scripts want to remember. It is kept in the library's
`state` folder, apart from the world file, so a normal export never includes it. A world that never uses it has no file.

```csharp
State.Set("count", 5);              // this object's own key
var n = State.Get("count", 0);
State.Shared.Set("last-run", "ok"); // a world-wide space

var log = State.Table("log");
log.Insert(new { at = "now", msg = "hello" });
var rows = log.Query("where msg = @m order by at desc limit 10", new { m = "hello" });
```

- Keys are scoped to the object that wrote them. Values may be up to 1 MB; a world's state is capped at 50 MB, and past
  that writes fail with a message and nothing is deleted.
- Table and column names are plain identifiers; queries take parameters. Internal tables can't be reached.
- Only scripts of a **trusted** world can use state. Apps (which run on their own island) can't. Values that equal a stored secret are refused.
- **World → World state…** shows the size and tables and can clear everything. **Export state…** writes a
  `.oworld-state` file; **Import state…** replaces the world's state after showing its size and date.
- Duplicate copies the state; Move to trash keeps it; Delete forever removes it.
