namespace PhoenixLmdb.Sql.Execution;

/// <summary>
/// The outcome of a statement. Queries fill <see cref="Columns"/> and <see cref="Rows"/>; writes fill <see cref="RowsAffected"/>.
/// </summary>
/// <param name="Columns">Output column names, in order. Empty for statements that return no rows.</param>
/// <param name="Rows">Output rows. Each row's values are null, bool, long, double or string.</param>
/// <param name="RowsAffected">Rows inserted, updated or deleted. Zero for queries and DDL.</param>
public sealed record SqlResult(IReadOnlyList<string> Columns, IReadOnlyList<object?[]> Rows, int RowsAffected)
{
    internal static SqlResult Affected(int count) => new([], [], count);
}
