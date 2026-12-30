using Cognify.Code;
using Cognify.Core;

namespace Cognify.Tests;

/// <summary>Compatibility tests for the code tools: scaffolds, SQL dialects, the string-aware analyzer and fence parsing.</summary>
public class CodeCompatibilityTests
{
    // ---- Scaffolds ---------------------------------------------------------

    [Fact]
    public void Endpoint_OrdersUsingsBeforeNamespace()
    {
        var result = new TemplateCodeBackend().Generate(new CodeRequest("user login", CodeRequestKind.Endpoint, "csharp"));
        string source = result.Source;

        int usings = source.IndexOf("using System;", StringComparison.Ordinal);
        int webUsing = source.IndexOf("using Microsoft.AspNetCore.Builder;", StringComparison.Ordinal);
        int ns = source.IndexOf("namespace Generated;", StringComparison.Ordinal);
        int map = source.IndexOf("app.MapGet(", StringComparison.Ordinal);
        Assert.True(usings >= 0 && usings < ns, "System using must precede the namespace");
        Assert.True(webUsing > usings && webUsing < ns, "web usings must precede the namespace");
        Assert.True(map > ns, "the endpoint body follows the namespace");
        Assert.Contains("Results.Ok", source);
    }

    [Fact]
    public void Namespace_CanBeOmitted()
    {
        var result = new TemplateCodeBackend { Namespace = "" }.Generate(new CodeRequest("robot", CodeRequestKind.Class, "csharp"));
        Assert.DoesNotContain("namespace", result.Source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("using System;", result.Source);

        var custom = new TemplateCodeBackend { Namespace = "Demo.Api" }.Generate(new CodeRequest("robot", CodeRequestKind.Class, "csharp"));
        Assert.Contains("namespace Demo.Api;", custom.Source);
    }

    [Fact]
    public void Identifier_IsSanitizedAndNeverAClause()
    {
        Assert.Equal("Class_", TemplateCodeBackend.Identifier("class", "class", CodeRequestKind.Class, "python"));
        Assert.Equal("class_", TemplateCodeBackend.Identifier("class", "class", CodeRequestKind.Function, "python"));
        Assert.Equal("for_", TemplateCodeBackend.Identifier("for", "for", CodeRequestKind.Loop, "python"));
        Assert.Equal("Robot", TemplateCodeBackend.Identifier(null, "a robot class", CodeRequestKind.Class, "python"));
        Assert.Equal("data_loader", TemplateCodeBackend.Identifier(null, "a data loader", CodeRequestKind.Function, "python"));
        Assert.StartsWith("N", TemplateCodeBackend.Identifier("123 widgets", "123 widgets", CodeRequestKind.Function, "csharp"));
        Assert.Equal("sumValues", TemplateCodeBackend.Identifier(null, "sum values", CodeRequestKind.Function, "javascript"));
        Assert.Equal("SumValues", TemplateCodeBackend.Identifier(null, "sum values", CodeRequestKind.Function, "csharp"));
        Assert.Equal("select_data", TemplateCodeBackend.Identifier("select", "select", CodeRequestKind.Query, "sql"));
        Assert.Equal("Thing", TemplateCodeBackend.Identifier("!!!", "!!!", CodeRequestKind.Generic, "csharp"));
        Assert.Equal("thing", TemplateCodeBackend.Identifier("!!!", "!!!", CodeRequestKind.Generic, "python"));
    }

    [Fact]
    public void Description_CannotBreakOutOfComments()
    {
        var js = new TemplateCodeBackend().Generate(new CodeRequest("x */ alert(1) /* y", CodeRequestKind.Class, "javascript"));
        Assert.DoesNotContain("*/ alert(1)", js.Source);

        var py = new TemplateCodeBackend().Generate(new CodeRequest("say \"\"\"hello\"\"\"", CodeRequestKind.Class, "python"));
        Assert.Contains("\"\"\"say '''hello'''\"\"\"", py.Source);

        var cs = new TemplateCodeBackend().Generate(new CodeRequest("line one\nline two", CodeRequestKind.Class, "csharp"));
        Assert.Contains("/// line one line two", cs.Source);
        Assert.DoesNotContain("\nline two", cs.Source);
    }

    [Fact]
    public void TypeScripts_Template_HasTypedSignatures()
    {
        var result = new TemplateCodeBackend().Generate(new CodeRequest("sort items", CodeRequestKind.Function, "typescript"));
        Assert.Equal("typescript", result.Language);
        Assert.Contains("export function", result.Source);
        Assert.Contains("(items: string[]): string[]", result.Source);
        Assert.DoesNotContain("module.exports", result.Source);
    }

    [Theory]
    [InlineData(CodeRequestKind.Class)]
    [InlineData(CodeRequestKind.Function)]
    [InlineData(CodeRequestKind.Loop)]
    [InlineData(CodeRequestKind.Endpoint)]
    public void Generated_CSharp_Scaffolds_HaveBalancedBrackets(CodeRequestKind kind)
    {
        var result = new TemplateCodeBackend().Generate(new CodeRequest("sample task", kind, "csharp"));
        var metrics = CodeAnalyzer.Analyze(result.Source, language: "csharp");
        Assert.True(metrics.BracketsBalanced, string.Join(" | ", metrics.Findings));
        Assert.Equal("csharp", metrics.LanguageGuess);
    }

    // ---- SQL dialects --------------------------------------------------------

    [Fact]
    public void Sql_FollowsTheRequestedDialect()
    {
        var backend = new TemplateCodeBackend();
        var request = new CodeRequest("recent orders", CodeRequestKind.Query, "sql");

        var sqlServer = backend.Generate(request with { Description = "recent orders for SQL Server" }).Source;
        Assert.Contains("SELECT TOP (100) *", sqlServer);
        Assert.Contains("DATEADD(DAY, -7", sqlServer);
        Assert.DoesNotContain("LIMIT", sqlServer, StringComparison.OrdinalIgnoreCase);

        var mySql = backend.Generate(request with { Description = "recent orders in MySQL" }).Source;
        Assert.Contains("NOW() - INTERVAL 7 DAY", mySql);
        Assert.Contains("LIMIT 100", mySql);
        Assert.Contains("FROM `recent_orders`", mySql);

        var oracle = backend.Generate(request with { Description = "recent orders on Oracle" }).Source;
        Assert.Contains("SYSDATE - 7", oracle);
        Assert.Contains("FETCH FIRST 100 ROWS ONLY", oracle);

        var sqlite = backend.Generate(request with { Description = "recent orders from sqlite" }).Source;
        Assert.Contains("DATE('now', '-7 days')", sqlite);
        Assert.Contains("LIMIT 100", sqlite);

        var postgres = backend.Generate(request with { Description = "recent orders" }).Source;
        Assert.Contains("CURRENT_DATE - INTERVAL '7 days'", postgres);
        Assert.Contains("LIMIT 100", postgres);
        Assert.Contains("PostgreSQL", postgres);
    }

    [Fact]
    public void Sql_DialectComesFromOptions_WhenTheRequestDoesNotSay()
    {
        using var mind = MindBuilder.Create("Coder")
            .WithCode(o => o.WithSqlDialect(SqlDialect.SqlServer))
            .Build();

        var result = mind.CodeEngine()!.Generate("recent orders", CodeRequestKind.Query, "sql");
        Assert.Contains("SELECT TOP (100)", result.Source);
        Assert.Contains("SQL Server", result.Source);

        // Naming the engine in the request still wins over the configured default.
        var mySql = mind.CodeEngine().Generate("recent orders from mysql", CodeRequestKind.Query, "sql");
        Assert.Contains("LIMIT 100", mySql.Source);
    }

    [Fact]
    public void Sql_DialectHelpers_AreConsistent()
    {
        Assert.Equal(SqlDialect.SqlServer, SqlDialects.Infer("T-SQL report"));
        Assert.Equal(SqlDialect.MySql, SqlDialects.Infer("MariaDB report"));
        Assert.Equal(SqlDialect.Oracle, SqlDialects.Infer("PL/SQL report"));
        Assert.Equal(SqlDialect.Sqlite, SqlDialects.Infer("sqlite report"));
        Assert.Equal(SqlDialect.Postgres, SqlDialects.Infer(null));
        Assert.Equal(SqlDialect.Oracle, SqlDialects.Infer(null, SqlDialect.Oracle));
        Assert.Equal("", SqlDialects.LimitClause(SqlDialect.Postgres, 0));
        Assert.Equal("", SqlDialects.LimitClause(SqlDialect.SqlServer, 10));
        Assert.Equal("[orders]", SqlDialects.QuoteIdentifier(SqlDialect.SqlServer, "orders"));
        Assert.Equal("[t_2024]", SqlDialects.QuoteIdentifier(SqlDialect.SqlServer, "2024"));
    }

    // ---- Analyzer ------------------------------------------------------------

    [Fact]
    public void Analyzer_IgnoresBracketsInsideStringsAndComments()
    {
        const string source = """
            var s = "((( not code {{{{";
            var t = "a \"quoted\" ) bracket";
            Console.WriteLine("}"); // ))))
            /* {{{{ (((( }}}} */
            var open = (1 + 2) * (3 - 4);
            """;
        var metrics = CodeAnalyzer.Analyze(source, language: "csharp");
        Assert.True(metrics.BracketsBalanced, string.Join(" | ", metrics.Findings));
        Assert.Equal(0, metrics.FirstUnbalancedLine);
    }

    [Fact]
    public void Analyzer_ReportsTheLineOfAStrayCloser()
    {
        var metrics = CodeAnalyzer.Analyze("var a = (1 + 2);\n}\nvar b = 3;", language: "csharp");
        Assert.False(metrics.BracketsBalanced);
        Assert.Equal(2, metrics.FirstUnbalancedLine);
        Assert.Equal('}', metrics.UnbalancedBracket);
        Assert.Contains(metrics.Findings, f => f.Contains("line 2", StringComparison.Ordinal));
    }

    [Fact]
    public void Analyzer_ReportsAnUnclosedOpener()
    {
        var metrics = CodeAnalyzer.Analyze("var a = (1 + 2;\nvar b = 3;", language: "csharp");
        Assert.False(metrics.BracketsBalanced);
        Assert.Equal('(', metrics.UnbalancedBracket);
        Assert.Contains(metrics.Findings, f => f.Contains("never closed", StringComparison.Ordinal));
    }

    [Fact]
    public void Analyzer_CountsDirectivesAsCode()
    {
        const string source = "#region Helpers\npublic class A { }\n#endregion\n#nullable enable\n// a real comment\n";
        var metrics = CodeAnalyzer.Analyze(source, language: "csharp");
        Assert.Equal(4, metrics.CodeLines);
        Assert.Equal(1, metrics.CommentLines);
        Assert.Equal("csharp", metrics.LanguageGuess);
    }

    [Fact]
    public void Analyzer_HandlesPythonComments_IndentationAndDocstrings()
    {
        const string source = """
            class Greeter:
                def greet(self, name):
                    # comment mentioning a bracket: )
                    text = f"hi {name}"
                    if name:
                        return text # trailing ) (
                    return "hi"

            """;
        var metrics = CodeAnalyzer.Analyze(source);
        Assert.Equal("python", metrics.LanguageGuess);
        Assert.True(metrics.BracketsBalanced);
        Assert.True(metrics.MaxNestingDepth >= 3, $"depth was {metrics.MaxNestingDepth}");
        Assert.Equal(1, metrics.CommentLines); // the trailing "# ..." sits on a code line
        Assert.Equal(6, metrics.CodeLines);
    }

    [Fact]
    public void Analyzer_LintFindings()
    {
        string source = "var a = 1;   \n// TODO: fix this\nvar b = 2; // " + new string('x', 130) + "\n";
        var metrics = CodeAnalyzer.Analyze(source, language: "csharp");
        Assert.Contains(metrics.Findings, f => f.Contains("trailing whitespace", StringComparison.Ordinal));
        Assert.Contains(metrics.Findings, f => f.Contains("TODO", StringComparison.Ordinal));
        Assert.Contains(metrics.Findings, f => f.Contains("exceed 120", StringComparison.Ordinal));
        Assert.Equal(1, metrics.TodoCount);
        Assert.True(metrics.MaxLineLength > 120);
    }

    [Fact]
    public void Analyzer_FlagsDeepNestingAndEmptyCatch()
    {
        const string source = """
            void M() {
              if (a) { if (b) { if (c) { if (d) { if (e) { if (f) { while (g) { ; } } } } } } }
              try { } catch { }
            }
            """;
        var metrics = CodeAnalyzer.Analyze(source, language: "csharp");
        Assert.True(metrics.MaxNestingDepth >= 7);
        Assert.Contains(metrics.Findings, f => f.Contains("extracting a method", StringComparison.Ordinal));
        Assert.Contains(metrics.Findings, f => f.Contains("swallows errors", StringComparison.Ordinal));
        Assert.Empty(metrics.FrequentTokens.Where(t => t.Length < 4));
    }

    [Fact]
    public void Analyzer_FlagsMixedIndentationAndLineEndings()
    {
        var metrics = CodeAnalyzer.Analyze("if (a) {\r\n\treturn 1;\r\n    return 2;\r\n}\r\nvar x = 1;\n", language: "csharp");
        Assert.True(metrics.MixedIndentation);
        Assert.Contains(metrics.Findings, f => f.Contains("tabs and spaces", StringComparison.Ordinal));
        Assert.Contains(metrics.Findings, f => f.Contains("CRLF and LF", StringComparison.Ordinal));
    }

    [Fact]
    public void Analyzer_HonoursALanguageHint()
    {
        const string source = "-- a note\nSELECT 1 AS value FROM dual;\n";
        var metrics = CodeAnalyzer.Analyze(source, language: "sql");
        Assert.Equal("sql", metrics.LanguageGuess);
        Assert.Equal(1, metrics.CommentLines);
        Assert.Equal(1, metrics.CodeLines);

        var hinted = CodeAnalyzer.Analyze(source, language: "C#");
        Assert.Equal("csharp", hinted.LanguageGuess);
    }

    [Fact]
    public void Guesses_MoreLanguages()
    {
        Assert.Equal("java", CodeAnalyzer.GuessLanguage("import java.util.List;\npublic class A { System.out.println(\"x\"); }"));
        Assert.Equal("typescript", CodeAnalyzer.GuessLanguage("export function f(items: string[]): string[] { return items; }"));
        Assert.Equal("typescript", CodeAnalyzer.GuessLanguage("interface User { name: string; age: number; }"));
        Assert.Equal("javascript", CodeAnalyzer.GuessLanguage("const x = 1;\nfunction f(a) { return a; }\nmodule.exports = { f };"));
        Assert.Equal("go", CodeAnalyzer.GuessLanguage("package main\n\nfunc main() {\n\tx := 1\n\t_ = x\n}"));
        Assert.Equal("rust", CodeAnalyzer.GuessLanguage("fn main() {\n    let mut x = 1;\n    x += 1;\n}"));
        Assert.Equal("cpp", CodeAnalyzer.GuessLanguage("#include <iostream>\nint main() { std::cout << 1; }"));
        Assert.Equal("bash", CodeAnalyzer.GuessLanguage("#!/bin/bash\nif [ -f x ]; then\n  echo \"x\"\nfi"));
        Assert.Equal("json", CodeAnalyzer.GuessLanguage("{\n  \"name\": \"x\",\n  \"count\": 2\n}"));
        Assert.Equal("html", CodeAnalyzer.GuessLanguage("<!DOCTYPE html>\n<html><body><p>hi</p></body></html>"));
        Assert.Equal("csharp", CodeAnalyzer.GuessLanguage("using System;\npublic class A { }"));
        Assert.Equal("unknown", CodeAnalyzer.GuessLanguage("the quick brown fox jumps over the lazy dog"));
    }

    [Fact]
    public void Languages_NormalizeAliases()
    {
        Assert.Equal("csharp", CodeLanguages.Normalize("C#"));
        Assert.Equal("python", CodeLanguages.Normalize("Python 3"));
        Assert.Equal("typescript", CodeLanguages.Normalize("TS"));
        Assert.Equal("sql", CodeLanguages.Normalize("PostgreSQL"));
        Assert.Equal(".py", CodeLanguages.Extension("python"));
        Assert.Equal("C#", CodeLanguages.DisplayName("csharp"));
        Assert.True(CodeLanguages.IsSupported("javascript"));
        Assert.False(CodeLanguages.IsSupported("cobol"));
        Assert.True(CodeLanguages.UsesHashComments("yaml"));
    }

    // ---- Fence parsing -------------------------------------------------------

    [Fact]
    public void Fences_TildeInfoStringsAndMultipleBlocks()
    {
        const string text = """
            Before.
            ```csharp title="A.cs"
            public class A { }
            ```
            Middle.
            ~~~sql
            SELECT 1;
            ~~~
            After.
            """;
        var blocks = CodeModule.ExtractFencedBlocks(text);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("csharp", blocks[0].Language);
        Assert.Contains("public class A", blocks[0].Source);
        Assert.Equal("sql", blocks[1].Language);
        Assert.Contains("SELECT 1", blocks[1].Source);
        Assert.DoesNotContain("Before.", blocks[0].Source);
        Assert.DoesNotContain("After.", blocks[1].Source);
    }

    [Fact]
    public void Fences_IgnoresInlineCodeAndEmptyBlocks()
    {
        Assert.Empty(CodeModule.ExtractFencedBlocks("Use `Console.WriteLine()` here."));
        Assert.Empty(CodeModule.ExtractFencedBlocks("```\n   \n```"));
        Assert.Empty(CodeModule.ExtractFencedBlocks(""));
        Assert.Equal("csharp", CodeModule.FenceLanguage("cs"));
        Assert.Equal("bash", CodeModule.FenceLanguage("sh"));
        Assert.Null(CodeModule.FenceLanguage(""));
    }

    // ---- Module ---------------------------------------------------------------

    [Fact]
    public void Module_AnalyzesTildeFencedSql()
    {
        using var mind = MindBuilder.Create("Coder").WithCode().Build();
        var response = mind.Ask("Query:\n~~~sql\nSELECT id FROM users; -- note\n~~~");

        Assert.Equal(1, mind.CodeEngine()!.SnippetsAnalyzed);
        Assert.Equal("code-analysis", response.StyleName);
        Assert.Contains("sql", response.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, mind.CodeEngine().RequestsHandled);
    }

    [Fact]
    public void Module_AnalyzesEveryBlockInAMessage()
    {
        using var mind = MindBuilder.Create("Coder").WithCode().Build();
        var text = "```python\ndef f():\n    return 1\n```\nand\n```javascript\nfunction g() { return 1; }\n```";
        mind.Ask(text);

        Assert.Equal(2, mind.CodeEngine()!.SnippetsAnalyzed);
        Assert.Equal(0, mind.CodeEngine().RequestsHandled);
    }

    [Fact]
    public void Module_AnalyzesUnfencedCode()
    {
        using var mind = MindBuilder.Create("Coder").WithCode().Build();
        var response = mind.Ask("def add(a, b):\n    total = a + b\n    return total");

        Assert.Equal(1, mind.CodeEngine()!.SnippetsAnalyzed);
        Assert.Contains("python", response.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Module_DoesNotTreatQuestionsAsCode()
    {
        using var mind = MindBuilder.Create("Coder").WithCode().Build();
        mind.Ask("what does this function do?\nwhy is it slow?\ncan you explain it?");
        Assert.Equal(0, mind.CodeEngine()!.SnippetsAnalyzed);
        Assert.Equal(0, mind.CodeEngine().RequestsHandled);
    }

    [Fact]
    public void Module_DoesNotTreatMediaRequestsAsCode()
    {
        var options = new CodeOptions();
        Assert.Null(CodeModule.ParseRequest("generate an image of a cat", options));
        Assert.Null(CodeModule.ParseRequest("make a video of a bouncing ball", options));
        Assert.Null(CodeModule.ParseRequest("what is the capital of France?", options));
        Assert.Null(CodeModule.ParseRequest("   ", options));

        using var mind = MindBuilder.Create("Coder").WithCode().Build();
        mind.Ask("generate an image of a lighthouse");
        Assert.Equal(0, mind.CodeEngine()!.RequestsHandled);
    }

    [Fact]
    public void Module_ParsesLanguageKindAndDescription()
    {
        var options = new CodeOptions();

        var ts = CodeModule.ParseRequest("Could you please write a TypeScript function that sorts items?", options);
        Assert.NotNull(ts);
        Assert.Equal("typescript", ts!.Value.language);
        Assert.Equal(CodeRequestKind.Function, ts.Value.kind);
        Assert.Equal("function that sorts items?", ts.Value.description);

        var go = CodeModule.ParseRequest("write a go function that reads a file", options);
        Assert.Equal("go", go!.Value.language);

        var loop = CodeModule.ParseRequest("make me a python loop over the names", options);
        Assert.Equal("python", loop!.Value.language);
        Assert.Equal(CodeRequestKind.Loop, loop.Value.kind);
        Assert.Equal("loop over the names", loop.Value.description);

        var endpoint = CodeModule.ParseRequest("give me a rest endpoint for user login", options);
        Assert.Equal(CodeRequestKind.Endpoint, endpoint!.Value.kind);
        Assert.Equal("csharp", endpoint.Value.language);

        var query = CodeModule.ParseRequest("write a sqlite query for recent orders", options);
        Assert.Equal("sql", query!.Value.language);
        Assert.Equal(CodeRequestKind.Query, query.Value.kind);

        var preferred = CodeModule.ParseRequest("write a class for a robot", new CodeOptions().Language("python"));
        Assert.Equal("python", preferred!.Value.language);
    }

    [Fact]
    public void Module_GeneratesTypeScriptOnRequest()
    {
        using var mind = MindBuilder.Create("Coder").WithCode().Build();
        var response = mind.Ask("write a typescript function that sorts items");

        Assert.Equal(1, mind.CodeEngine()!.RequestsHandled);
        Assert.Equal("code-generation", response.StyleName);
        Assert.Contains("export function", response.Content);
        Assert.Contains("TypeScript", response.Content);
    }
}
