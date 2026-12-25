namespace PhoenixLmdb.Sql;

/// <summary>A parsed SQL statement.</summary>
public abstract record Statement;

/// <summary><c>SELECT</c>. <see cref="From"/> is null for a query without a table, such as <c>SELECT 1</c>.</summary>
public sealed record SelectStatement(
    IReadOnlyList<SelectItem> Items,
    TableReference? From,
    Expression? Where,
    IReadOnlyList<OrderTerm> OrderBy,
    long? Limit,
    long? Offset) : Statement;

/// <summary>One output column of a <c>SELECT</c>. <see cref="Alias"/> is null when none was given.</summary>
public sealed record SelectItem(Expression Expression, string? Alias);

/// <summary>A table named in a <c>FROM</c> clause, with an optional alias.</summary>
public sealed record TableReference(string Name, string? Alias);

/// <summary>One term of an <c>ORDER BY</c> clause.</summary>
public sealed record OrderTerm(Expression Expression, bool Descending);

/// <summary><c>INSERT INTO</c>. <see cref="Columns"/> is empty when the column list is omitted.</summary>
public sealed record InsertStatement(
    string Table,
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<Expression>> Rows) : Statement;

/// <summary><c>UPDATE ... SET</c>.</summary>
public sealed record UpdateStatement(string Table, IReadOnlyList<Assignment> Assignments, Expression? Where) : Statement;

/// <summary>One <c>column = value</c> pair of an <c>UPDATE</c>.</summary>
public sealed record Assignment(string Column, Expression Value);

/// <summary><c>DELETE FROM</c>.</summary>
public sealed record DeleteStatement(string Table, Expression? Where) : Statement;

/// <summary><c>CREATE TABLE</c>.</summary>
public sealed record CreateTableStatement(string Table, IReadOnlyList<ColumnDefinition> Columns) : Statement;

/// <summary>A column in <c>CREATE TABLE</c>. <see cref="TypeName"/> is kept as written, for the engine to interpret.</summary>
public sealed record ColumnDefinition(string Name, string TypeName, bool PrimaryKey);

/// <summary><c>DROP TABLE</c>.</summary>
public sealed record DropTableStatement(string Table) : Statement;

/// <summary>A scalar expression.</summary>
public abstract record Expression;

/// <summary>A literal. <see cref="Value"/> is null, a <see cref="bool"/>, a <see cref="long"/>, a <see cref="double"/> or a <see cref="string"/>.</summary>
public sealed record Literal(object? Value) : Expression;

/// <summary>A column, optionally qualified by a table name or alias.</summary>
public sealed record ColumnReference(string? Table, string Name) : Expression;

/// <summary>A positional <c>?</c> parameter. <see cref="Index"/> counts from 0 in text order.</summary>
public sealed record Parameter(int Index) : Expression;

/// <summary><c>*</c> or <c>table.*</c>. Used in a select list and as the argument of <c>COUNT(*)</c>.</summary>
public sealed record Wildcard(string? Table) : Expression;

/// <summary>A prefix operator applied to one operand.</summary>
public sealed record UnaryExpression(UnaryOperator Operator, Expression Operand) : Expression;

/// <summary>An infix operator applied to two operands.</summary>
public sealed record BinaryExpression(BinaryOperator Operator, Expression Left, Expression Right) : Expression;

/// <summary><c>x IS [NOT] NULL</c>.</summary>
public sealed record IsNullExpression(Expression Operand, bool Negated) : Expression;

/// <summary><c>x [NOT] IN (a, b, ...)</c>.</summary>
public sealed record InExpression(Expression Operand, IReadOnlyList<Expression> Values, bool Negated) : Expression;

/// <summary><c>x [NOT] BETWEEN low AND high</c>.</summary>
public sealed record BetweenExpression(Expression Operand, Expression Low, Expression High, bool Negated) : Expression;

/// <summary>A function call. The name is upper-cased; <c>COUNT(*)</c> has one <see cref="Wildcard"/> argument.</summary>
public sealed record FunctionCall(string Name, IReadOnlyList<Expression> Arguments) : Expression;

/// <summary>Prefix operators.</summary>
public enum UnaryOperator
{
    Not,
    Negate,
}

/// <summary>Infix operators.</summary>
public enum BinaryOperator
{
    Or,
    And,
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    Like,
    Add,
    Subtract,
    Multiply,
    Divide,
    Modulo,
}
