# Release notes

What changes for existing worlds. New features are in the [README](../README.md).

## Unreleased

- **Procedures on read-only connections (Spec 44.1).** A SQL connection with `readOnly` on no longer runs
  statements that call a procedure, because a procedure can commit by itself. A query that did gets a message
  that says so. Turn on the connection's `allowProcedures` for procedures you trust, or use a login that can
  only read. Text with `COMMIT` or other transaction control, `SELECT … INTO` and writing statements inside
  `WITH` are refused too.
- **Export world** asks first when a world has a data map or SQL queries: they contain table and column names.
