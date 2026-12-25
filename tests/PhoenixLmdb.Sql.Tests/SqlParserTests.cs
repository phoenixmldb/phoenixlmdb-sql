namespace PhoenixLmdb.Sql.Tests;

public sealed class SqlParserTests
{
    [Fact]
    public void SelectStarFromTable()
    {
        var select = Assert.IsType<SelectStatement>(SqlParser.Parse("SELECT * FROM people"));

        Assert.Equal(new Wildcard(null), select.Items.Single().Expression);
        Assert.Equal(new TableReference("people", null), select.From);
        Assert.Null(select.Where);
        Assert.Empty(select.OrderBy);
        Assert.Null(select.Limit);
    }

    [Fact]
    public void SelectWithoutFromIsAllowed()
    {
        var select = Assert.IsType<SelectStatement>(SqlParser.Parse("SELECT 1 + 2"));

        Assert.Null(select.From);
    }

    [Fact]
    public void MultiplicationBindsTighterThanAddition()
    {
        var select = Assert.IsType<SelectStatement>(SqlParser.Parse("SELECT 1 + 2 * 3"));

        var add = Assert.IsType<BinaryExpression>(select.Items.Single().Expression);
        Assert.Equal(BinaryOperator.Add, add.Operator);
        Assert.Equal(new Literal(1L), add.Left);
        var multiply = Assert.IsType<BinaryExpression>(add.Right);
        Assert.Equal(BinaryOperator.Multiply, multiply.Operator);
        Assert.Equal(new Literal(3L), multiply.Right);
    }

    [Fact]
    public void AndBindsTighterThanOr()
    {
        var select = Assert.IsType<SelectStatement>(
            SqlParser.Parse("SELECT a FROM t WHERE a = 1 OR b = 2 AND c < 3"));

        var or = Assert.IsType<BinaryExpression>(select.Where);
        Assert.Equal(BinaryOperator.Or, or.Operator);
        var and = Assert.IsType<BinaryExpression>(or.Right);
        Assert.Equal(BinaryOperator.And, and.Operator);
        Assert.Equal(BinaryOperator.Less, Assert.IsType<BinaryExpression>(and.Right).Operator);
    }

    [Fact]
    public void AliasesWithAndWithoutAsAndQualifiedNames()
    {
        var select = Assert.IsType<SelectStatement>(
            SqlParser.Parse("SELECT p.name AS n, age years FROM people p"));

        Assert.Equal("n", select.Items[0].Alias);
        Assert.Equal(new ColumnReference("p", "name"), select.Items[0].Expression);
        Assert.Equal("years", select.Items[1].Alias);
        Assert.Equal(new ColumnReference(null, "age"), select.Items[1].Expression);
        Assert.Equal(new TableReference("people", "p"), select.From);
    }

    [Fact]
    public void QualifiedWildcard()
    {
        var select = Assert.IsType<SelectStatement>(SqlParser.Parse("SELECT p.* FROM people p"));

        Assert.Equal(new Wildcard("p"), select.Items.Single().Expression);
    }

    [Fact]
    public void OrderByLimitAndOffset()
    {
        var select = Assert.IsType<SelectStatement>(
            SqlParser.Parse("SELECT a FROM t ORDER BY a DESC, b ASC, c LIMIT 10 OFFSET 5"));

        Assert.Equal(3, select.OrderBy.Count);
        Assert.True(select.OrderBy[0].Descending);
        Assert.False(select.OrderBy[1].Descending);
        Assert.False(select.OrderBy[2].Descending);
        Assert.Equal(10, select.Limit);
        Assert.Equal(5, select.Offset);
    }

    [Fact]
    public void IsNullAndNotInAndBetweenAndLike()
    {
        var select = Assert.IsType<SelectStatement>(SqlParser.Parse(
            "SELECT * FROM t WHERE a IS NOT NULL AND b NOT IN (1, 2) AND c NOT BETWEEN 1 AND 5 AND d NOT LIKE 'x%'"));

        var conjuncts = Flatten(select.Where!);
        var isNull = Assert.IsType<IsNullExpression>(conjuncts[0]);
        Assert.True(isNull.Negated);
        var notIn = Assert.IsType<InExpression>(conjuncts[1]);
        Assert.True(notIn.Negated);
        Assert.Equal(2, notIn.Values.Count);
        var notBetween = Assert.IsType<BetweenExpression>(conjuncts[2]);
        Assert.True(notBetween.Negated);
        var notLike = Assert.IsType<UnaryExpression>(conjuncts[3]);
        Assert.Equal(UnaryOperator.Not, notLike.Operator);
        Assert.Equal(BinaryOperator.Like, Assert.IsType<BinaryExpression>(notLike.Operand).Operator);
    }

    [Fact]
    public void CountStar()
    {
        var select = Assert.IsType<SelectStatement>(SqlParser.Parse("SELECT count(*) FROM t"));

        var call = Assert.IsType<FunctionCall>(select.Items.Single().Expression);
        Assert.Equal("COUNT", call.Name);
        Assert.Equal(new Wildcard(null), call.Arguments.Single());
    }

    [Fact]
    public void ParametersAreNumberedInTextOrder()
    {
        var select = Assert.IsType<SelectStatement>(SqlParser.Parse("SELECT ?, ? FROM t WHERE a = ?"));

        Assert.Equal(new Parameter(0), select.Items[0].Expression);
        Assert.Equal(new Parameter(1), select.Items[1].Expression);
        Assert.Equal(new Parameter(2), Assert.IsType<BinaryExpression>(select.Where).Right);
    }

    [Fact]
    public void LiteralsAreTyped()
    {
        var select = Assert.IsType<SelectStatement>(
            SqlParser.Parse("SELECT NULL, TRUE, FALSE, 'it''s', 2.5, -3"));

        Assert.Equal(new Literal(null), select.Items[0].Expression);
        Assert.Equal(new Literal(true), select.Items[1].Expression);
        Assert.Equal(new Literal(false), select.Items[2].Expression);
        Assert.Equal(new Literal("it's"), select.Items[3].Expression);
        Assert.Equal(new Literal(2.5), select.Items[4].Expression);
        Assert.Equal(new UnaryExpression(UnaryOperator.Negate, new Literal(3L)), select.Items[5].Expression);
    }

    [Fact]
    public void QuotedIdentifiersAllowReservedWordsAndSpaces()
    {
        var select = Assert.IsType<SelectStatement>(SqlParser.Parse("SELECT \"my col\" FROM \"order\""));

        Assert.Equal(new ColumnReference(null, "my col"), select.Items.Single().Expression);
        Assert.Equal(new TableReference("order", null), select.From);
    }

    [Fact]
    public void InsertWithColumnsAndSeveralRows()
    {
        var insert = Assert.IsType<InsertStatement>(
            SqlParser.Parse("INSERT INTO t (a, b) VALUES (1, 'x'), (2, NULL);"));

        Assert.Equal("t", insert.Table);
        Assert.Equal(["a", "b"], insert.Columns);
        Assert.Equal(2, insert.Rows.Count);
        Assert.Equal(new Literal("x"), insert.Rows[0][1]);
        Assert.Equal(new Literal(null), insert.Rows[1][1]);
    }

    [Fact]
    public void InsertWithoutColumnList()
    {
        var insert = Assert.IsType<InsertStatement>(SqlParser.Parse("insert into t values (1)"));

        Assert.Empty(insert.Columns);
        Assert.Single(insert.Rows);
    }

    [Fact]
    public void UpdateWithAssignmentsAndWhere()
    {
        var update = Assert.IsType<UpdateStatement>(
            SqlParser.Parse("UPDATE t SET a = a + 1, b = 'q' WHERE id = ?"));

        Assert.Equal("t", update.Table);
        Assert.Equal(2, update.Assignments.Count);
        Assert.Equal("a", update.Assignments[0].Column);
        Assert.IsType<BinaryExpression>(update.Assignments[0].Value);
        Assert.Equal(new Literal("q"), update.Assignments[1].Value);
        Assert.NotNull(update.Where);
    }

    [Fact]
    public void DeleteWithAndWithoutWhere()
    {
        var all = Assert.IsType<DeleteStatement>(SqlParser.Parse("DELETE FROM t"));
        Assert.Null(all.Where);

        var some = Assert.IsType<DeleteStatement>(SqlParser.Parse("DELETE FROM t WHERE a > 0"));
        Assert.NotNull(some.Where);
    }

    [Fact]
    public void CreateTableWithPrimaryKey()
    {
        var create = Assert.IsType<CreateTableStatement>(
            SqlParser.Parse("CREATE TABLE users (id INTEGER PRIMARY KEY, name TEXT)"));

        Assert.Equal("users", create.Table);
        Assert.Equal(new ColumnDefinition("id", "INTEGER", true), create.Columns[0]);
        Assert.Equal(new ColumnDefinition("name", "TEXT", false), create.Columns[1]);
    }

    [Fact]
    public void DropTable()
    {
        Assert.Equal(new DropTableStatement("users"), SqlParser.Parse("DROP TABLE users;"));
    }

    [Fact]
    public void ParenthesesOverridePrecedence()
    {
        var select = Assert.IsType<SelectStatement>(SqlParser.Parse("SELECT (1 + 2) * 3"));

        var multiply = Assert.IsType<BinaryExpression>(select.Items.Single().Expression);
        Assert.Equal(BinaryOperator.Multiply, multiply.Operator);
        Assert.Equal(BinaryOperator.Add, Assert.IsType<BinaryExpression>(multiply.Left).Operator);
    }

    [Theory]
    [InlineData("SELECT FROM t", 7)]
    [InlineData("SELECT 1 2", 9)]
    [InlineData("SELECT a FROM", 13)]
    [InlineData("FROBNICATE t", 0)]
    [InlineData("INSERT INTO t (a VALUES (1)", 17)]
    [InlineData("SELECT a FROM t WHERE", 21)]
    [InlineData("SELECT 9223372036854775808", 7)]
    public void SyntaxErrorsReportTheirPosition(string sql, int position)
    {
        var error = Assert.Throws<SqlParseException>(() => SqlParser.Parse(sql));

        Assert.Equal(position, error.Position);
    }

    [Fact]
    public void ErrorMessageNamesTheOffendingToken()
    {
        var error = Assert.Throws<SqlParseException>(() => SqlParser.Parse("SELECT 1 2"));

        Assert.Contains("Expected end of statement", error.Message, StringComparison.Ordinal);
        Assert.Contains("'2'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyInputIsAnError()
    {
        Assert.Throws<SqlParseException>(() => SqlParser.Parse("   "));
    }

    [Fact]
    public void NullTextIsAnArgumentError()
    {
        Assert.Throws<ArgumentNullException>(() => SqlParser.Parse(null!));
    }

    private static List<Expression> Flatten(Expression expression)
    {
        var result = new List<Expression>();
        Collect(expression, result);
        return result;

        static void Collect(Expression e, List<Expression> into)
        {
            if (e is BinaryExpression { Operator: BinaryOperator.And } and)
            {
                Collect(and.Left, into);
                Collect(and.Right, into);
            }
            else
            {
                into.Add(e);
            }
        }
    }
}
