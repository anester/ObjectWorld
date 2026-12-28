---
id: objectworld.postgres/overview
keywords: sql, database, postgresql, connection, query, tls, ssl, troubleshooting
order: 0
---
# PostgreSQL

Run PostgreSQL queries and show the results in grids, charts, lists and stat tiles. Two types, in the
**Connections** and **Queries** groups:

- a [PostgreSQL connection](help:objectworld.postgres/connection) holds the connection string;
- a [PostgreSQL query](help:objectworld.postgres/query) is one SQL statement with parameters.

**Permissions:** `uses: network, database`. Queries run only in trusted worlds.

## Setting up

1. Under **Tools → Secrets**, store the connection string, e.g.
   `Host=db.example.com;Database=sales;Username=reader;Password=…;SSL Mode=Require`. Prefer a login that can only read.
2. Add a **PostgreSQL connection**, pick the secret in `connectionString`, and click **Test connection**.
3. Add a **PostgreSQL query**, pick the connection, write the SQL, and click **Run**.

Connections are **read-only** by default. [Only statements that read are sent](help:objectworld.postgres/connection), in a READ ONLY transaction in which the server refuses writes too.

The **SQL tools** extension adds a schema browser and a command that tests every connection.

## Troubleshooting

- **"The remote certificate is invalid" or other SSL errors:** this computer doesn't trust the
  server's certificate. Install its CA certificate, or set `SSL Mode=Require;Trust Server
  Certificate=true` for a test server only.
- **"no pg_hba.conf entry":** the server doesn't accept connections from this computer or user. Ask
  its administrator to allow it, often with SSL required.
- **Password authentication failed:** check the user and password in the secret.
- **Timeouts:** raise `commandTimeoutSec` on the connection, or make the query cheaper.
