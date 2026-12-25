using PhoenixLmdb.Sql;

namespace PhoenixLmdb.Sql.Execution;

/// <summary>
/// Checks an expression before any row is read: column names, parameter numbers, function names and the
/// placement of aggregates. Without this, a bad name on an empty table would never be reported.
/// </summary>
internal static class ExpressionValidator
{
    /// <param name="expression">The expression to check.</param>
    /// <param name="scope">The table whose columns may be referenced.</param>
    /// <param name="parameterCount">How many parameter values were supplied.</param>
    /// <param name="allowAggregate">Whether COUNT is allowed here (the select list only).</param>
    public static void Validate(Expression expression, RowScope scope, int parameterCount, bool allowAggregate)
    {
        switch (expression)
        {
            case Literal:
                return;

            case Parameter parameter:
                if (parameter.Index >= parameterCount)
                {
                    throw new SqlExecutionException($"Missing a value for parameter {parameter.Index + 1}");
                }

                return;

            case ColumnReference column:
                scope.Resolve(column.Table, column.Name);
                return;

            case Wildcard:
                throw new SqlExecutionException("'*' is only allowed in a select list or as the argument of COUNT");

            case UnaryExpression unary:
                Validate(unary.Operand, scope, parameterCount, allowAggregate);
                return;

            case BinaryExpression binary:
                Validate(binary.Left, scope, parameterCount, allowAggregate);
                Validate(binary.Right, scope, parameterCount, allowAggregate);
                return;

            case IsNullExpression isNull:
                Validate(isNull.Operand, scope, parameterCount, allowAggregate);
                return;

            case InExpression inExpression:
                Validate(inExpression.Operand, scope, parameterCount, allowAggregate);
                foreach (var value in inExpression.Values)
                {
                    Validate(value, scope, parameterCount, allowAggregate);
                }

                return;

            case BetweenExpression between:
                Validate(between.Operand, scope, parameterCount, allowAggregate);
                Validate(between.Low, scope, parameterCount, allowAggregate);
                Validate(between.High, scope, parameterCount, allowAggregate);
                return;

            case FunctionCall call:
                if (call.Name != "COUNT")
                {
                    throw new SqlExecutionException($"Unknown function: {call.Name}");
                }

                if (!allowAggregate)
                {
                    throw new SqlExecutionException("COUNT is only allowed in the select list");
                }

                if (call.Arguments.Count != 1)
                {
                    throw new SqlExecutionException("COUNT takes exactly one argument");
                }

                if (call.Arguments[0] is not Wildcard)
                {
                    Validate(call.Arguments[0], scope, parameterCount, allowAggregate: false);
                }

                return;

            default:
                throw new SqlExecutionException($"Unsupported expression: {expression.GetType().Name}");
        }
    }
}
