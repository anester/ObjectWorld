---
id: objectworld.mssql/overview
keywords: sql, database, sql server, connection, query, tls, ssl, troubleshooting
order: 0
---
# SQL Server

Run SQL Server queries and show the results in grids, charts, lists and stat tiles. Two types, in the
**Connections** and **Queries** groups:

- a [SQL Server connection](help:objectworld.mssql/connection) holds the connection string;
- a [SQL Server query](help:objectworld.mssql/query) is one SQL statement with parameters.

**Permissions:** `uses: network, database`. Queries run only in trusted worlds.

## Setting up

1. Under **Tools → Secrets**, store the connection string, e.g.
   `Server=db.example.com;Database=Sales;User Id=reader;Password=…;Encrypt=True`. Prefer a login that can only read.
2. Add a **SQL Server connection**, pick the secret in `connectionString`, and click **Test connection**.
3. Add a **SQL Server query**, pick the connection, write the SQL, and click **Run**.

Connections are **read-only** by default: [only statements that read are sent](help:objectworld.mssql/connection),
in a transaction that is always rolled back. Calling procedures needs `allowProcedures` on the
connection (new: before, a read-only connection called them). For real safety, use a login that can only read.

The **SQL tools** extension adds a schema browser and a command that tests every connection.

## Troubleshooting

- **"The certificate chain was issued by an authority that is not trusted":** this computer doesn't
  trust the server's TLS certificate. Install the server's CA certificate, or, for a test server
  only, add `TrustServerCertificate=True` to the connection string.
- **"A connection was successfully established… but then an error occurred":** usually a TLS version
  mismatch with an old server. Update the server, or try `Encrypt=False` on a trusted network.
- **Login failed:** check the user and password in the secret, and whether the server allows SQL
  logins (not only Windows accounts).
- **Timeouts:** raise `commandTimeoutSec` on the connection, or make the query cheaper.
