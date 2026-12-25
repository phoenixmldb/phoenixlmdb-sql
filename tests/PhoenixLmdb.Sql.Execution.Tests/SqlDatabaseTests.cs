using PhoenixLmdb.Engine;

namespace PhoenixLmdb.Sql.Execution.Tests;

public sealed class SqlDatabaseTests : IDisposable
{
    private readonly ManagedKvEngine _engine = ManagedKvEngine.OpenInMemory();
    private readonly SqlDatabase _db;

    public SqlDatabaseTests()
    {
        _db = new SqlDatabase(_engine);
    }

    public void Dispose() => _engine.Dispose();

    [Fact]
    public void CreateInsertAndSelectRoundTrip()
    {
        _db.Execute("CREATE TABLE people (id INTEGER PRIMARY KEY, name TEXT, age INTEGER)");
        var inserted = _db.Execute("INSERT INTO people VALUES (1, 'Ada', 36), (2, 'Alan', 41)");

        var result = _db.Execute("SELECT id, name, age FROM people ORDER BY id");

        Assert.Equal(2, inserted.RowsAffected);
        Assert.Equal(["id", "name", "age"], result.Columns);
        Assert.Equal(new object?[] { 1L, "Ada", 36L }, result.Rows[0]);
        Assert.Equal(new object?[] { 2L, "Alan", 41L }, result.Rows[1]);
    }

    [Fact]
    public void WhereOrderByLimitAndOffset()
    {
        _db.Execute("CREATE TABLE n (v INTEGER)");
        _db.Execute("INSERT INTO n VALUES (5), (3), (9), (1), (7)");

        var result = _db.Execute("SELECT v FROM n WHERE v > 1 ORDER BY v DESC LIMIT 2 OFFSET 1");

        Assert.Equal([new object?[] { 7L }, new object?[] { 5L }], result.Rows);
    }

    [Fact]
    public void ParametersBindInOrder()
    {
        _db.Execute("CREATE TABLE t (k TEXT PRIMARY KEY, v INTEGER)");
        _db.Execute("INSERT INTO t VALUES (?, ?)", "a", 1);
        _db.Execute("INSERT INTO t VALUES (?, ?)", "b", 2L);

        var result = _db.Execute("SELECT v FROM t WHERE k = ?", "b");

        Assert.Equal(2L, result.Rows.Single()[0]);
    }

    [Fact]
    public void MissingParameterIsAnError()
    {
        _db.Execute("CREATE TABLE t (v INTEGER)");

        var error = Assert.Throws<SqlExecutionException>(() => _db.Execute("SELECT v FROM t WHERE v = ?"));

        Assert.Contains("parameter 1", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NullFollowsThreeValuedLogic()
    {
        _db.Execute("CREATE TABLE t (v INTEGER)");
        _db.Execute("INSERT INTO t VALUES (1), (NULL)");

        // NULL = 1 is unknown, so the NULL row is filtered out of both WHERE clauses.
        Assert.Single(_db.Execute("SELECT v FROM t WHERE v = 1").Rows);
        Assert.Empty(_db.Execute("SELECT v FROM t WHERE NOT (v = 1)").Rows);
        Assert.Single(_db.Execute("SELECT v FROM t WHERE v IS NULL").Rows);
        Assert.Null(_db.Execute("SELECT NULL = 1").Rows[0][0]);
        Assert.Equal(false, _db.Execute("SELECT NULL AND FALSE").Rows[0][0]);
        Assert.Null(_db.Execute("SELECT NULL OR FALSE").Rows[0][0]);
    }

    [Fact]
    public void InBetweenLikeAndIsNull()
    {
        _db.Execute("CREATE TABLE t (name TEXT, n INTEGER)");
        _db.Execute("INSERT INTO t VALUES ('apple', 1), ('banana', 5), ('cherry', NULL)");

        Assert.Equal(["apple"], Column(_db.Execute("SELECT name FROM t WHERE n IN (1, 2)")));
        Assert.Equal(["banana", "apple"], Column(_db.Execute("SELECT name FROM t WHERE n BETWEEN 1 AND 5 ORDER BY n DESC")));
        Assert.Equal(["banana"], Column(_db.Execute("SELECT name FROM t WHERE name LIKE 'b%'")));
        Assert.Equal(["apple"], Column(_db.Execute("SELECT name FROM t WHERE name LIKE '_pple'")));
        Assert.Equal(["cherry"], Column(_db.Execute("SELECT name FROM t WHERE n IS NULL")));
        Assert.Equal(["apple", "banana"], Column(_db.Execute("SELECT name FROM t WHERE n IS NOT NULL ORDER BY name")));
    }

    [Fact]
    public void ArithmeticAndPrecedence()
    {
        var result = _db.Execute("SELECT 1 + 2 * 3, 7 / 2, 7 % 4, 7.0 / 2, -(2 + 3)");

        Assert.Equal(new object?[] { 7L, 3L, 3L, 3.5, -5L }, result.Rows.Single());
    }

    [Fact]
    public void IntegerDivisionByZeroIsAnError()
    {
        Assert.Throws<SqlExecutionException>(() => _db.Execute("SELECT 1 / 0"));
    }

    [Fact]
    public void IntegerOverflowIsAnError()
    {
        var error = Assert.Throws<SqlExecutionException>(() => _db.Execute("SELECT 9223372036854775807 + 1"));

        Assert.Equal("Integer overflow", error.Message);
    }

    [Fact]
    public void CountStarAndCountColumnSkipNulls()
    {
        _db.Execute("CREATE TABLE t (v INTEGER)");
        _db.Execute("INSERT INTO t VALUES (1), (NULL), (3)");

        var result = _db.Execute("SELECT COUNT(*), COUNT(v) FROM t");

        Assert.Equal(new object?[] { 3L, 2L }, result.Rows.Single());
    }

    [Fact]
    public void AggregateOverEmptyTableIsZero()
    {
        _db.Execute("CREATE TABLE t (v INTEGER)");

        Assert.Equal(0L, _db.Execute("SELECT COUNT(*) FROM t").Rows.Single()[0]);
    }

    [Fact]
    public void BareColumnBesideAggregateIsAnError()
    {
        _db.Execute("CREATE TABLE t (v INTEGER)");

        Assert.Throws<SqlExecutionException>(() => _db.Execute("SELECT v, COUNT(*) FROM t"));
    }

    [Fact]
    public void OrderByAliasRefersToOutputColumn()
    {
        _db.Execute("CREATE TABLE t (a INTEGER, b INTEGER)");
        _db.Execute("INSERT INTO t VALUES (1, 30), (2, 10)");

        var result = _db.Execute("SELECT a, b * 2 AS doubled FROM t ORDER BY doubled");

        Assert.Equal(["a", "doubled"], result.Columns);
        Assert.Equal(2L, result.Rows[0][0]);
    }

    [Fact]
    public void SelectWithoutFromEvaluatesOnce()
    {
        var result = _db.Execute("SELECT 'x' AS label");

        Assert.Equal(["label"], result.Columns);
        Assert.Equal(new object?[] { "x" }, result.Rows.Single());
    }

    [Fact]
    public void WildcardAndQualifiedWildcard()
    {
        _db.Execute("CREATE TABLE people (id INTEGER, name TEXT)");
        _db.Execute("INSERT INTO people VALUES (1, 'Ada')");

        var result = _db.Execute("SELECT p.* FROM people AS p");

        Assert.Equal(["id", "name"], result.Columns);
        Assert.Equal(new object?[] { 1L, "Ada" }, result.Rows.Single());
    }

    [Fact]
    public void TableAndColumnNamesAreCaseInsensitive()
    {
        _db.Execute("CREATE TABLE People (Name TEXT)");
        _db.Execute("INSERT INTO people (NAME) VALUES ('Ada')");

        Assert.Equal(["Ada"], Column(_db.Execute("select name from PEOPLE")));
    }

    [Fact]
    public void RowsWithoutPrimaryKeyComeBackInInsertionOrder()
    {
        _db.Execute("CREATE TABLE log (msg TEXT)");
        _db.Execute("INSERT INTO log VALUES ('first')");
        _db.Execute("INSERT INTO log VALUES ('second'), ('third')");

        Assert.Equal(["first", "second", "third"], Column(_db.Execute("SELECT msg FROM log")));
    }

    [Fact]
    public void PrimaryKeyRejectsDuplicates()
    {
        _db.Execute("CREATE TABLE t (id INTEGER PRIMARY KEY)");
        _db.Execute("INSERT INTO t VALUES (1)");

        Assert.Throws<SqlExecutionException>(() => _db.Execute("INSERT INTO t VALUES (1)"));
        Assert.Throws<SqlExecutionException>(() => _db.Execute("INSERT INTO t VALUES (2), (2)"));
    }

    [Fact]
    public void FailedStatementLeavesNoPartialWrites()
    {
        _db.Execute("CREATE TABLE t (id INTEGER PRIMARY KEY)");
        _db.Execute("INSERT INTO t VALUES (1)");

        Assert.Throws<SqlExecutionException>(() => _db.Execute("INSERT INTO t VALUES (5), (1)"));

        Assert.Equal([1L], Column(_db.Execute("SELECT id FROM t")));
    }

    [Fact]
    public void PrimaryKeyCannotBeNull()
    {
        _db.Execute("CREATE TABLE t (id INTEGER PRIMARY KEY)");

        Assert.Throws<SqlExecutionException>(() => _db.Execute("INSERT INTO t VALUES (NULL)"));
    }

    [Fact]
    public void NegativeIntegerKeysSortBeforePositive()
    {
        _db.Execute("CREATE TABLE t (id INTEGER PRIMARY KEY)");
        _db.Execute("INSERT INTO t VALUES (5), (-3), (0), (-100), (2)");

        Assert.Equal([-100L, -3L, 0L, 2L, 5L], Column(_db.Execute("SELECT id FROM t")));
    }

    [Fact]
    public void TextKeysSortByValue()
    {
        _db.Execute("CREATE TABLE t (k TEXT PRIMARY KEY)");
        _db.Execute("INSERT INTO t VALUES ('pear'), ('apple'), ('fig')");

        Assert.Equal(["apple", "fig", "pear"], Column(_db.Execute("SELECT k FROM t")));
    }

    [Fact]
    public void RealKeysSortNumericallyAcrossSigns()
    {
        _db.Execute("CREATE TABLE t (x REAL PRIMARY KEY)");
        _db.Execute("INSERT INTO t VALUES (2.5), (-1.5), (0), (-0.25), (10)");

        Assert.Equal([-1.5, -0.25, 0.0, 2.5, 10.0], Column(_db.Execute("SELECT x FROM t")));
    }

    [Fact]
    public void IntegerIsWidenedIntoReal()
    {
        _db.Execute("CREATE TABLE t (x REAL)");
        _db.Execute("INSERT INTO t VALUES (3)");

        Assert.Equal(3.0, _db.Execute("SELECT x FROM t").Rows.Single()[0]);
    }

    [Fact]
    public void TypeMismatchIsAnError()
    {
        _db.Execute("CREATE TABLE t (v INTEGER)");

        var error = Assert.Throws<SqlExecutionException>(() => _db.Execute("INSERT INTO t VALUES ('nope')"));

        Assert.Contains("cannot store", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UpdateChangesMatchingRowsUsingOldValues()
    {
        _db.Execute("CREATE TABLE t (id INTEGER PRIMARY KEY, n INTEGER)");
        _db.Execute("INSERT INTO t VALUES (1, 10), (2, 20), (3, 30)");

        var updated = _db.Execute("UPDATE t SET n = n + 1, id = id WHERE id >= 2");

        Assert.Equal(2, updated.RowsAffected);
        Assert.Equal([10L, 21L, 31L], Column(_db.Execute("SELECT n FROM t ORDER BY id")));
    }

    [Fact]
    public void UpdatingPrimaryKeyMovesTheRow()
    {
        _db.Execute("CREATE TABLE t (id INTEGER PRIMARY KEY, v TEXT)");
        _db.Execute("INSERT INTO t VALUES (1, 'a')");

        _db.Execute("UPDATE t SET id = 9 WHERE id = 1");

        Assert.Equal([9L], Column(_db.Execute("SELECT id FROM t")));
    }

    [Fact]
    public void UpdateToExistingPrimaryKeyIsAnError()
    {
        _db.Execute("CREATE TABLE t (id INTEGER PRIMARY KEY)");
        _db.Execute("INSERT INTO t VALUES (1), (2)");

        Assert.Throws<SqlExecutionException>(() => _db.Execute("UPDATE t SET id = 2 WHERE id = 1"));
        Assert.Equal([1L, 2L], Column(_db.Execute("SELECT id FROM t ORDER BY id")));
    }

    [Fact]
    public void DeleteReportsCountAndRemovesRows()
    {
        _db.Execute("CREATE TABLE t (v INTEGER)");
        _db.Execute("INSERT INTO t VALUES (1), (2), (3), (4)");

        var deleted = _db.Execute("DELETE FROM t WHERE v % 2 = 0");

        Assert.Equal(2, deleted.RowsAffected);
        Assert.Equal([1L, 3L], Column(_db.Execute("SELECT v FROM t")));
    }

    [Fact]
    public void DeleteWithoutWhereEmptiesTheTable()
    {
        _db.Execute("CREATE TABLE t (v INTEGER)");
        _db.Execute("INSERT INTO t VALUES (1), (2)");

        Assert.Equal(2, _db.Execute("DELETE FROM t").RowsAffected);
        Assert.Empty(_db.Execute("SELECT v FROM t").Rows);
    }

    [Fact]
    public void DropTableRemovesSchemaAndRows()
    {
        _db.Execute("CREATE TABLE t (v INTEGER)");
        _db.Execute("INSERT INTO t VALUES (1)");

        _db.Execute("DROP TABLE t");

        var error = Assert.Throws<SqlExecutionException>(() => _db.Execute("SELECT v FROM t"));
        Assert.Equal("No such table: t", error.Message);
    }

    [Fact]
    public void RecreatedTableAfterDropStartsEmpty()
    {
        _db.Execute("CREATE TABLE t (v INTEGER)");
        _db.Execute("INSERT INTO t VALUES (1)");
        _db.Execute("DROP TABLE t");

        _db.Execute("CREATE TABLE t (w TEXT)");

        Assert.Empty(_db.Execute("SELECT w FROM t").Rows);
    }

    [Fact]
    public void CreateExistingTableIsAnError()
    {
        _db.Execute("CREATE TABLE t (v INTEGER)");

        Assert.Throws<SqlExecutionException>(() => _db.Execute("CREATE TABLE T (v INTEGER)"));
    }

    [Fact]
    public void DropMissingTableIsAnError()
    {
        Assert.Throws<SqlExecutionException>(() => _db.Execute("DROP TABLE nothing"));
    }

    [Fact]
    public void UnknownTypeAndDuplicateColumnAreErrors()
    {
        Assert.Throws<SqlExecutionException>(() => _db.Execute("CREATE TABLE t (v WIDGET)"));
        Assert.Throws<SqlExecutionException>(() => _db.Execute("CREATE TABLE u (v INTEGER, V TEXT)"));
        Assert.Throws<SqlExecutionException>(() => _db.Execute("CREATE TABLE w (a INTEGER PRIMARY KEY, b INTEGER PRIMARY KEY)"));
    }

    [Fact]
    public void UnknownColumnIsAnError()
    {
        _db.Execute("CREATE TABLE t (v INTEGER)");

        var error = Assert.Throws<SqlExecutionException>(() => _db.Execute("SELECT missing FROM t"));

        Assert.Equal("No such column: missing", error.Message);
    }

    [Fact]
    public void InsertArityMismatchIsAnError()
    {
        _db.Execute("CREATE TABLE t (a INTEGER, b INTEGER)");

        Assert.Throws<SqlExecutionException>(() => _db.Execute("INSERT INTO t (a) VALUES (1, 2)"));
    }

    [Fact]
    public void ColumnListInInsertLeavesOthersNull()
    {
        _db.Execute("CREATE TABLE t (a INTEGER, b TEXT)");
        _db.Execute("INSERT INTO t (b) VALUES ('only b')");

        Assert.Equal(new object?[] { null, "only b" }, _db.Execute("SELECT a, b FROM t").Rows.Single());
    }

    [Fact]
    public void UnknownFunctionAndMisplacedAggregateAreErrors()
    {
        _db.Execute("CREATE TABLE t (v INTEGER)");

        Assert.Throws<SqlExecutionException>(() => _db.Execute("SELECT FOO(v) FROM t"));
        Assert.Throws<SqlExecutionException>(() => _db.Execute("SELECT v FROM t WHERE COUNT(*) > 0"));
    }

    [Fact]
    public void ParseErrorsSurfaceAsSqlParseException()
    {
        Assert.Throws<SqlParseException>(() => _db.Execute("SELEC 1"));
    }

    [Fact]
    public void DataSurvivesReopeningTheEngine()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "sql-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "data.plmdb");
            using (var first = ManagedKvEngine.Open(path))
            {
                var db = new SqlDatabase(first);
                db.Execute("CREATE TABLE t (id INTEGER PRIMARY KEY, note TEXT)");
                db.Execute("INSERT INTO t VALUES (1, 'kept')");
            }

            using var second = ManagedKvEngine.Open(path);
            var reopened = new SqlDatabase(second);

            Assert.Equal(new object?[] { 1L, "kept" }, reopened.Execute("SELECT id, note FROM t").Rows.Single());
            Assert.Throws<SqlExecutionException>(() => reopened.Execute("CREATE TABLE t (id INTEGER)"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static object?[] Column(SqlResult result) => result.Rows.Select(r => r[0]).ToArray();
}
