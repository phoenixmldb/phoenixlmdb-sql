using PhoenixLmdb.Sql;

namespace PhoenixLmdb.Sql.Execution;

public sealed partial class SqlDatabase
{
    /// <summary>One output column: its expression, its name in the result, and the alias if one was written.</summary>
    private sealed record OutputColumn(Expression Expression, string Name, string? Alias);

    private SqlResult ExecuteSelect(SelectStatement select, object?[] args)
    {
        // Resolve and check everything before reading any rows.
        TableSchema? table = null;
        if (select.From is { } from)
        {
            table = RequireTable(from.Name);
        }

        var scope = new RowScope(table, select.From?.Alias);
        var outputs = ExpandSelectList(select.Items, scope);
        foreach (var output in outputs)
        {
            ExpressionValidator.Validate(output.Expression, scope, args.Length, allowAggregate: true);
        }

        var where = select.Where;
        if (where is not null)
        {
            ExpressionValidator.Validate(where, scope, args.Length, allowAggregate: false);
        }

        var orderTerms = select.OrderBy
            .Select(term => (Expr: ResolveOrderExpression(term.Expression, outputs), term.Descending))
            .ToList();
        foreach (var term in orderTerms)
        {
            ExpressionValidator.Validate(term.Expr, scope, args.Length, allowAggregate: false);
        }

        var rows = new List<object?[]>();
        if (table is not null)
        {
            var database = OpenDataDatabase(table);
            using var tx = _engine.BeginTransaction(KvTransactionMode.Read);
            rows.AddRange(ReadRows(tx, database, table).Select(stored => stored.Row));
        }
        else
        {
            rows.Add([]); // SELECT without FROM evaluates its list once.
        }

        var evaluator = new Evaluator(scope, args);
        var filtered = rows.Where(row => Matches(where, row, evaluator)).ToList();
        var names = outputs.Select(o => o.Name).ToList();

        if (outputs.Any(o => ContainsAggregate(o.Expression)))
        {
            // One output row for the whole filtered input. ORDER BY has nothing to order.
            var aggregateRow = outputs.Select(o => evaluator.Evaluate(o.Expression, null, filtered)).ToArray();
            return new SqlResult(names, Page([aggregateRow], select.Offset, select.Limit), 0);
        }

        var produced = new List<(object?[] Output, object?[] SortKey)>(filtered.Count);
        foreach (var row in filtered)
        {
            var output = outputs.Select(o => evaluator.Evaluate(o.Expression, row, null)).ToArray();
            var sortKey = orderTerms.Select(t => evaluator.Evaluate(t.Expr, row, null)).ToArray();
            produced.Add((output, sortKey));
        }

        IEnumerable<object?[]> ordered = produced.Select(p => p.Output);
        if (orderTerms.Count > 0)
        {
            var comparer = new SortKeyComparer(orderTerms.Select(t => t.Descending).ToArray());
            ordered = produced.OrderBy(p => p.SortKey, comparer).Select(p => p.Output);
        }

        return new SqlResult(names, Page(ordered, select.Offset, select.Limit), 0);
    }

    private static List<OutputColumn> ExpandSelectList(IReadOnlyList<SelectItem> items, RowScope scope)
    {
        var outputs = new List<OutputColumn>();
        for (var position = 0; position < items.Count; position++)
        {
            var item = items[position];
            if (item.Expression is Wildcard wildcard)
            {
                if (scope.Table is null)
                {
                    throw new SqlExecutionException("SELECT * needs a FROM clause");
                }

                if (wildcard.Table is { } qualifier && !scope.Matches(qualifier))
                {
                    throw new SqlExecutionException($"No such table: {qualifier}");
                }

                foreach (var column in scope.Table.Columns)
                {
                    outputs.Add(new OutputColumn(new ColumnReference(wildcard.Table, column.Name), column.Name, null));
                }

                continue;
            }

            var name = item.Alias
                ?? (item.Expression is ColumnReference reference ? reference.Name : $"column{position + 1}");
            outputs.Add(new OutputColumn(item.Expression, name, item.Alias));
        }

        return outputs;
    }

    /// <summary>In ORDER BY, a bare name that matches an output alias refers to that output column.</summary>
    private static Expression ResolveOrderExpression(Expression expression, IReadOnlyList<OutputColumn> outputs)
    {
        if (expression is ColumnReference { Table: null } reference)
        {
            foreach (var output in outputs)
            {
                if (output.Alias is not null && string.Equals(output.Alias, reference.Name, StringComparison.OrdinalIgnoreCase))
                {
                    return output.Expression;
                }
            }
        }

        return expression;
    }

    private static bool ContainsAggregate(Expression expression) => expression switch
    {
        FunctionCall call => call.Name == "COUNT" || call.Arguments.Any(ContainsAggregate),
        UnaryExpression unary => ContainsAggregate(unary.Operand),
        BinaryExpression binary => ContainsAggregate(binary.Left) || ContainsAggregate(binary.Right),
        IsNullExpression isNull => ContainsAggregate(isNull.Operand),
        InExpression inExpression => ContainsAggregate(inExpression.Operand) || inExpression.Values.Any(ContainsAggregate),
        BetweenExpression between => ContainsAggregate(between.Operand)
            || ContainsAggregate(between.Low)
            || ContainsAggregate(between.High),
        _ => false,
    };

    private static List<object?[]> Page(IEnumerable<object?[]> rows, long? offset, long? limit)
    {
        IEnumerable<object?[]> paged = rows.Skip(ToInt(offset ?? 0));
        if (limit is { } max)
        {
            paged = paged.Take(ToInt(max));
        }

        return paged.ToList();
    }

    private static int ToInt(long value) => (int)Math.Min(value, int.MaxValue);

    /// <summary>Orders sort keys column by column. Ascending puts NULL first; descending reverses that, so NULL goes last.</summary>
    private sealed class SortKeyComparer : IComparer<object?[]>
    {
        private readonly bool[] _descending;

        public SortKeyComparer(bool[] descending)
        {
            _descending = descending;
        }

        public int Compare(object?[]? x, object?[]? y)
        {
            for (var i = 0; i < _descending.Length; i++)
            {
                var a = x![i];
                var b = y![i];
                var c = a is null || b is null
                    ? (a is null ? 0 : 1) - (b is null ? 0 : 1)
                    : Values.Compare(a, b);
                if (c != 0)
                {
                    return _descending[i] ? -c : c;
                }
            }

            return 0;
        }
    }
}
