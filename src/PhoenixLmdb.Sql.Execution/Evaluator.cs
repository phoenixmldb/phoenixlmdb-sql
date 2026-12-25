using PhoenixLmdb.Sql;

namespace PhoenixLmdb.Sql.Execution;

/// <summary>Evaluates expressions against one row, or against a group of rows for aggregates.</summary>
internal sealed class Evaluator
{
    private readonly RowScope _scope;
    private readonly object?[] _parameters;

    public Evaluator(RowScope scope, object?[] parameters)
    {
        _scope = scope;
        _parameters = parameters;
    }

    /// <param name="expression">The expression to evaluate.</param>
    /// <param name="row">The current row, or null when evaluating over a group.</param>
    /// <param name="group">The rows of an aggregate group, or null outside an aggregate context.</param>
    public object? Evaluate(Expression expression, object?[]? row, IReadOnlyList<object?[]>? group)
    {
        switch (expression)
        {
            case Literal literal:
                return literal.Value;

            case Parameter parameter:
                if (parameter.Index >= _parameters.Length)
                {
                    throw new SqlExecutionException($"Missing a value for parameter {parameter.Index + 1}");
                }

                return Values.Normalize(_parameters[parameter.Index]);

            case ColumnReference column:
                if (row is null)
                {
                    throw new SqlExecutionException(group is null
                        ? $"Column {column.Name} is not allowed here"
                        : $"Column {column.Name} must appear inside an aggregate function");
                }

                return row[_scope.Resolve(column.Table, column.Name)];

            case UnaryExpression unary:
                return EvaluateUnary(unary, row, group);

            case BinaryExpression binary:
                return EvaluateBinary(binary, row, group);

            case IsNullExpression isNull:
                return (Evaluate(isNull.Operand, row, group) is null) != isNull.Negated;

            case InExpression inExpression:
                return EvaluateIn(inExpression, row, group);

            case BetweenExpression between:
                return EvaluateBetween(between, row, group);

            case FunctionCall call:
                return EvaluateCall(call, row, group);

            case Wildcard:
                throw new SqlExecutionException("'*' is only allowed in a select list or as the argument of COUNT");

            default:
                throw new SqlExecutionException($"Unsupported expression: {expression.GetType().Name}");
        }
    }

    private object? EvaluateUnary(UnaryExpression unary, object?[]? row, IReadOnlyList<object?[]>? group)
    {
        var operand = Evaluate(unary.Operand, row, group);
        if (unary.Operator == UnaryOperator.Not)
        {
            var truth = Values.AsTruth(operand);
            return truth is null ? null : (object)!truth.Value;
        }

        return operand switch
        {
            null => null,
            long integer => (object)checked(-integer),
            double real => (object)(-real),
            _ => throw new SqlExecutionException($"Cannot negate a {Values.TypeName(operand)}"),
        };
    }

    private object? EvaluateBinary(BinaryExpression binary, object?[]? row, IReadOnlyList<object?[]>? group)
    {
        var left = Evaluate(binary.Left, row, group);
        var right = Evaluate(binary.Right, row, group);

        switch (binary.Operator)
        {
            case BinaryOperator.And:
                return Values.And(Values.AsTruth(left), Values.AsTruth(right));

            case BinaryOperator.Or:
                return Values.Or(Values.AsTruth(left), Values.AsTruth(right));

            case BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Less
                or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual:
                return Values.CompareOperator(binary.Operator, left, right);

            case BinaryOperator.Like:
                return Values.Like(left, right);

            default:
                return Values.Arithmetic(binary.Operator, left, right);
        }
    }

    private bool? EvaluateIn(InExpression inExpression, object?[]? row, IReadOnlyList<object?[]>? group)
    {
        var operand = Evaluate(inExpression.Operand, row, group);
        if (operand is null)
        {
            return null;
        }

        // Three-valued: a match is true; no match is false, unless a candidate was NULL, which makes it unknown.
        bool? found = false;
        foreach (var candidate in inExpression.Values)
        {
            var value = Evaluate(candidate, row, group);
            if (value is null)
            {
                found = null;
                continue;
            }

            if (Values.Compare(operand, value) == 0)
            {
                found = true;
                break;
            }
        }

        if (inExpression.Negated)
        {
            found = !found;
        }

        return found;
    }

    private bool? EvaluateBetween(BetweenExpression between, object?[]? row, IReadOnlyList<object?[]>? group)
    {
        var value = Evaluate(between.Operand, row, group);
        var low = Evaluate(between.Low, row, group);
        var high = Evaluate(between.High, row, group);
        if (value is null || low is null || high is null)
        {
            return null;
        }

        var inRange = Values.Compare(value, low) >= 0 && Values.Compare(value, high) <= 0;
        return between.Negated ? !inRange : inRange;
    }

    private object? EvaluateCall(FunctionCall call, object?[]? row, IReadOnlyList<object?[]>? group)
    {
        if (call.Name != "COUNT")
        {
            throw new SqlExecutionException($"Unknown function: {call.Name}");
        }

        if (group is null)
        {
            throw new SqlExecutionException("COUNT is only allowed in the select list");
        }

        if (call.Arguments.Count != 1)
        {
            throw new SqlExecutionException("COUNT takes exactly one argument");
        }

        var argument = call.Arguments[0];
        if (argument is Wildcard)
        {
            return (long)group.Count;
        }

        long count = 0;
        foreach (var member in group)
        {
            if (Evaluate(argument, member, null) is not null)
            {
                count++;
            }
        }

        return count;
    }
}
