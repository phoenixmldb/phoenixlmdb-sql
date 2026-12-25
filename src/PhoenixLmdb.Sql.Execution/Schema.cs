namespace PhoenixLmdb.Sql.Execution;

/// <summary>The storage type of a column.</summary>
public enum ColumnType
{
    /// <summary>64-bit signed integer (INTEGER, INT, BIGINT, SMALLINT).</summary>
    BigInt,

    /// <summary>64-bit floating point (REAL, DOUBLE, FLOAT).</summary>
    Real,

    /// <summary>UTF-8 text (TEXT, VARCHAR, STRING).</summary>
    Text,

    /// <summary>True or false (BOOLEAN, BOOL).</summary>
    Boolean,
}

/// <summary>A column of a table.</summary>
public sealed record ColumnSchema(string Name, ColumnType Type, bool PrimaryKey);

/// <summary>A table: its declared name and columns in declaration order.</summary>
public sealed record TableSchema(string Name, IReadOnlyList<ColumnSchema> Columns)
{
    /// <summary>Index of the primary-key column, or -1 when rows are keyed by an internal row id.</summary>
    public int PrimaryKeyIndex
    {
        get
        {
            for (var i = 0; i < Columns.Count; i++)
            {
                if (Columns[i].PrimaryKey)
                {
                    return i;
                }
            }

            return -1;
        }
    }

    /// <summary>Index of a column by case-insensitive name, or -1.</summary>
    public int IndexOf(string name)
    {
        for (var i = 0; i < Columns.Count; i++)
        {
            if (string.Equals(Columns[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>Maps declared SQL type names to <see cref="ColumnType"/>.</summary>
internal static class ColumnTypes
{
    public static ColumnType Parse(string typeName) => typeName.ToUpperInvariant() switch
    {
        "INTEGER" or "INT" or "BIGINT" or "SMALLINT" => ColumnType.BigInt,
        "REAL" or "DOUBLE" or "FLOAT" => ColumnType.Real,
        "TEXT" or "VARCHAR" or "STRING" => ColumnType.Text,
        "BOOLEAN" or "BOOL" => ColumnType.Boolean,
        _ => throw new SqlExecutionException($"Unknown column type: {typeName}"),
    };
}
