using PhoenixLmdb.Sql;

namespace PhoenixLmdb.Sql.Execution;

/// <summary>
/// Runtime value rules. A value is null, <see cref="bool"/>, <see cref="long"/>, <see cref="double"/> or <see cref="string"/>.
/// NULL follows SQL three-valued logic: comparisons and arithmetic with NULL give NULL.
/// </summary>
internal static class Values
{
    public static object? Normalize(object? value) => value switch
    {
        null => null,
        bool or long or double or string => value,
        int i => (long)i,
        float f => (double)f,
        _ => throw new SqlExecutionException($"Unsupported parameter type: {value.GetType().Name}"),
    };

    /// <summary>Checks that a value fits a column of <paramref name="type"/>, widening integers to reals.</summary>
    public static object? Coerce(object? value, ColumnType type, string column)
    {
        value = Normalize(value);
        if (value is null)
        {
            return null;
        }

        return (type, value) switch
        {
            (ColumnType.BigInt, long) => value,
            (ColumnType.Real, double) => value,
            (ColumnType.Real, long integer) => (object)(double)integer,
            (ColumnType.Text, string) => value,
            (ColumnType.Boolean, bool) => value,
            _ => throw new SqlExecutionException($"Column {column} is {type}; cannot store a {TypeName(value)} there"),
        };
    }

    public static bool? AsTruth(object? value) => value switch
    {
        null => null,
        bool boolean => boolean,
        _ => throw new SqlExecutionException($"Expected a boolean but found {TypeName(value)}"),
    };

    public static bool? And(bool? left, bool? right)
    {
        if (left == false || right == false)
        {
            return false;
        }

        return left is null || right is null ? null : true;
    }

    public static bool? Or(bool? left, bool? right)
    {
        if (left == true || right == true)
        {
            return true;
        }

        return left is null || right is null ? null : false;
    }

    /// <summary>Orders two non-null values. Integers and reals compare numerically; other types must match.</summary>
    public static int Compare(object left, object right)
    {
        if (left is long a && right is long b)
        {
            return a.CompareTo(b);
        }

        if (IsNumber(left) && IsNumber(right))
        {
            return ToDouble(left).CompareTo(ToDouble(right));
        }

        if (left is string s && right is string t)
        {
            return string.CompareOrdinal(s, t);
        }

        if (left is bool x && right is bool y)
        {
            return x.CompareTo(y);
        }

        throw new SqlExecutionException($"Cannot compare {TypeName(left)} with {TypeName(right)}");
    }

    public static object? CompareOperator(BinaryOperator op, object? left, object? right)
    {
        if (left is null || right is null)
        {
            return null;
        }

        var c = Compare(left, right);
        return op switch
        {
            BinaryOperator.Equal => c == 0,
            BinaryOperator.NotEqual => c != 0,
            BinaryOperator.Less => c < 0,
            BinaryOperator.LessOrEqual => c <= 0,
            BinaryOperator.Greater => c > 0,
            _ => c >= 0,
        };
    }

    public static object? Arithmetic(BinaryOperator op, object? left, object? right)
    {
        if (left is null || right is null)
        {
            return null;
        }

        if (left is long a && right is long b)
        {
            return op switch
            {
                BinaryOperator.Add => checked(a + b),
                BinaryOperator.Subtract => checked(a - b),
                BinaryOperator.Multiply => checked(a * b),
                BinaryOperator.Divide => b == 0 ? throw DivisionByZero() : a / b,
                _ => b == 0 ? throw DivisionByZero() : a % b,
            };
        }

        if (IsNumber(left) && IsNumber(right))
        {
            var x = ToDouble(left);
            var y = ToDouble(right);
            return op switch
            {
                BinaryOperator.Add => x + y,
                BinaryOperator.Subtract => x - y,
                BinaryOperator.Multiply => x * y,
                BinaryOperator.Divide => y == 0 ? throw DivisionByZero() : x / y,
                _ => y == 0 ? throw DivisionByZero() : x % y,
            };
        }

        throw new SqlExecutionException($"Cannot apply {op} to {TypeName(left)} and {TypeName(right)}");
    }

    /// <summary>SQL LIKE: <c>%</c> matches any run of characters, <c>_</c> matches one. Case-sensitive, no escape character.</summary>
    public static object? Like(object? value, object? pattern)
    {
        if (value is null || pattern is null)
        {
            return null;
        }

        if (value is not string text || pattern is not string p)
        {
            throw new SqlExecutionException("LIKE needs text on both sides");
        }

        return LikeMatches(text, p);
    }

    public static string TypeName(object? value) => value switch
    {
        null => "NULL",
        bool => "BOOLEAN",
        long => "INTEGER",
        double => "REAL",
        string => "TEXT",
        _ => value.GetType().Name,
    };

    private static bool IsNumber(object value) => value is long or double;

    private static double ToDouble(object value) => value is long integer ? integer : (double)value;

    private static SqlExecutionException DivisionByZero() => new("Division by zero");

    // Iterative wildcard match with single-level backtracking to the last '%'. Linear in practice.
    private static bool LikeMatches(string text, string pattern)
    {
        var t = 0;
        var p = 0;
        var starP = -1;
        var starT = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && pattern[p] == '%')
            {
                starP = p++;
                starT = t;
            }
            else if (p < pattern.Length && (pattern[p] == '_' || pattern[p] == text[t]))
            {
                t++;
                p++;
            }
            else if (starP >= 0)
            {
                p = starP + 1;
                t = ++starT;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '%')
        {
            p++;
        }

        return p == pattern.Length;
    }
}
