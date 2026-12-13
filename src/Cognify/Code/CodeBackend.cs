using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cognify.Code;

/// <summary>
/// What kind of code was requested, guessed from the natural-language intent.
/// </summary>
public enum CodeRequestKind
{
    /// <summary>An ordinary class with fields and a method.</summary>
    Class,
    /// <summary>A single function or method.</summary>
    Function,
    /// <summary>A loop over a collection.</summary>
    Loop,
    /// <summary>A SQL query.</summary>
    Query,
    /// <summary>A REST/HTTP endpoint sketch.</summary>
    Endpoint,
    /// <summary>Anything else — a generic scaffold.</summary>
    Generic
}

/// <summary>SQL flavor a generated query is written for.</summary>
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

/// <summary>A request to generate code.</summary>
/// <param name="Description">What the code should do, in plain language.</param>
/// <param name="Kind">The kind of code to generate.</param>
/// <param name="Language">Target language ("csharp", "python", "javascript", "typescript", "sql").</param>
/// <param name="Name">Suggested identifier name (may be empty — then derived).</param>
public sealed record CodeRequest(string Description, CodeRequestKind Kind, string Language, string Name = "");

/// <summary>The generated code plus metadata.</summary>
public sealed class CodeResult
{
    /// <summary>The code itself.</summary>
    public string Source { get; internal set; } = string.Empty;

    /// <summary>Language of the generated code.</summary>
    public string Language { get; internal set; } = "csharp";

    /// <summary>Kind of scaffold produced.</summary>
    public CodeRequestKind Kind { get; internal set; }

    /// <summary>Notes about what was generated (todo points, caveats).</summary>
    public IReadOnlyList<string> Notes { get; internal set; } = Array.Empty<string>();
}

/// <summary>
/// Pluggable code-generation backend. Implement this to wire in a real code
/// model (an LLM API); the built-in one emits clean templates.
/// </summary>
public interface ICodeBackend
{
    /// <summary>Generates code for a request.</summary>
    CodeResult Generate(CodeRequest request);
}

/// <summary>Language names, aliases and dialect helpers shared by the code tools.</summary>
public static class CodeLanguages
{
    /// <summary>Canonical name for a language alias ("c#" → "csharp"); unknown names come back lower-cased.</summary>
    public static string Normalize(string? language)
    {
        var name = (language ?? "").Trim().ToLowerInvariant().Replace(" ", "").Replace("-", "");
        return name switch
        {
            "c#" or "csharp" or "cs" => "csharp",
            "py" or "python" or "python3" => "python",
            "js" or "javascript" or "node" or "ecmascript" => "javascript",
            "ts" or "typescript" => "typescript",
            "postgres" or "postgresql" or "mysql" or "sqlite" or "plsql" => "sql",
            _ => name,
        };
    }

    /// <summary>True for the languages the template backend scaffolds natively.</summary>
    public static bool IsSupported(string? language) => Normalize(language) switch
    {
        "csharp" or "python" or "javascript" or "typescript" or "sql" => true,
        _ => false,
    };

    /// <summary>Usual file extension for a language (".cs", ".py", ...; ".txt" when unknown).</summary>
    public static string Extension(string? language) => Normalize(language) switch
    {
        "csharp" => ".cs",
        "python" => ".py",
        "javascript" => ".js",
        "typescript" => ".ts",
        "sql" => ".sql",
        "java" => ".java",
        "go" => ".go",
        "rust" => ".rs",
        "cpp" or "c++" or "c" => ".cpp",
        "ruby" => ".rb",
        "php" => ".php",
        "bash" or "shell" => ".sh",
        "html" => ".html",
        "css" => ".css",
        "json" => ".json",
        "yaml" => ".yaml",
        _ => ".txt",
    };

    /// <summary>Display name ("C#" rather than "csharp").</summary>
    public static string DisplayName(string? language) => Normalize(language) switch
    {
        "csharp" => "C#",
        "javascript" => "JavaScript",
        "typescript" => "TypeScript",
        "go" => "Go",
        "rust" => "Rust",
        "cpp" => "C++",
        _ => Normalize(language) switch
        {
            "" => "unknown",
            var other => char.ToUpperInvariant(other[0]) + other[1..],
        },
    };

    /// <summary>Languages whose lines are commented with '#' (everywhere, not just directives).</summary>
    public static bool UsesHashComments(string language) => language switch
    {
        "python" or "ruby" or "bash" or "shell" or "yaml" or "toml" or "r" or "make" or "perl" => true,
        _ => false,
    };
}

/// <summary>SQL fragments for the supported dialects.</summary>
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

/// <summary>
/// Template-based code generation: real, compilable-in-spirit scaffolds for
/// the common intents (class, function, loop, SQL query, endpoint) in C#,
/// Python, JavaScript, TypeScript and SQL (five dialects). Every scaffold
/// includes doc comments and a note that it is a starting point.
/// </summary>
public sealed class TemplateCodeBackend : ICodeBackend
{
    /// <inheritdoc />
    public CodeResult Generate(CodeRequest request)
    {
        var language = CodeLanguages.Normalize(request.Language);
        var dialect = SqlDialects.Infer(request.Description, SqlDialect);
        var description = string.IsNullOrWhiteSpace(request.Description) ? "the task" : request.Description.Trim();
        // The engine named in the request selects the dialect, not the identifier.
        var nameSource = SqlDialects.EngineWords.Replace(description, " ");
        var name = Identifier(request.Name, nameSource, request.Kind, language);
        var request2 = request with { Language = language, Name = name };

        return language switch
        {
            "python" => GeneratePython(request2, description),
            "javascript" => GenerateJavaScript(request2, description),
            "typescript" => GenerateTypeScript(request2, description),
            "sql" => GenerateSql(request2, description, dialect),
            _ => GenerateCSharp(request2, description, language),
        };
    }

    // ------------------------------------------------------------------
    // C#
    // ------------------------------------------------------------------

    private CodeResult GenerateCSharp(CodeRequest request, string description, string requestedLanguage)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"// Generated by Cognify — {request.Kind} scaffold for: {Comment(description, "//")}");
        sb.AppendLine("using System;");
        if (request.Kind is CodeRequestKind.Loop) sb.AppendLine("using System.Collections.Generic;");
        if (request.Kind is CodeRequestKind.Endpoint)
        {
            sb.AppendLine("// Needs a web project: add <FrameworkReference Include=\"Microsoft.AspNetCore.App\" />.");
            sb.AppendLine("using Microsoft.AspNetCore.Builder;");
            sb.AppendLine("using Microsoft.AspNetCore.Http;");
        }
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(Namespace))
            sb.AppendLine($"namespace {Namespace.Trim()};").AppendLine();

        string summary = Summary(description);
        switch (request.Kind)
        {
            case CodeRequestKind.Function:
                sb.AppendLine("/// <summary>");
                sb.AppendLine($"/// {summary}");
                sb.AppendLine("/// </summary>");
                sb.AppendLine($"public static class {request.Name}Extensions");
                sb.AppendLine("{");
                sb.AppendLine("    /// <summary>");
                sb.AppendLine($"    /// {summary}");
                sb.AppendLine("    /// </summary>");
                sb.AppendLine($"    public static double {request.Name}(this double[] values)");
                sb.AppendLine("    {");
                sb.AppendLine("        if (values is null || values.Length == 0)");
                sb.AppendLine("            throw new ArgumentException(\"Need at least one value.\", nameof(values));");
                sb.AppendLine();
                sb.AppendLine("        // TODO: implement the actual logic");
                sb.AppendLine("        double sum = 0;");
                sb.AppendLine("        foreach (var v in values) sum += v;");
                sb.AppendLine("        return sum / values.Length;");
                sb.AppendLine("    }");
                sb.AppendLine("}");
                break;

            case CodeRequestKind.Loop:
                sb.AppendLine("/// <summary>Processes every item in the collection.</summary>");
                sb.AppendLine($"public static class {request.Name}Runner");
                sb.AppendLine("{");
                sb.AppendLine("    /// <summary>");
                sb.AppendLine($"    /// {summary}");
                sb.AppendLine("    /// </summary>");
                sb.AppendLine($"    public static void {request.Name}(IEnumerable<string> items)");
                sb.AppendLine("    {");
                sb.AppendLine("        foreach (var item in items)");
                sb.AppendLine("        {");
                sb.AppendLine("            // TODO: process each item");
                sb.AppendLine("            Console.WriteLine(item);");
                sb.AppendLine("        }");
                sb.AppendLine("    }");
                sb.AppendLine("}");
                break;

            case CodeRequestKind.Endpoint:
                sb.AppendLine("/// <summary>Maps a minimal HTTP endpoint.</summary>");
                sb.AppendLine($"public static class {request.Name}Endpoint");
                sb.AppendLine("{");
                sb.AppendLine("    /// <summary>");
                sb.AppendLine($"    /// {summary}");
                sb.AppendLine("    /// </summary>");
                sb.AppendLine("    public static void Map(WebApplication app)");
                sb.AppendLine("    {");
                sb.AppendLine($"        app.MapGet(\"/{request.Name.ToLowerInvariant()}\", () =>");
                sb.AppendLine("        {");
                sb.AppendLine($"            // TODO: {summary}");
                sb.AppendLine("            return Results.Ok(new { status = \"ok\" });");
                sb.AppendLine("        });");
                sb.AppendLine("    }");
                sb.AppendLine("}");
                break;

            case CodeRequestKind.Class:
            default:
                sb.AppendLine("/// <summary>");
                sb.AppendLine($"/// {summary}");
                sb.AppendLine("/// </summary>");
                sb.AppendLine($"public sealed class {request.Name}");
                sb.AppendLine("{");
                sb.AppendLine("    /// <summary>Creates a new instance.</summary>");
                sb.AppendLine($"    public {request.Name}() {{ }}");
                sb.AppendLine();
                sb.AppendLine("    /// <summary>Returns the name of this type.</summary>");
                sb.AppendLine($"    public override string ToString() => nameof({request.Name});");
                sb.AppendLine();
                sb.AppendLine("    // TODO: add fields, properties and behavior");
                sb.AppendLine("}");
                break;
        }

        var notes = new List<string> { "This is a scaffold — replace the TODOs with real logic." };
        if (CodeLanguages.Normalize(requestedLanguage) != "csharp" && !CodeLanguages.IsSupported(requestedLanguage))
            notes.Add($"No {CodeLanguages.DisplayName(requestedLanguage)} template yet — a C# scaffold is shown instead.");
        return Result(sb, "csharp", request.Kind, notes);
    }

    // ------------------------------------------------------------------
    // Python
    // ------------------------------------------------------------------

    private CodeResult GeneratePython(CodeRequest request, string description)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Generated by Cognify — {request.Kind} scaffold for: {Comment(description, "#")}");
        sb.AppendLine();
        string doc = Comment(description, "\"\"\"");
        if (request.Kind == CodeRequestKind.Class)
        {
            sb.AppendLine($"class {request.Name}:");
            sb.AppendLine($"    \"\"\"{doc}\"\"\"");
            sb.AppendLine();
            sb.AppendLine("    def __init__(self) -> None:");
            sb.AppendLine("        # TODO: add state");
            sb.AppendLine("        pass");
            sb.AppendLine();
            sb.AppendLine("    def describe(self) -> str:");
            sb.AppendLine($"        \"\"\"{doc}\"\"\"");
            sb.AppendLine("        return type(self).__name__");
        }
        else if (request.Kind == CodeRequestKind.Loop)
        {
            sb.AppendLine($"def {request.Name}(items):");
            sb.AppendLine($"    \"\"\"{doc}\"\"\"");
            sb.AppendLine("    # TODO: process each item");
            sb.AppendLine("    for item in items:");
            sb.AppendLine("        print(item)");
        }
        else
        {
            sb.AppendLine($"def {request.Name}(items):");
            sb.AppendLine($"    \"\"\"{doc}\"\"\"");
            sb.AppendLine("    # TODO: implement the actual logic");
            sb.AppendLine("    results = []");
            sb.AppendLine("    for item in items:");
            sb.AppendLine("        results.append(item)");
            sb.AppendLine("    return results");
        }
        return Result(sb, "python", request.Kind);
    }

    // ------------------------------------------------------------------
    // JavaScript / TypeScript
    // ------------------------------------------------------------------

    private CodeResult GenerateJavaScript(CodeRequest request, string description)
    {
        var name = request.Name;
        var sb = new StringBuilder();
        sb.AppendLine($"// Generated by Cognify — {request.Kind} scaffold for: {Comment(description, "//")}");
        sb.AppendLine();
        if (request.Kind == CodeRequestKind.Class)
        {
            sb.AppendLine($"/** {Comment(description, "*/")} */");
            sb.AppendLine($"class {name} {{");
            sb.AppendLine("  constructor() {");
            sb.AppendLine("    // TODO: add state");
            sb.AppendLine("  }");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine($"module.exports = {{ {name} }};");
        }
        else if (request.Kind == CodeRequestKind.Loop)
        {
            sb.AppendLine($"/** {Comment(description, "*/")} @param {{string[]}} items */");
            sb.AppendLine($"function {name}(items) {{");
            sb.AppendLine("  // TODO: process each item");
            sb.AppendLine("  for (const item of items) {");
            sb.AppendLine("    console.log(item);");
            sb.AppendLine("  }");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine($"module.exports = {{ {name} }};");
        }
        else
        {
            sb.AppendLine($"/** {Comment(description, "*/")}");
            sb.AppendLine(" * @param {string[]} items");
            sb.AppendLine(" * @returns {string[]}");
            sb.AppendLine(" */");
            sb.AppendLine($"function {name}(items) {{");
            sb.AppendLine("  // TODO: implement the actual logic");
            sb.AppendLine("  return items.map((item) => item);");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine($"module.exports = {{ {name} }};");
        }
        return Result(sb, "javascript", request.Kind);
    }

    private CodeResult GenerateTypeScript(CodeRequest request, string description)
    {
        var name = request.Name;
        var doc = Comment(description, "*/");
        var sb = new StringBuilder();
        sb.AppendLine($"// Generated by Cognify — {request.Kind} scaffold for: {doc}");
        sb.AppendLine();
        if (request.Kind == CodeRequestKind.Class)
        {
            sb.AppendLine($"/** {doc} */");
            sb.AppendLine($"export class {name} {{");
            sb.AppendLine("  constructor() {");
            sb.AppendLine("    // TODO: add state");
            sb.AppendLine("  }");
            sb.AppendLine("}");
        }
        else if (request.Kind == CodeRequestKind.Loop)
        {
            sb.AppendLine($"/** {doc} @param items the items to process */");
            sb.AppendLine($"export function {name}(items: string[]): void {{");
            sb.AppendLine("  // TODO: process each item");
            sb.AppendLine("  for (const item of items) {");
            sb.AppendLine("    console.log(item);");
            sb.AppendLine("  }");
            sb.AppendLine("}");
        }
        else
        {
            sb.AppendLine($"/** {doc}");
            sb.AppendLine(" * @param items the items to process");
            sb.AppendLine(" * @returns the processed items");
            sb.AppendLine(" */");
            sb.AppendLine($"export function {name}(items: string[]): string[] {{");
            sb.AppendLine("  // TODO: implement the actual logic");
            sb.AppendLine("  return items.map((item) => item);");
            sb.AppendLine("}");
        }
        return Result(sb, "typescript", request.Kind);
    }

    // ------------------------------------------------------------------
    // SQL
    // ------------------------------------------------------------------

    private CodeResult GenerateSql(CodeRequest request, string description, SqlDialect dialect)
    {
        string table = SqlDialects.QuoteIdentifier(dialect, request.Name.ToLowerInvariant());
        const string column = "created_at";
        var sb = new StringBuilder();
        sb.AppendLine($"-- Generated by Cognify — query scaffold for: {Comment(description, "--")} ({DialectName(dialect)})");
        sb.AppendLine($"{SqlDialects.SelectList(dialect, "*", 100)}   -- TODO: pick real columns");
        sb.AppendLine($"FROM {table}");
        sb.AppendLine($"WHERE {SqlDialects.SinceDays(dialect, column, 7)}   -- TODO: pick a real filter");
        sb.AppendLine($"ORDER BY {column} DESC");
        string limit = SqlDialects.LimitClause(dialect, 100);
        if (limit.Length > 0) sb.AppendLine(limit);
        sb.AppendLine(";");
        return Result(sb, "sql", CodeRequestKind.Query, new[]
        {
            $"Written for {DialectName(dialect)}; set CodeOptions.SqlDialect or name the engine in the request to change it.",
            "Adjust the table name, columns and filters to your schema.",
        });
    }

    // ------------------------------------------------------------------
    // Shared helpers
    // ------------------------------------------------------------------

    private static CodeResult Result(StringBuilder sb, string language, CodeRequestKind kind, IReadOnlyList<string>? notes = null) =>
        new()
        {
            Source = sb.ToString(),
            Language = language,
            Kind = kind,
            Notes = notes ?? new[] { "This is a scaffold — replace the TODOs with real logic." },
        };

    private static string DialectName(SqlDialect dialect) => dialect switch
    {
        SqlDialect.MySql => "MySQL",
        SqlDialect.Sqlite => "SQLite",
        SqlDialect.SqlServer => "SQL Server",
        SqlDialect.Oracle => "Oracle",
        _ => "PostgreSQL",
    };

    /// <summary>Summary text on one line (XML doc comments and Python docstrings are single-line here).</summary>
    private static string Summary(string description) => Comment(description, "///");

    /// <summary>Makes a description safe to embed in a comment: one line, no comment terminators.</summary>
    internal static string Comment(string text, string style)
    {
        var oneLine = text.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
        oneLine = oneLine.Replace("*/", "* /");
        return style switch
        {
            "\"\"\"" => oneLine.Replace("\"\"\"", "'''").Replace("\\", "\\\\"),
            _ => oneLine,
        };
    }

    /// <summary>
    /// Derives a legal identifier from a suggestion or a description: only
    /// letters and digits survive, language/kind words and filler are
    /// dropped, and the result never collides with a keyword.
    /// </summary>
    public static string Identifier(string? suggested, string description, CodeRequestKind kind, string language = "csharp")
    {
        var source = !string.IsNullOrWhiteSpace(suggested) ? suggested : description ?? "";
        var parts = new List<string>();
        var current = new StringBuilder();
        foreach (char ch in source.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) current.Append(ch);
            else if (current.Length > 0) { parts.Add(current.ToString()); current.Clear(); }
        }
        if (current.Length > 0) parts.Add(current.ToString());
        // A name the caller chose is kept as-is (only sanitized); filler words
        // are dropped only when the name is derived from a description.
        bool explicitName = !string.IsNullOrWhiteSpace(suggested);
        parts = parts.Where(w => explicitName || (w.Length > 1 && !FillerWords.Contains(w)))
            .Take(explicitName ? 8 : 4)
            .ToList();
        if (parts.Count == 0)
            parts.Add(kind == CodeRequestKind.Query ? "report" : kind == CodeRequestKind.Loop ? "process" : "thing");

        string identifier = CodeLanguages.Normalize(language) switch
        {
            // Python: CapWords for classes, snake_case for everything else.
            "python" => kind == CodeRequestKind.Class ? string.Concat(parts.Select(Pascal)) : string.Join('_', parts),
            "sql" => string.Join('_', parts),
            "javascript" or "typescript" => kind == CodeRequestKind.Class
                ? string.Concat(parts.Select(Pascal))
                : Camel(parts),
            _ => string.Concat(parts.Select(Pascal)),
        };
        if (identifier.Length == 0) identifier = "thing";
        if (char.IsDigit(identifier[0])) identifier = (CodeLanguages.Normalize(language) is "python" or "sql" ? "n_" : "N") + identifier;

        var normalized = CodeLanguages.Normalize(language);
        var reserved = normalized switch
        {
            "python" => PythonKeywords,
            "javascript" or "typescript" => JavaScriptKeywords,
            "sql" => SqlReservedWords,
            _ => new HashSet<string>(StringComparer.Ordinal),
        };
        return reserved.Contains(identifier) ? identifier + (normalized == "sql" ? "_data" : "_") : identifier;
    }

    private static string Pascal(string word) =>
        word.Length == 0 ? "" : char.ToUpperInvariant(word[0]) + word[1..];

    private static string Camel(List<string> parts)
    {
        string first = parts[0];
        string rest = string.Concat(parts.Skip(1).Select(Pascal));
        return first.Length == 0 ? rest : char.ToLowerInvariant(first[0]) + first[1..] + rest;
    }

    private static readonly string[] Filler =
    {
        "the", "a", "an", "for", "that", "this", "with", "and", "or", "of", "to", "in", "on", "from", "into",
        "write", "create", "make", "generate", "code", "please", "some", "my", "me", "give", "show", "implement",
        "csharp", "c", "sharp", "python", "java", "javascript", "typescript", "ts", "js", "py", "sql", "using",
        "class", "function", "method", "loop", "query", "endpoint", "api", "rest", "script", "program", "scaffold",
        "snippet", "simple", "basic", "new", "which", "should", "can", "returns", "return", "takes", "given",
        "when", "uses", "use", "very", "it", "is", "be", "by", "as", "at", "table", "called", "named", "out",
    };

    private static readonly HashSet<string> FillerWords = new(Filler, StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> PythonKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "False", "None", "True", "and", "as", "assert", "async", "await", "break", "class", "continue", "def", "del",
        "elif", "else", "except", "finally", "for", "from", "global", "if", "import", "in", "is", "lambda", "nonlocal",
        "not", "or", "pass", "raise", "return", "try", "while", "with", "yield", "match", "case",
    };

    private static readonly HashSet<string> JavaScriptKeywords = new(StringComparer.Ordinal)
    {
        "break", "case", "catch", "class", "const", "continue", "debugger", "default", "delete", "do", "else", "export",
        "extends", "finally", "for", "function", "if", "import", "in", "instanceof", "let", "new", "return", "super",
        "switch", "this", "throw", "try", "typeof", "var", "void", "while", "with", "yield", "await", "async", "of",
    };

    private static readonly HashSet<string> SqlReservedWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "select", "from", "where", "order", "group", "table", "user", "index", "insert", "update", "delete", "create",
        "drop", "join", "on", "and", "or", "not", "null", "default", "key", "values", "set", "having", "limit", "union",
        "order_by", "group_by",
    };

    /// <summary>Namespace used by generated C# code (null or empty for the global namespace).</summary>
    public string? Namespace { get; set; } = "Generated";

    /// <summary>SQL dialect used when the request does not name an engine.</summary>
    public SqlDialect SqlDialect { get; set; } = SqlDialect.Postgres;
}
