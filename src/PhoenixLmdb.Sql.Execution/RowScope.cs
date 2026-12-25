namespace PhoenixLmdb.Sql.Execution;

/// <summary>The table that rows come from, used to resolve column references. Without a table, every column reference fails.</summary>
internal sealed class RowScope
{
    private readonly string? _alias;

    public RowScope(TableSchema? table, string? alias)
    {
        Table = table;
        _alias = alias;
    }

    public TableSchema? Table { get; }

    /// <summary>Whether <paramref name="qualifier"/> names the table or its alias.</summary>
    public bool Matches(string qualifier) =>
        Table is not null
        && (string.Equals(qualifier, Table.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(qualifier, _alias, StringComparison.OrdinalIgnoreCase));

    /// <summary>Column index for a reference such as <c>name</c> or <c>p.name</c>.</summary>
    public int Resolve(string? qualifier, string name)
    {
        if (Table is null)
        {
            throw new SqlExecutionException($"No such column: {Describe(qualifier, name)}");
        }

        if (qualifier is not null && !Matches(qualifier))
        {
            throw new SqlExecutionException($"No such table: {qualifier}");
        }

        var index = Table.IndexOf(name);
        if (index < 0)
        {
            throw new SqlExecutionException($"No such column: {Describe(qualifier, name)}");
        }

        return index;
    }

    private static string Describe(string? qualifier, string name) => qualifier is null ? name : $"{qualifier}.{name}";
}
