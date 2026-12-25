using System.Text;
using PhoenixLmdb.Sql;

namespace PhoenixLmdb.Sql.Execution;

/// <summary>
/// SQL tables stored in a PhoenixLmdb engine. Each table is one named database; a catalog database maps
/// table names to their schemas.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Table and column names are case-insensitive. The declared spelling is kept for display.</item>
/// <item>A table with a PRIMARY KEY is keyed by that value, in its natural order. Other tables are keyed by an
/// internal row id, so rows come back in insertion order.</item>
/// <item>Each statement runs in one transaction. An error leaves no partial changes.</item>
/// <item>Statements are serialized within this instance. The engine allows one writer, so do not write to the same
/// tables through two instances at once.</item>
/// <item>DROP TABLE removes every row and the schema. The engine cannot delete a database, so the empty data
/// database stays in the file and a later CREATE TABLE of the same name reuses it.</item>
/// <item>Queries read their rows into memory before filtering and sorting.</item>
/// </list>
/// </remarks>
public sealed partial class SqlDatabase
{
    private const string CatalogName = "sql:catalog";
    private const string DataNamePrefix = "sql:table:";

    private readonly IKvEngine _engine;
    private readonly IKvDatabase _catalog;
    private readonly Lock _gate = new();

    /// <summary>Wraps an engine. The caller owns the engine and disposes it.</summary>
    public SqlDatabase(IKvEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engine = engine;
        _catalog = engine.OpenDatabase(CatalogName);
    }

    /// <summary>Parses and executes one statement. <c>?</c> placeholders bind to <paramref name="parameters"/> in order.</summary>
    /// <exception cref="SqlParseException">The SQL text is malformed.</exception>
    /// <exception cref="SqlExecutionException">The statement cannot run against the current data.</exception>
    public SqlResult Execute(string sql, params object?[] parameters)
    {
        ArgumentNullException.ThrowIfNull(sql);
        ArgumentNullException.ThrowIfNull(parameters);

        var statement = SqlParser.Parse(sql);
        lock (_gate)
        {
            try
            {
                return statement switch
                {
                    SelectStatement select => ExecuteSelect(select, parameters),
                    InsertStatement insert => ExecuteInsert(insert, parameters),
                    UpdateStatement update => ExecuteUpdate(update, parameters),
                    DeleteStatement delete => ExecuteDelete(delete, parameters),
                    CreateTableStatement create => ExecuteCreateTable(create),
                    DropTableStatement drop => ExecuteDropTable(drop),
                    _ => throw new SqlExecutionException($"Unsupported statement: {statement.GetType().Name}"),
                };
            }
            catch (OverflowException)
            {
                throw new SqlExecutionException("Integer overflow");
            }
        }
    }

    private sealed record StoredRow(byte[] Key, object?[] Row);

    private static string NormalizeName(string name) => name.ToUpperInvariant();

    private static byte[] CatalogKey(string tableName) => Encoding.UTF8.GetBytes(NormalizeName(tableName));

    private static string DataName(string tableName) => DataNamePrefix + NormalizeName(tableName);

    private TableSchema? FindTable(string name)
    {
        using var tx = _engine.BeginTransaction(KvTransactionMode.Read);
        return FindTable(tx, name);
    }

    private TableSchema? FindTable(IKvTransaction tx, string name) =>
        tx.TryGet(_catalog, CatalogKey(name), out var value)
            ? StorageCodec.DecodeTable(value.ToArray())
            : null;

    private TableSchema RequireTable(string name) =>
        FindTable(name) ?? throw new SqlExecutionException($"No such table: {name}");

    // Opening a database may begin a write transaction, so this must not run inside one.
    private IKvDatabase OpenDataDatabase(TableSchema table) => _engine.OpenDatabase(DataName(table.Name));

    private static List<StoredRow> ReadRows(IKvTransaction tx, IKvDatabase database, TableSchema table)
    {
        var rows = new List<StoredRow>();
        using var cursor = tx.CreateCursor(database);
        for (var ok = cursor.MoveFirst(); ok; ok = cursor.MoveNext())
        {
            rows.Add(new StoredRow(cursor.Key.ToArray(), StorageCodec.DecodeRow(cursor.Value.ToArray(), table.Columns.Count)));
        }

        return rows;
    }

    private static long LastRowId(IKvTransaction tx, IKvDatabase database)
    {
        using var cursor = tx.CreateCursor(database);
        return cursor.MoveLast() ? StorageCodec.DecodeRowId(cursor.Key) : 0;
    }

    /// <summary>Column indexes for an explicit column list, or every column in declaration order when the list is empty.</summary>
    private static int[] ResolveColumns(TableSchema table, IReadOnlyList<string> names)
    {
        if (names.Count == 0)
        {
            return Enumerable.Range(0, table.Columns.Count).ToArray();
        }

        var indexes = new int[names.Count];
        for (var i = 0; i < names.Count; i++)
        {
            var index = table.IndexOf(names[i]);
            if (index < 0)
            {
                throw new SqlExecutionException($"No such column: {names[i]}");
            }

            if (Array.IndexOf(indexes, index, 0, i) >= 0)
            {
                throw new SqlExecutionException($"Column {names[i]} is listed more than once");
            }

            indexes[i] = index;
        }

        return indexes;
    }

    private static byte[] PrimaryKeyBytes(TableSchema table, object?[] row)
    {
        var index = table.PrimaryKeyIndex;
        var value = row[index];
        if (value is null)
        {
            throw new SqlExecutionException($"PRIMARY KEY column {table.Columns[index].Name} cannot be NULL");
        }

        var key = StorageCodec.EncodePrimaryKey(value, table.Columns[index].Type);
        if (key.Length > PhoenixLmdb.KvLimits.MaxKeySize)
        {
            throw new SqlExecutionException("PRIMARY KEY value is too long");
        }

        return key;
    }

    private static SqlExecutionException DuplicateKey(string tableName) =>
        new($"Duplicate PRIMARY KEY value in {tableName}");

    private static bool Matches(Expression? where, object?[] row, Evaluator evaluator) =>
        where is null || Values.AsTruth(evaluator.Evaluate(where, row, null)) == true;

    private SqlResult ExecuteCreateTable(CreateTableStatement create)
    {
        var columns = new List<ColumnSchema>();
        foreach (var definition in create.Columns)
        {
            if (columns.Any(c => string.Equals(c.Name, definition.Name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new SqlExecutionException($"Duplicate column name: {definition.Name}");
            }

            columns.Add(new ColumnSchema(definition.Name, ColumnTypes.Parse(definition.TypeName), definition.PrimaryKey));
        }

        if (columns.Count(c => c.PrimaryKey) > 1)
        {
            throw new SqlExecutionException("Only one PRIMARY KEY column is supported");
        }

        if (Encoding.UTF8.GetByteCount(DataName(create.Table)) > PhoenixLmdb.KvLimits.MaxKeySize)
        {
            throw new SqlExecutionException("Table name is too long");
        }

        if (FindTable(create.Table) is not null)
        {
            throw new SqlExecutionException($"Table already exists: {create.Table}");
        }

        var table = new TableSchema(create.Table, columns);

        // Create the data database first, outside any transaction; then record the schema atomically.
        _ = OpenDataDatabase(table);
        using var tx = _engine.BeginTransaction(KvTransactionMode.Write);
        if (FindTable(tx, create.Table) is not null)
        {
            throw new SqlExecutionException($"Table already exists: {create.Table}");
        }

        tx.Put(_catalog, CatalogKey(create.Table), StorageCodec.EncodeTable(table));
        tx.Commit();
        return SqlResult.Affected(0);
    }

    private SqlResult ExecuteDropTable(DropTableStatement drop)
    {
        var table = RequireTable(drop.Table);
        var database = OpenDataDatabase(table);

        using var tx = _engine.BeginTransaction(KvTransactionMode.Write);
        foreach (var stored in ReadRows(tx, database, table))
        {
            tx.Delete(database, stored.Key);
        }

        tx.Delete(_catalog, CatalogKey(table.Name));
        tx.Commit();
        return SqlResult.Affected(0);
    }

    private SqlResult ExecuteInsert(InsertStatement insert, object?[] args)
    {
        var table = RequireTable(insert.Table);
        var database = OpenDataDatabase(table);
        var targets = ResolveColumns(table, insert.Columns);
        var scope = new RowScope(table, null);
        foreach (var source in insert.Rows)
        {
            foreach (var value in source)
            {
                ExpressionValidator.Validate(value, scope, args.Length, allowAggregate: false);
            }
        }

        var evaluator = new Evaluator(scope, args);

        // Evaluate and check every row before writing, so a bad row changes nothing.
        var rows = new List<object?[]>(insert.Rows.Count);
        foreach (var source in insert.Rows)
        {
            if (source.Count != targets.Length)
            {
                throw new SqlExecutionException($"INSERT gives {source.Count} values for {targets.Length} columns");
            }

            var row = new object?[table.Columns.Count];
            for (var i = 0; i < targets.Length; i++)
            {
                var column = table.Columns[targets[i]];
                row[targets[i]] = Values.Coerce(evaluator.Evaluate(source[i], null, null), column.Type, column.Name);
            }

            rows.Add(row);
        }

        using var tx = _engine.BeginTransaction(KvTransactionMode.Write);
        var nextRowId = table.PrimaryKeyIndex < 0 ? LastRowId(tx, database) + 1 : 0;
        foreach (var row in rows)
        {
            byte[] key;
            if (table.PrimaryKeyIndex >= 0)
            {
                key = PrimaryKeyBytes(table, row);
                if (tx.TryGet(database, key, out _))
                {
                    throw DuplicateKey(table.Name);
                }
            }
            else
            {
                key = StorageCodec.EncodeRowId(nextRowId++);
            }

            tx.Put(database, key, StorageCodec.EncodeRow(row));
        }

        tx.Commit();
        return SqlResult.Affected(rows.Count);
    }

    private SqlResult ExecuteUpdate(UpdateStatement update, object?[] args)
    {
        var table = RequireTable(update.Table);
        var database = OpenDataDatabase(table);
        var targets = ResolveColumns(table, update.Assignments.Select(a => a.Column).ToList());
        var scope = new RowScope(table, null);
        foreach (var assignment in update.Assignments)
        {
            ExpressionValidator.Validate(assignment.Value, scope, args.Length, allowAggregate: false);
        }

        if (update.Where is not null)
        {
            ExpressionValidator.Validate(update.Where, scope, args.Length, allowAggregate: false);
        }

        var evaluator = new Evaluator(scope, args);

        using var tx = _engine.BeginTransaction(KvTransactionMode.Write);

        // Compute every new row from the old values first, then apply.
        var changes = new List<(StoredRow Old, object?[] New)>();
        foreach (var stored in ReadRows(tx, database, table))
        {
            if (!Matches(update.Where, stored.Row, evaluator))
            {
                continue;
            }

            var newRow = (object?[])stored.Row.Clone();
            for (var i = 0; i < targets.Length; i++)
            {
                var column = table.Columns[targets[i]];
                var value = evaluator.Evaluate(update.Assignments[i].Value, stored.Row, null);
                newRow[targets[i]] = Values.Coerce(value, column.Type, column.Name);
            }

            changes.Add((stored, newRow));
        }

        foreach (var (old, newRow) in changes)
        {
            var newKey = table.PrimaryKeyIndex >= 0 ? PrimaryKeyBytes(table, newRow) : old.Key;
            if (!newKey.AsSpan().SequenceEqual(old.Key))
            {
                if (tx.TryGet(database, newKey, out _))
                {
                    throw DuplicateKey(table.Name);
                }

                tx.Delete(database, old.Key);
            }

            tx.Put(database, newKey, StorageCodec.EncodeRow(newRow));
        }

        tx.Commit();
        return SqlResult.Affected(changes.Count);
    }

    private SqlResult ExecuteDelete(DeleteStatement delete, object?[] args)
    {
        var table = RequireTable(delete.Table);
        var database = OpenDataDatabase(table);
        var scope = new RowScope(table, null);
        if (delete.Where is not null)
        {
            ExpressionValidator.Validate(delete.Where, scope, args.Length, allowAggregate: false);
        }

        var evaluator = new Evaluator(scope, args);

        using var tx = _engine.BeginTransaction(KvTransactionMode.Write);
        var doomed = ReadRows(tx, database, table)
            .Where(stored => Matches(delete.Where, stored.Row, evaluator))
            .ToList();

        foreach (var stored in doomed)
        {
            tx.Delete(database, stored.Key);
        }

        tx.Commit();
        return SqlResult.Affected(doomed.Count);
    }
}
