# PhoenixLmdb.Sql

A SQL front end for [PhoenixLmdb](https://github.com/phoenixmldb/phoenixlmdb), a managed C# ordered key-value
storage engine. The repository has two parts:

- **`PhoenixLmdb.Sql`**: a lexer, syntax tree and recursive-descent parser for a SQL subset. It has no dependency
  on the engine.
- **`PhoenixLmdb.Sql.Execution`**: `SqlDatabase`, which runs those statements against a PhoenixLmdb engine.

This is an embedded, single-process SQL layer covering a subset of SQL. It is not a replacement for a full SQL
database. See [Limitations](#limitations).

## Supported SQL

- `SELECT` with a select list (including `*` and `t.*`), aliases (`AS` optional), `FROM` with a table alias,
  `WHERE`, `ORDER BY ... ASC|DESC` (which may name a select-list alias), `LIMIT`, `OFFSET`, and `SELECT` without `FROM`
- `INSERT INTO t [(cols)] VALUES (...), (...)`
- `UPDATE t SET c = expr, ... [WHERE ...]`
- `DELETE FROM t [WHERE ...]`
- `CREATE TABLE t (col type [PRIMARY KEY], ...)` and `DROP TABLE t`
- Expressions: `+ - * / %`, unary `-`, `= <> != < <= > >=`, `AND OR NOT`, `IS [NOT] NULL`, `[NOT] IN (...)`,
  `[NOT] LIKE`, `[NOT] BETWEEN ... AND ...`, parentheses, `COUNT(*)` and `COUNT(expr)`, and `?` parameters
- Literals: integers, reals, `'strings'` (with `''`), `NULL`, `TRUE`, `FALSE`
- Identifiers: bare, or `"double quoted"` (which may use reserved words or spaces). Names are case-insensitive,
  including quoted ones.
- Comments: `-- line` and `/* block */`

Keywords cannot be used as bare identifiers. Quote them instead.

## Usage: parsing

```csharp
using PhoenixLmdb.Sql;

Statement statement = SqlParser.Parse("SELECT name FROM people WHERE age >= ? ORDER BY name LIMIT 10");

if (statement is SelectStatement select)
{
    // select.Items, select.From, select.Where, select.OrderBy, select.Limit, ...
}
```

Syntax errors throw `SqlParseException`. Its `Position` is the zero-based offset of the offending text. The parser
checks syntax only: unknown tables, columns, types and arity are checked at execution time.

## Usage: execution

`SqlDatabase` runs statements against a PhoenixLmdb engine. Each table is its own engine database, keyed by its
primary key, or by an internal row id when it has none. A catalog database holds the schemas.

```csharp
using PhoenixLmdb.Engine;
using PhoenixLmdb.Sql.Execution;

using var engine = ManagedKvEngine.Open("app.plmdb");
var db = new SqlDatabase(engine);

db.Execute("CREATE TABLE people (id INTEGER PRIMARY KEY, name TEXT, age INTEGER)");
db.Execute("INSERT INTO people VALUES (?, ?, ?)", 1L, "Ada", 36L);
SqlResult result = db.Execute("SELECT name FROM people WHERE age > ? ORDER BY name", 30L);
```

`SqlResult` has `Columns`, `Rows` (each an `object?[]`) and `RowsAffected`.

### Types and keys

- Types: `INTEGER`, `INT`, `BIGINT`, `SMALLINT` (stored as 64-bit integers); `REAL`, `DOUBLE`, `FLOAT`;
  `TEXT`, `VARCHAR`, `STRING`; `BOOLEAN`, `BOOL`. An integer value widens into a `REAL` column.
- A table has at most one primary key column. A primary key cannot be NULL, NaN or empty text, duplicates are
  rejected, and the encoded key must fit the engine's key limit.
- Keys are encoded so that the engine's byte order matches the SQL order: signed integers have the sign bit flipped
  and are written big-endian, reals use the IEEE sign-flip trick (with `-0.0` stored as `0.0`), text is UTF-8,
  booleans are one byte. A table without a primary key uses an 8-byte big-endian row id, so rows come back in
  insertion order.

### Behaviour

- Each statement runs in one engine transaction. A failed statement changes nothing.
- Statements are serialized within one `SqlDatabase` instance. Two instances over the same engine must not write to
  the same tables concurrently.
- Unknown columns, functions and parameters are reported before any row is read, so the error also appears on an
  empty table.
- NULL comparisons use three-valued logic.
- Integer overflow raises an `SqlExecutionException` ("Integer overflow"). `-9223372036854775808` is rejected as a
  literal, because the minus sign is parsed as a unary operator.
- `DROP TABLE` deletes the table's rows and its schema. The engine cannot delete a database, so the empty data
  database stays in the file.

## Limitations

- No joins, `GROUP BY`/`HAVING`, `DISTINCT`, subqueries, `CASE`, or multiple statements per call.
- Only one aggregate function (`COUNT`), and no multi-column primary keys or secondary indexes.
- Queries materialize their rows in memory before filtering and sorting. There is no streaming cursor.
- An `UPDATE` that changes a primary key to a value held by a later row in the same statement can report a false
  duplicate-key error, because keys are checked one row at a time.

## Repository layout

```
PhoenixLmdb.Sql.slnx
src/
  PhoenixLmdb.Sql/                 lexer, tokens, AST, parser (no engine dependency)
  PhoenixLmdb.Sql.Execution/       SqlDatabase, schemas, value rules, evaluator, storage codec
tests/
  PhoenixLmdb.Sql.Tests/           lexer and parser tests (47)
  PhoenixLmdb.Sql.Execution.Tests/ end-to-end execution tests (41)
```

## Building and testing

Requirements: the .NET 10 SDK, and a checkout of [phoenixlmdb](https://github.com/phoenixmldb/phoenixlmdb) next to
this repository. The executor references the engine by a relative path:

```
<parent>/
  phoenixlmdb/          ← the engine (src/PhoenixLmdb/PhoenixLmdb.csproj)
  phoenixlmdb-sql/      ← this repository
```

If your layout differs, adjust the `ProjectReference` in
`src/PhoenixLmdb.Sql.Execution/PhoenixLmdb.Sql.Execution.csproj`.

```sh
dotnet test PhoenixLmdb.Sql.slnx
```

Build settings are in `Directory.Build.props`: nullable reference types, warnings as errors, and the latest
recommended analyzers. Package versions are managed centrally in `Directory.Packages.props`.

## License

Licensed under the [Apache License, Version 2.0](LICENSE). Copyright © Endpoint Systems.
