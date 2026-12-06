---
id: objectworld.redis/overview
keywords: redis, cache, key value, stackexchange
order: 0
---
# Redis

Read keys, hashes, lists and sets from Redis, and show them in grids and charts. Two types, in the
**Connections** and **Queries** groups:

- a [Redis connection](help:objectworld.redis/connection) holds the server and password;
- a [Redis command](help:objectworld.redis/command) runs one command, such as `HGETALL` or `SCAN`.

**Permissions:** `uses: network, database`. Commands run only in trusted worlds.

## Setting up

1. Under **Tools → Secrets**, store the StackExchange.Redis configuration, e.g.
   `myhost:6379,password=…,ssl=true`.
2. Add a **Redis connection**, pick the secret in `configuration`, and click **Test connection**.
3. Add a **Redis command**, pick the connection, and set `command` and `args`.

Connections are **read-only** by default: only read commands (GET, HGETALL, SCAN, ZRANGE, …) are
sent; others are refused before they reach the server.

## Troubleshooting

- **Timeouts or "No connection is available":** check the host and port, and add `ssl=true` for
  servers that require TLS (most cloud services do).
- **A command is refused:** with `readOnly` on, only read commands are sent. Turn it off on the
  connection to send writes.
