// Round 33: config-level types that stayed in core Cognify (the options
// DTOs in MindConfig reference them), declared under their original
// namespace so existing code keeps compiling. The code EXECUTION backend
// lives in Cognify.Extension.Addons; these shared types are core.
using System.Text.RegularExpressions;

namespace Cognify.Code;

public enum SqlDialect
{
    /// <summary>PostgreSQL (also the default for generic SQL).</summary>
    Postgres,
    /// <summary>MySQL / MariaDB.</summary>
    MySql,
    /// <summary>SQLite.</summary>
    Sqlite,
    /// <summary>Microsoft SQL Server (T-SQL).</summary>
    SqlServer,
    /// <summary>Oracle (12c and later).</summary>
    Oracle
}

public static class SqlDialects
{
    private static readonly Regex SqlServerWords = new(@"\b(sql\s*server|mssql|t\s*-?\s*sql|transact)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex MySqlWords = new(@"\b(mysql|maria\s?db)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SqliteWords = new(@"\bsqlite\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex OracleWords = new(@"\b(oracle|pl\s*/?\s*sql)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Every engine name a request may mention (also PostgreSQL); removed before an identifier is derived.</summary>
    public static readonly Regex EngineWords = new(
        @"\b(sql\s*server|mssql|t\s*-?\s*sql|transact|mysql|maria\s?db|sqlite|oracle|pl\s*/?\s*sql|postgres(?:ql)?)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Detects the dialect a description asks for; <paramref name="fallback"/> when it does not say.</summary>
    public static SqlDialect Infer(string? description, SqlDialect fallback = SqlDialect.Postgres)
    {
        if (string.IsNullOrWhiteSpace(description)) return fallback;
        if (SqlServerWords.IsMatch(description)) return SqlDialect.SqlServer;
        if (MySqlWords.IsMatch(description)) return SqlDialect.MySql;
        if (SqliteWords.IsMatch(description)) return SqlDialect.Sqlite;
        if (OracleWords.IsMatch(description)) return SqlDialect.Oracle;
        return fallback;
    }

    /// <summary>Condition that keeps rows from the last <paramref name="days"/> days.</summary>
    public static string SinceDays(SqlDialect dialect, string column, int days) => dialect switch
    {
        SqlDialect.MySql => $"{column} >= NOW() - INTERVAL {days} DAY",
        SqlDialect.Sqlite => $"{column} >= DATE('now', '-{days} days')",
        SqlDialect.SqlServer => $"{column} >= DATEADD(DAY, -{days}, CAST(GETDATE() AS date))",
        SqlDialect.Oracle => $"{column} >= SYSDATE - {days}",
        _ => $"{column} >= CURRENT_DATE - INTERVAL '{days} days'",
    };

    /// <summary>The SELECT list for a limited query (TOP goes up front in T-SQL).</summary>
    public static string SelectList(SqlDialect dialect, string columns, int? limit) => dialect switch
    {
        SqlDialect.SqlServer when limit is > 0 => $"SELECT TOP ({limit}) {columns}",
        _ => $"SELECT {columns}",
    };

    /// <summary>The row-limit clause that follows the ORDER BY (empty for T-SQL, which uses TOP).</summary>
    public static string LimitClause(SqlDialect dialect, int? limit)
    {
        if (limit is not > 0) return "";
        return dialect switch
        {
            SqlDialect.SqlServer => "",
            SqlDialect.Oracle => $"FETCH FIRST {limit} ROWS ONLY",
            _ => $"LIMIT {limit}",
        };
    }

    /// <summary>Quotes an identifier the way the dialect expects (plain when it needs no quoting).</summary>
    public static string QuoteIdentifier(SqlDialect dialect, string identifier)
    {
        var safe = new string(identifier.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        return safe.Length == 0 || char.IsDigit(safe[0]) ? Quote(dialect, "t_" + safe) : Quote(dialect, safe);
    }

    private static string Quote(SqlDialect dialect, string identifier) => dialect switch
    {
        SqlDialect.MySql => $"`{identifier}`",
        SqlDialect.SqlServer => $"[{identifier}]",
        _ => identifier,
    };
}
