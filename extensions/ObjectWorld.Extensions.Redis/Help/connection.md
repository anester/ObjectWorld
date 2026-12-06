---
id: objectworld.redis/connection
types: redis.connection
keywords: redis, connection, configuration, database, readonly
order: 10
---
# Redis connection

- `configuration`: the name of the secret with the StackExchange.Redis configuration string.
- `database`: 0 to 15.
- `readOnly`: only send read commands (the default).
- `serverVersion` (not saved): reported by the last **Test connection**.

```csharp
var redis = World.Find<RedisConnectionObject>("Cache");
var name = await redis.GetAsync("user:42:name");
World.Find<LabelObject>("User").Text = name ?? "(not set)";
```
