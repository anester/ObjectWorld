---
id: objectworld.redis/command
types: redis.command
keywords: redis, command, scan, hgetall, args, keys
order: 20
---
# Redis command

One command against a connection; its reply becomes a table.

- `command`: e.g. `GET`, `HGETALL`, `ZRANGE` or `SCAN` (the default).
- `args`: the arguments. For SCAN, a pattern such as `user:*`.
- `describeKeys`: for SCAN, also fetch each key's type and TTL (one extra round trip per key).
- `maxRows`, and `autoRun` / `refreshSec` to run it automatically.

```csharp
var keys = World.Find<RedisCommandObject>("User keys");
keys.Command = "SCAN";
keys.Args = ["user:*"];
var table = await keys.RunAsync(CancellationToken);
Print($"{table.RowCount} keys");
```
