namespace PhoenixLmdb.Sql;

/// <summary>A syntax error in SQL text.</summary>
public sealed class SqlParseException : Exception
{
    /// <summary>Creates an error at <paramref name="position"/>.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="position">Zero-based offset into the SQL text.</param>
    public SqlParseException(string message, int position)
        : base($"{message} (at position {position})")
    {
        Position = position;
    }

    /// <summary>Zero-based offset into the SQL text where the error was found.</summary>
    public int Position { get; }
}
