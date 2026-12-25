namespace PhoenixLmdb.Sql.Execution;

/// <summary>A statement that parsed correctly but cannot be executed: unknown table or column, type mismatch, duplicate key, and so on.</summary>
public sealed class SqlExecutionException : Exception
{
    /// <summary>Creates an execution error.</summary>
    public SqlExecutionException(string message)
        : base(message)
    {
    }
}
