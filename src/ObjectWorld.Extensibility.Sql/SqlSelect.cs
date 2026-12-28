using System.Data.Common;
using System.Globalization;
using System.Text;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensibility.Sql;

public enum SqlComparison { Equal, NotEqual, Less, LessOrEqual, Greater, GreaterOrEqual, StartsWith, IsNull, IsNotNull }

/// <param name="Table">0 for the first table, 1 for the first join, and so on.</param>
public sealed record SqlSelectColumn(int Table, SqlColumnInfo Column);

/// <summary>A condition on a column. With several values, one of them must match.</summary>
public sealed record SqlCondition(int Table, SqlColumnInfo Column, SqlComparison Comparison, params IReadOnlyList<SqlExactValue> Values);

/// <param name="From">The table it is joined to: 0 for the first, 1 for the first join.</param>
/// <param name="Columns">Pairs of a column of that table and a column of the joined one; all must be equal.</param>
/// <param name="Optional">Whether rows without a match stay (a left join).</param>
public sealed record SqlJoin(string Schema, string Table, int From, IReadOnlyList<(string From, string To)> Columns, bool Optional = false)
{
    /// <summary>Fixed conditions of the link, part of the join.</summary>
    public IReadOnlyList<SqlCondition> Conditions { get; init; } = [];
}

/// <summary>
/// A query made of names and values instead of text. <see cref="ToSql"/> has the dialect quote every
/// name and makes every value a parameter, so nothing a person or a database wrote becomes SQL.
/// </summary>
public sealed record SqlSelect(string Schema, string Table, IReadOnlyList<SqlSelectColumn> Columns)
{
    public IReadOnlyList<SqlJoin> Joins { get; init; } = [];
    public IReadOnlyList<SqlCondition> Conditions { get; init; } = [];
    public IReadOnlyList<(SqlSelectColumn Column, bool Descending)> OrderBy { get; init; } = [];

    /// <summary>Rows at most. There is always a limit.</summary>
    public int Limit { get; init; } = 100;

    /// <summary>Leaves out rows that repeat, which joins through several tables can give.</summary>
    public bool Distinct { get; init; }

    /// <summary>The text, and the value of each parameter by name.</summary>
    /// <remarks>It asks for one row more than <see cref="Limit"/>, to know whether there are more.</remarks>
    public (string Sql, IReadOnlyList<(string Name, SqlColumnInfo Column, object Value)> Parameters) ToSql(SqlDialect dialect)
    {
        if (Columns.Count == 0)
            throw new InvalidOperationException("The query has no columns.");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Limit);

        var parameters = new List<(string, SqlColumnInfo, object)>();
        var (select, end) = dialect.LimitRows(Distinct ? "SELECT DISTINCT" : "SELECT", Limit + 1L);
        var sql = new StringBuilder(select).Append(' ')
            .AppendJoin(", ", Columns.Select((c, i) => $"{dialect.SelectExpression(c.Column, Name(c.Table, c.Column.Name))} AS c{i.ToString(CultureInfo.InvariantCulture)}"))
            .Append("\nFROM ").Append(TableName(Schema, Table, 0));
        for (var i = 0; i < Joins.Count; i++)
        {
            var join = Joins[i];
            if (join.Columns.Count == 0 || join.From < 0 || join.From > i)
                throw new InvalidOperationException($"The join to {join.Table} has no columns, or joins a table that isn't there yet.");
            sql.Append(join.Optional ? "\nLEFT JOIN " : "\nJOIN ").Append(TableName(join.Schema, join.Table, i + 1)).Append(" ON ")
                .AppendJoin(" AND ", join.Columns.Select(c => $"{Name(join.From, c.From)} = {Name(i + 1, c.To)}").Concat(join.Conditions.Select(Condition)));
        }
        if (Conditions.Count > 0)
            sql.Append("\nWHERE ").AppendJoin(" AND ", Conditions.Select(Condition));
        if (OrderBy.Count > 0)
            sql.Append("\nORDER BY ").AppendJoin(", ", OrderBy.Select(o => Name(o.Column.Table, o.Column.Column.Name) + (o.Descending ? " DESC" : "")));
        return (sql.Append(end).ToString(), parameters);

        string TableName(string schema, string table, int index) =>
            $"{dialect.QuoteIdentifier(schema)}.{dialect.QuoteIdentifier(table)} t{index.ToString(CultureInfo.InvariantCulture)}";

        string Name(int table, string column) => table < 0 || table > Joins.Count
            ? throw new InvalidOperationException($"The column {column} belongs to a table that isn't in the query.")
            : $"t{table.ToString(CultureInfo.InvariantCulture)}.{dialect.QuoteIdentifier(column)}";

        string Condition(SqlCondition condition)
        {
            var name = Name(condition.Table, condition.Column.Name);
            if (condition.Comparison is SqlComparison.IsNull or SqlComparison.IsNotNull)
                return name + (condition.Comparison == SqlComparison.IsNull ? " IS NULL" : " IS NOT NULL");
            if (condition.Values.Count == 0)
                throw new InvalidOperationException($"The condition on {condition.Column.Name} has no value.");

            if (condition.Comparison == SqlComparison.StartsWith && dialect.KindOf(condition.Column) is not (SqlValueKind.Text or SqlValueKind.Other))
                throw new InvalidOperationException($"{condition.Column.Name} is not text, so 'starts with' doesn't apply.");

            var column = dialect.ConditionExpression(condition.Column, name);
            var all = condition.Values.Select(v => condition.Comparison == SqlComparison.StartsWith
                ? $"{column} LIKE {Parameter(condition.Column with { MaxLength = null }, LikePattern(v.Text))} ESCAPE '!'"
                : $"{column} {Operator(condition.Comparison)} {dialect.ParameterExpression(condition.Column, Parameter(condition.Column, v.Value))}");
            return condition.Values.Count == 1 ? all.Single()
                : $"({string.Join(condition.Comparison == SqlComparison.NotEqual ? " AND " : " OR ", all)})";
        }

        string Parameter(SqlColumnInfo column, object value)
        {
            var name = $"{dialect.ParameterPrefix}p{parameters.Count.ToString(CultureInfo.InvariantCulture)}";
            parameters.Add((name, column, value));
            return name;
        }
    }

    private static string LikePattern(string text) =>
        text.Replace("!", "!!", StringComparison.Ordinal).Replace("%", "!%", StringComparison.Ordinal)
            .Replace("_", "!_", StringComparison.Ordinal).Replace("[", "![", StringComparison.Ordinal) + "%";

    private static string Operator(SqlComparison comparison) => comparison switch
    {
        SqlComparison.Equal => "=",
        SqlComparison.NotEqual => "<>",
        SqlComparison.Less => "<",
        SqlComparison.LessOrEqual => "<=",
        SqlComparison.Greater => ">",
        SqlComparison.GreaterOrEqual => ">=",
        _ => throw new ArgumentOutOfRangeException(nameof(comparison)),
    };
}

/// <summary>The rows of a <see cref="SqlSelect"/>, as the driver gave them.</summary>
/// <param name="Truncated">There are more rows than the limit.</param>
public sealed record SqlRowSet(IReadOnlyList<SqlSelectColumn> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, bool Truncated)
{
    /// <summary>One value with its column, to use as a key; null for NULL.</summary>
    public SqlExactValue? Exact(int row, int column) => Rows[row][column] is { } value ? new SqlExactValue(Columns[column].Column, value) : null;

    /// <summary>The rows as world values, to show them. Not for finding rows again.</summary>
    public DataResult ToDataResult(SqlDialect dialect, TimeProvider time)
    {
        var names = SqlExecutor.UniqueColumnNames(Columns.Select(c => c.Column.Name));
        var builder = new DataResultBuilder(names.Select(n => new DataColumn(n, ValueKind.Null)), Math.Max(1, Rows.Count));
        foreach (var row in Rows)
            builder.AddRow([.. row.Select(v => v is null ? WorldValue.Null : dialect.ToWorldValue(v))]);
        return builder.Build(time.GetUtcNow());
    }

    internal static async Task<SqlRowSet> ReadAsync(SqlSelect select, DbDataReader reader, CancellationToken cancellationToken)
    {
        var rows = new List<IReadOnlyList<object?>>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (rows.Count == select.Limit)
                return new SqlRowSet(select.Columns, rows, Truncated: true);
            var row = new object?[select.Columns.Count];
            for (var i = 0; i < row.Length; i++)
                row[i] = await reader.IsDBNullAsync(i, cancellationToken).ConfigureAwait(false) ? null : reader.GetValue(i);
            rows.Add(row);
        }
        return new SqlRowSet(select.Columns, rows, Truncated: false);
    }
}
