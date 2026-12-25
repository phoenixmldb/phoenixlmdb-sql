using System.Globalization;

namespace PhoenixLmdb.Sql;

/// <summary>
/// Parses one SQL statement into a <see cref="Statement"/> tree.
/// </summary>
/// <remarks>
/// <para>
/// Recursive descent. Operator precedence, loosest first: <c>OR</c>, <c>AND</c>, <c>NOT</c>, comparisons with
/// <c>IS</c>, <c>IN</c>, <c>LIKE</c> and <c>BETWEEN</c>, <c>+ -</c>, <c>* / %</c>, unary <c>-</c>, primary.
/// </para>
/// <para>
/// Supported statements: <c>SELECT</c> (with <c>FROM</c>, <c>WHERE</c>, <c>ORDER BY</c>, <c>LIMIT</c>,
/// <c>OFFSET</c>), <c>INSERT</c>, <c>UPDATE</c>, <c>DELETE</c>, <c>CREATE TABLE</c> and <c>DROP TABLE</c>.
/// Joins, grouping, subqueries and multiple statements per call are not supported.
/// </para>
/// <para>
/// The parser checks syntax only. Names, types, arity and duplicate columns are left to the caller.
/// </para>
/// </remarks>
public sealed class SqlParser
{
    private readonly List<Token> _tokens;
    private int _position;
    private int _parameterCount;

    private SqlParser(List<Token> tokens)
    {
        _tokens = tokens;
    }

    /// <summary>Parses a single statement, with an optional trailing semicolon.</summary>
    /// <param name="sql">The SQL text.</param>
    /// <returns>The statement tree.</returns>
    /// <exception cref="SqlParseException">The text is not valid SQL in the supported subset.</exception>
    public static Statement Parse(string sql)
    {
        var parser = new SqlParser(SqlLexer.Tokenize(sql));
        var statement = parser.ParseStatement();
        parser.TrySymbol(";");
        if (parser.Current.Kind != TokenKind.End)
        {
            throw parser.Error("Expected end of statement");
        }

        return statement;
    }

    private Token Current => _tokens[_position];

    private Token Peek(int offset) => _tokens[Math.Min(_position + offset, _tokens.Count - 1)];

    private void Advance()
    {
        if (Current.Kind != TokenKind.End)
        {
            _position++;
        }
    }

    private bool IsKeyword(string keyword) => Current.Kind == TokenKind.Keyword && Current.Text == keyword;

    private bool IsSymbol(string symbol) => Current.Kind == TokenKind.Symbol && Current.Text == symbol;

    private bool TryKeyword(string keyword)
    {
        if (!IsKeyword(keyword))
        {
            return false;
        }

        Advance();
        return true;
    }

    private bool TrySymbol(string symbol)
    {
        if (!IsSymbol(symbol))
        {
            return false;
        }

        Advance();
        return true;
    }

    private void ExpectKeyword(string keyword)
    {
        if (!TryKeyword(keyword))
        {
            throw Error($"Expected {keyword}");
        }
    }

    private void ExpectSymbol(string symbol)
    {
        if (!TrySymbol(symbol))
        {
            throw Error($"Expected '{symbol}'");
        }
    }

    private string ExpectIdentifier()
    {
        if (Current.Kind != TokenKind.Identifier)
        {
            throw Error("Expected an identifier");
        }

        var name = Current.Text;
        Advance();
        return name;
    }

    private long ExpectInteger()
    {
        if (Current.Kind != TokenKind.IntegerLiteral
            || !long.TryParse(Current.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            throw Error("Expected a non-negative integer");
        }

        Advance();
        return value;
    }

    private SqlParseException Error(string message)
    {
        var found = Current.Kind == TokenKind.End ? "end of input" : $"'{Current.Text}'";
        return new SqlParseException($"{message}, found {found}", Current.Position);
    }

    private Statement ParseStatement()
    {
        if (IsKeyword("SELECT")) return ParseSelect();
        if (IsKeyword("INSERT")) return ParseInsert();
        if (IsKeyword("UPDATE")) return ParseUpdate();
        if (IsKeyword("DELETE")) return ParseDelete();
        if (IsKeyword("CREATE")) return ParseCreateTable();
        if (IsKeyword("DROP")) return ParseDropTable();

        throw Error("Expected SELECT, INSERT, UPDATE, DELETE, CREATE or DROP");
    }

    private SelectStatement ParseSelect()
    {
        ExpectKeyword("SELECT");

        var items = new List<SelectItem> { ParseSelectItem() };
        while (TrySymbol(","))
        {
            items.Add(ParseSelectItem());
        }

        TableReference? from = null;
        if (TryKeyword("FROM"))
        {
            from = ParseTableReference();
        }

        var where = ParseOptionalWhere();

        var orderBy = new List<OrderTerm>();
        if (TryKeyword("ORDER"))
        {
            ExpectKeyword("BY");
            do
            {
                var expression = ParseExpression();
                var descending = TryKeyword("DESC");
                if (!descending)
                {
                    TryKeyword("ASC");
                }

                orderBy.Add(new OrderTerm(expression, descending));
            }
            while (TrySymbol(","));
        }

        long? limit = TryKeyword("LIMIT") ? ExpectInteger() : null;
        long? offset = TryKeyword("OFFSET") ? ExpectInteger() : null;

        return new SelectStatement(items, from, where, orderBy, limit, offset);
    }

    private SelectItem ParseSelectItem()
    {
        if (TrySymbol("*"))
        {
            return new SelectItem(new Wildcard(null), null);
        }

        var expression = ParseExpression();
        return new SelectItem(expression, ParseOptionalAlias());
    }

    private TableReference ParseTableReference()
    {
        var name = ExpectIdentifier();
        return new TableReference(name, ParseOptionalAlias());
    }

    private string? ParseOptionalAlias()
    {
        if (TryKeyword("AS"))
        {
            return ExpectIdentifier();
        }

        return Current.Kind == TokenKind.Identifier ? ExpectIdentifier() : null;
    }

    private Expression? ParseOptionalWhere() => TryKeyword("WHERE") ? ParseExpression() : null;

    private InsertStatement ParseInsert()
    {
        ExpectKeyword("INSERT");
        ExpectKeyword("INTO");
        var table = ExpectIdentifier();

        var columns = new List<string>();
        if (TrySymbol("("))
        {
            do
            {
                columns.Add(ExpectIdentifier());
            }
            while (TrySymbol(","));

            ExpectSymbol(")");
        }

        ExpectKeyword("VALUES");
        var rows = new List<IReadOnlyList<Expression>>();
        do
        {
            rows.Add(ParseParenthesizedList());
        }
        while (TrySymbol(","));

        return new InsertStatement(table, columns, rows);
    }

    private UpdateStatement ParseUpdate()
    {
        ExpectKeyword("UPDATE");
        var table = ExpectIdentifier();
        ExpectKeyword("SET");

        var assignments = new List<Assignment>();
        do
        {
            var column = ExpectIdentifier();
            ExpectSymbol("=");
            assignments.Add(new Assignment(column, ParseExpression()));
        }
        while (TrySymbol(","));

        return new UpdateStatement(table, assignments, ParseOptionalWhere());
    }

    private DeleteStatement ParseDelete()
    {
        ExpectKeyword("DELETE");
        ExpectKeyword("FROM");
        var table = ExpectIdentifier();
        return new DeleteStatement(table, ParseOptionalWhere());
    }

    private CreateTableStatement ParseCreateTable()
    {
        ExpectKeyword("CREATE");
        ExpectKeyword("TABLE");
        var table = ExpectIdentifier();
        ExpectSymbol("(");

        var columns = new List<ColumnDefinition>();
        do
        {
            var name = ExpectIdentifier();
            var typeName = ExpectIdentifier();
            var primaryKey = false;
            if (TryKeyword("PRIMARY"))
            {
                ExpectKeyword("KEY");
                primaryKey = true;
            }

            columns.Add(new ColumnDefinition(name, typeName, primaryKey));
        }
        while (TrySymbol(","));

        ExpectSymbol(")");
        return new CreateTableStatement(table, columns);
    }

    private DropTableStatement ParseDropTable()
    {
        ExpectKeyword("DROP");
        ExpectKeyword("TABLE");
        return new DropTableStatement(ExpectIdentifier());
    }

    private List<Expression> ParseParenthesizedList()
    {
        ExpectSymbol("(");
        var values = new List<Expression> { ParseExpression() };
        while (TrySymbol(","))
        {
            values.Add(ParseExpression());
        }

        ExpectSymbol(")");
        return values;
    }

    private Expression ParseExpression() => ParseOr();

    private Expression ParseOr()
    {
        var left = ParseAnd();
        while (TryKeyword("OR"))
        {
            left = new BinaryExpression(BinaryOperator.Or, left, ParseAnd());
        }

        return left;
    }

    private Expression ParseAnd()
    {
        var left = ParseNot();
        while (TryKeyword("AND"))
        {
            left = new BinaryExpression(BinaryOperator.And, left, ParseNot());
        }

        return left;
    }

    private Expression ParseNot()
    {
        if (TryKeyword("NOT"))
        {
            return new UnaryExpression(UnaryOperator.Not, ParseNot());
        }

        return ParseComparison();
    }

    private Expression ParseComparison()
    {
        var left = ParseAdditive();
        while (true)
        {
            if (CurrentComparisonOperator() is { } comparison)
            {
                Advance();
                left = new BinaryExpression(comparison, left, ParseAdditive());
                continue;
            }

            if (TryKeyword("IS"))
            {
                var isNot = TryKeyword("NOT");
                ExpectKeyword("NULL");
                left = new IsNullExpression(left, isNot);
                continue;
            }

            var negated = false;
            if (IsKeyword("NOT") && (PeekIsKeyword(1, "IN") || PeekIsKeyword(1, "LIKE") || PeekIsKeyword(1, "BETWEEN")))
            {
                Advance();
                negated = true;
            }

            if (TryKeyword("IN"))
            {
                left = new InExpression(left, ParseParenthesizedList(), negated);
            }
            else if (TryKeyword("LIKE"))
            {
                Expression like = new BinaryExpression(BinaryOperator.Like, left, ParseAdditive());
                left = negated ? new UnaryExpression(UnaryOperator.Not, like) : like;
            }
            else if (TryKeyword("BETWEEN"))
            {
                var low = ParseAdditive();
                ExpectKeyword("AND");
                left = new BetweenExpression(left, low, ParseAdditive(), negated);
            }
            else
            {
                return left;
            }
        }
    }

    private BinaryOperator? CurrentComparisonOperator()
    {
        if (Current.Kind != TokenKind.Symbol)
        {
            return null;
        }

        return Current.Text switch
        {
            "=" => BinaryOperator.Equal,
            "<>" or "!=" => BinaryOperator.NotEqual,
            "<" => BinaryOperator.Less,
            "<=" => BinaryOperator.LessOrEqual,
            ">" => BinaryOperator.Greater,
            ">=" => BinaryOperator.GreaterOrEqual,
            _ => null,
        };
    }

    private Expression ParseAdditive()
    {
        var left = ParseMultiplicative();
        while (true)
        {
            if (TrySymbol("+"))
            {
                left = new BinaryExpression(BinaryOperator.Add, left, ParseMultiplicative());
            }
            else if (TrySymbol("-"))
            {
                left = new BinaryExpression(BinaryOperator.Subtract, left, ParseMultiplicative());
            }
            else
            {
                return left;
            }
        }
    }

    private Expression ParseMultiplicative()
    {
        var left = ParseUnary();
        while (true)
        {
            if (TrySymbol("*"))
            {
                left = new BinaryExpression(BinaryOperator.Multiply, left, ParseUnary());
            }
            else if (TrySymbol("/"))
            {
                left = new BinaryExpression(BinaryOperator.Divide, left, ParseUnary());
            }
            else if (TrySymbol("%"))
            {
                left = new BinaryExpression(BinaryOperator.Modulo, left, ParseUnary());
            }
            else
            {
                return left;
            }
        }
    }

    private Expression ParseUnary()
    {
        if (TrySymbol("-"))
        {
            return new UnaryExpression(UnaryOperator.Negate, ParseUnary());
        }

        if (TrySymbol("+"))
        {
            return ParseUnary();
        }

        return ParsePrimary();
    }

    private Expression ParsePrimary()
    {
        var token = Current;

        switch (token.Kind)
        {
            case TokenKind.IntegerLiteral:
                Advance();
                if (!long.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var integer))
                {
                    throw new SqlParseException("Integer literal is out of range", token.Position);
                }

                return new Literal(integer);

            case TokenKind.RealLiteral:
                Advance();
                return new Literal(double.Parse(token.Text, NumberStyles.Float, CultureInfo.InvariantCulture));

            case TokenKind.StringLiteral:
                Advance();
                return new Literal(token.Text);

            case TokenKind.Parameter:
                Advance();
                return new Parameter(_parameterCount++);

            case TokenKind.Identifier:
                return ParseNameOrCall();

            case TokenKind.Keyword when token.Text == "NULL":
                Advance();
                return new Literal(null);

            case TokenKind.Keyword when token.Text == "TRUE":
                Advance();
                return new Literal(true);

            case TokenKind.Keyword when token.Text == "FALSE":
                Advance();
                return new Literal(false);

            case TokenKind.Symbol when token.Text == "(":
                Advance();
                var inner = ParseExpression();
                ExpectSymbol(")");
                return inner;

            default:
                throw Error("Expected an expression");
        }
    }

    private Expression ParseNameOrCall()
    {
        var name = ExpectIdentifier();

        if (TrySymbol("("))
        {
            var arguments = new List<Expression>();
            if (TrySymbol("*"))
            {
                arguments.Add(new Wildcard(null));
            }
            else if (!IsSymbol(")"))
            {
                arguments.Add(ParseExpression());
                while (TrySymbol(","))
                {
                    arguments.Add(ParseExpression());
                }
            }

            ExpectSymbol(")");
            return new FunctionCall(name.ToUpperInvariant(), arguments);
        }

        if (TrySymbol("."))
        {
            if (TrySymbol("*"))
            {
                return new Wildcard(name);
            }

            return new ColumnReference(name, ExpectIdentifier());
        }

        return new ColumnReference(null, name);
    }

    private bool PeekIsKeyword(int offset, string keyword)
    {
        var token = Peek(offset);
        return token.Kind == TokenKind.Keyword && token.Text == keyword;
    }
}
