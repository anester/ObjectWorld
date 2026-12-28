---
id: objectworld.sqltools/new-database
keywords: extension, dialect, database, connector, SqlDialect, read-only, catalog, conformance
order: 20
---
# Adding another database

For extension authors. A connector for another database is an extension with one class that derives from
`SqlDialect` (in `ObjectWorld.Extensibility.Sql`, SDK 1.12) and a call to `SqlTypes.RegisterConnector`.
Nothing else in the application needs to know the database.

## What a dialect must provide

- `Name`, `CreateConnection` and `ServerVersionQuery`.
- `TextRules`: how the server reads SQL, for the check of read-only queries. The defaults are strict.
  Relax one only when you know the server reads the text that way: a wrong rule can let a write through.
- `SchemaQuery`, `KeysQuery` and `ForeignKeysQuery`: the catalog, one row per column. Leave a query out
  and the rest still works, with a note.
- `QuoteIdentifier`: a name in quotes, with any quote inside it doubled.
- `LimitRows` and `SampleQuery`, when the server has no `LIMIT`.

## What it may need

- `KindOf`: what a type holds, for type names the shared list doesn't know or that mean something else.
- `SelectExpression`, `ConditionExpression`, `ParameterExpression` and `SetExactValue`: for types whose
  values the driver would change. Keys must come back exactly, to the last digit.
- `BeginReadOnlyAsync` and `IsTransactionOpenAsync`: use what the server has to refuse writes itself.
- `LimitLockWaitAsync`: give up on a locked row after some seconds.

## Testing it

Derive a test class from `SqlDialectConformance` (in the repository, under
`tests/ObjectWorld.Extensibility.Sql.Tests`) and give it a database, your key types and a slow query. It
checks odd names, exact keys, the catalog, keys of several columns, limits, cancelling and read-only.
