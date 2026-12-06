using System.Text;
using System.Text.RegularExpressions;

namespace Cognify.Code;

/// <summary>
/// Metrics produced by <see cref="CodeAnalyzer"/>: structural facts measured
/// from the actual source text, with strings and comments already excluded.
/// </summary>
public sealed class CodeMetrics
{
    /// <summary>Total lines (a trailing newline counts as an empty last line).</summary>
    public int Lines { get; internal set; }

    /// <summary>Empty or whitespace-only lines.</summary>
    public int BlankLines { get; internal set; }

    /// <summary>Lines carrying code (string literals count as code).</summary>
    public int CodeLines { get; internal set; }

    /// <summary>Comment-only lines.</summary>
    public int CommentLines { get; internal set; }

    /// <summary>Comment lines as a share of non-blank lines (0..1).</summary>
    public double CommentRatio => CodeLines + CommentLines > 0
        ? Math.Round(CommentLines / (double)(CodeLines + CommentLines), 2) : 0;

    /// <summary>Maximum brace nesting (or indentation nesting for Python-like code) found.</summary>
    public int MaxNestingDepth { get; internal set; }

    /// <summary>Whether (), [] and {} are all balanced.</summary>
    public bool BracketsBalanced { get; internal set; } = true;

    /// <summary>Line (1-based) of the first closing bracket without an opener; 0 when none.</summary>
    public int FirstUnbalancedLine { get; internal set; }

    /// <summary>The bracket that is out of balance ('\0' when balanced).</summary>
    public char UnbalancedBracket { get; internal set; }

    /// <summary>Best-guess language (see <see cref="CodeAnalyzer.GuessLanguage"/>).</summary>
    public string LanguageGuess { get; internal set; } = "unknown";

    /// <summary>Identifiers seen most often (top 5, for insight).</summary>
    public IReadOnlyList<string> FrequentTokens { get; internal set; } = Array.Empty<string>();

    /// <summary>TODO / FIXME / HACK markers.</summary>
    public int TodoCount { get; internal set; }

    /// <summary>Lines longer than the limit (120 characters by default).</summary>
    public int LongLines { get; internal set; }

    /// <summary>Length of the longest line.</summary>
    public int MaxLineLength { get; internal set; }

    /// <summary>Lines that end with spaces or tabs.</summary>
    public int TrailingWhitespaceLines { get; internal set; }

    /// <summary>True when leading whitespace uses both tabs and spaces.</summary>
    public bool MixedIndentation { get; internal set; }

    /// <summary>Concrete lint-style remarks, most severe first.</summary>
    public IReadOnlyList<string> Findings { get; internal set; } = Array.Empty<string>();

    /// <summary>A rough complexity score: code lines × nesting depth ÷ 10, rounded.</summary>
    public double ComplexityScore => Math.Round(CodeLines * (double)Math.Max(1, MaxNestingDepth) / 10.0, 1);

    /// <summary>Formats the metrics as a one-line human summary.</summary>
    public string Summarize() =>
        $"{LanguageGuess}: {Lines} lines ({CodeLines} code, {CommentLines} comments), " +
        $"nesting {MaxNestingDepth}, complexity {ComplexityScore}, " +
        $"brackets {(BracketsBalanced ? "balanced" : "UNBALANCED")}";
}

/// <summary>
/// Lightweight, real static analysis of source code: line counts, comment
/// ratio, bracket balance, nesting depth, a language heuristic and a few
/// lint findings. A small scanner skips string literals and comments before
/// counting, so a "(" inside a string never unbalances a snippet. No
/// compilers, no dependencies — enough for a cognitive agent to "eyeball"
/// a snippet the way a developer skimming it would.
/// </summary>
public static class CodeAnalyzer
{
    private const int DefaultMaxLineLength = 120;

    private static readonly Regex IdentifierPattern = new(@"[A-Za-z_][A-Za-z0-9_]*", RegexOptions.Compiled);
    private static readonly Regex TodoPattern = new(@"\b(TODO|FIXME|HACK|XXX)\b", RegexOptions.Compiled);
    private static readonly Regex EmptyCatchPattern = new(@"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Compiled);
    private static readonly Regex EmptyExceptPattern = new(@"except(\s+\w+(\s+as\s+\w+)?)?\s*:\s*\n\s*pass\b", RegexOptions.Compiled);
    private static readonly Regex LoneLfPattern = new(@"(?<!\r)\n", RegexOptions.Compiled);
    private static readonly Regex DirectivePattern = new(@"^\s*#\s*(if|elif|else|endif|define|undef|region|endregion|include|pragma|error|warning|line|nullable|checksum)\b", RegexOptions.Compiled);

    /// <summary>
    /// Analyzes a snippet of source code. Pass <paramref name="language"/> when
    /// the caller already knows the language (a Markdown fence info string);
    /// otherwise it is inferred from the text.
    /// </summary>
    public static CodeMetrics Analyze(string source, int maxLineLength = DefaultMaxLineLength, string? language = null)
    {
        var metrics = new CodeMetrics();
        if (string.IsNullOrWhiteSpace(source)) return metrics;

        bool crlf = source.Contains("\r\n", StringComparison.Ordinal);
        bool loneLf = LoneLfPattern.IsMatch(source);
        var text = source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = text.Split('\n');
        metrics.Lines = lines.Length;

        language = NormalizeHint(language) ?? GuessLanguage(source);
        metrics.LanguageGuess = language;
        bool hashEverywhere = CodeLanguages.UsesHashComments(language);
        bool slashSlash = language is not ("python" or "sql" or "bash" or "shell" or "yaml" or "html" or "xml");
        bool blockComment = language is not ("python" or "sql" or "bash" or "shell" or "yaml");
        bool htmlComment = language is "html" or "xml";
        bool dashComment = language == "sql" || language == "unknown";
        bool tripleQuotes = language is "python" or "unknown";
        bool backticks = language is "javascript" or "typescript" or "go" or "sql" or "unknown";

        int paren = 0, square = 0, brace = 0, maxBrace = 0, maxIndentDepth = 0;
        bool sawTabIndent = false, sawSpaceIndent = false;
        var tokenCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var codeText = new StringBuilder();
        State state = State.Normal;
        char quote = '\0';

        for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            string raw = lines[lineIndex];
            var code = new StringBuilder(raw.Length);
            bool hasComment = false;
            int lineIndent = 0;

            int i = 0;
            while (i < raw.Length)
            {
                char c = raw[i];
                char next = i + 1 < raw.Length ? raw[i + 1] : '\0';

                if (state == State.LineComment)
                {
                    hasComment = true;
                    i = raw.Length;
                    break;
                }
                if (state == State.BlockComment)
                {
                    hasComment = true;
                    string terminator = quote == '<' ? "-->" : "*/";
                    int end = raw.IndexOf(terminator, i, StringComparison.Ordinal);
                    if (end < 0) { i = raw.Length; break; }
                    i = end + terminator.Length;
                    state = State.Normal;
                    continue;
                }
                if (state is State.String or State.TripleString)
                {
                    bool triple = state == State.TripleString;
                    int close = FindStringEnd(raw, i, quote, triple);
                    if (close < 0)
                    {
                        // Unterminated on this line: a single-quoted string ends at the
                        // newline (most languages); a triple-quoted one continues.
                        if (!triple) state = State.Normal;
                        code.Append(' ', raw.Length - i);
                        i = raw.Length;
                        break;
                    }
                    int length = close + (triple ? 3 : 1) - i;
                    code.Append(' ', length);
                    i += length;
                    state = State.Normal;
                    continue;
                }

                // Normal state -------------------------------------------------
                if (c == '/' && next == '/' && slashSlash)
                {
                    state = State.LineComment;
                    continue;
                }
                if (c == '/' && next == '*' && blockComment)
                {
                    state = State.BlockComment;
                    quote = '/';
                    hasComment = true;
                    i += 2;
                    continue;
                }
                if (htmlComment && c == '<' && next == '!' && i + 2 < raw.Length && raw[i + 2] == '-')
                {
                    state = State.BlockComment;
                    quote = '<';
                    hasComment = true;
                    i += 3;
                    continue;
                }
                if (dashComment && c == '-' && next == '-' && IsCommentStart(raw, i))
                {
                    state = State.LineComment;
                    continue;
                }
                if (c == '#')
                {
                    // '#' comments: everywhere in hash languages, a shebang on line 1,
                    // and a line-leading '#' that is not a C-style preprocessor directive.
                    bool shebang = lineIndex == 0 && i == 0 && next == '!';
                    if (hashEverywhere || shebang || (IsCommentStart(raw, i) && !DirectivePattern.IsMatch(raw)))
                    {
                        state = State.LineComment;
                        continue;
                    }
                }
                if (c is '"' or '\'')
                {
                    bool triple = tripleQuotes && i + 2 < raw.Length && raw[i + 1] == c && raw[i + 2] == c;
                    state = triple ? State.TripleString : State.String;
                    quote = c;
                    continue; // the string branch consumes it from the opening quote
                }
                if (c == '`' && backticks)
                {
                    state = State.String;
                    quote = c;
                    continue;
                }

                code.Append(c);
                switch (c)
                {
                    case '(': paren++; break;
                    case ')': RecordClose(metrics, lineIndex, ')', paren == 0); if (paren > 0) paren--; break;
                    case '[': square++; break;
                    case ']': RecordClose(metrics, lineIndex, ']', square == 0); if (square > 0) square--; break;
                    case '{': brace++; maxBrace = Math.Max(maxBrace, brace); break;
                    case '}': RecordClose(metrics, lineIndex, '}', brace == 0); if (brace > 0) brace--; break;
                }
                i++;
            }

            if (state == State.LineComment) state = State.Normal; // line comments end with the line
            if (hasComment && code.ToString().Trim().Length == 0) metrics.CommentLines++;
            else if (code.ToString().Trim().Length > 0) metrics.CodeLines++;
            else if (!hasComment) metrics.BlankLines++;

            // Indentation (tabs count as 4 columns).
            string trimmedStart = raw.TrimStart(' ', '\t');
            if (trimmedStart.Length > 0 && trimmedStart.Length < raw.Length)
            {
                string lead = raw[..(raw.Length - trimmedStart.Length)];
                int tabs = lead.Count(ch => ch == '\t');
                int spaces = lead.Length - tabs;
                if (tabs > 0) sawTabIndent = true;
                if (spaces > 0) sawSpaceIndent = true;
                lineIndent = (tabs * 4 + spaces + 3) / 4;
                maxIndentDepth = Math.Max(maxIndentDepth, lineIndent);
            }

            string codeLine = code.ToString();
            if (raw.Length > maxLineLength) metrics.LongLines++;
            metrics.MaxLineLength = Math.Max(metrics.MaxLineLength, raw.Length);
            if (raw.Length > 0 && char.IsWhiteSpace(raw[^1])) metrics.TrailingWhitespaceLines++;

            foreach (Match m in IdentifierPattern.Matches(codeLine))
                tokenCounts[m.Value] = tokenCounts.GetValueOrDefault(m.Value) + 1;
            foreach (Match _ in TodoPattern.Matches(raw)) metrics.TodoCount++;

            codeText.Append(codeLine).Append('\n');
        }

        bool indentationBased = language is "python" or "yaml" or "unknown";
        metrics.MaxNestingDepth = indentationBased ? Math.Max(maxBrace, maxIndentDepth) : Math.Max(maxBrace, 0);
        metrics.BracketsBalanced = paren == 0 && square == 0 && brace == 0 && metrics.FirstUnbalancedLine == 0;
        if (!metrics.BracketsBalanced && metrics.UnbalancedBracket == '\0')
            metrics.UnbalancedBracket = paren > 0 ? '(' : square > 0 ? '[' : '{';
        metrics.MixedIndentation = sawTabIndent && sawSpaceIndent;
        metrics.FrequentTokens = tokenCounts
            .Where(kv => kv.Value > 1 && kv.Key.Length > 3)
            .OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(5)
            .Select(kv => kv.Key).ToList();
        metrics.Findings = BuildFindings(metrics, codeText.ToString(), crlf && loneLf, maxLineLength);
        return metrics;
    }

    private enum State { Normal, LineComment, BlockComment, String, TripleString }

    private static void RecordClose(CodeMetrics metrics, int lineIndex, char bracket, bool unmatched)
    {
        if (unmatched && metrics.FirstUnbalancedLine == 0)
        {
            metrics.FirstUnbalancedLine = lineIndex + 1;
            metrics.UnbalancedBracket = bracket;
        }
    }

    /// <summary>True when a '--' at <paramref name="index"/> starts a SQL comment (line start or after whitespace).</summary>
    private static bool IsCommentStart(string line, int index)
    {
        for (int k = index - 1; k >= 0; k--)
            if (!char.IsWhiteSpace(line[k])) return false;
        return true;
    }

    /// <summary>Index of the closing quote of the string that starts at <paramref name="start"/>; -1 when not on this line.</summary>
    private static int FindStringEnd(string line, int start, char quote, bool triple)
    {
        for (int i = start + (triple ? 3 : 1); i < line.Length; i++)
        {
            if (line[i] == '\\') { i++; continue; }
            if (line[i] != quote) continue;
            if (!triple) return i;
            if (i + 2 < line.Length && line[i + 1] == quote && line[i + 2] == quote) return i;
        }
        return -1;
    }

    private static IReadOnlyList<string> BuildFindings(CodeMetrics metrics, string code, bool mixedLineEndings, int maxLineLength)
    {
        var findings = new List<string>();
        if (!metrics.BracketsBalanced)
        {
            findings.Add(metrics.FirstUnbalancedLine > 0
                ? $"Unbalanced '{metrics.UnbalancedBracket}' on line {metrics.FirstUnbalancedLine}: it closes nothing."
                : $"A '{metrics.UnbalancedBracket}' is opened but never closed.");
        }
        if (EmptyCatchPattern.IsMatch(code) || EmptyExceptPattern.IsMatch(code))
            findings.Add("An empty exception handler swallows errors silently.");
        if (mixedLineEndings)
            findings.Add("Line endings mix CRLF and LF.");
        if (metrics.MixedIndentation)
            findings.Add("Indentation mixes tabs and spaces.");
        if (metrics.MaxNestingDepth > 5)
            findings.Add($"Nesting reaches depth {metrics.MaxNestingDepth}; consider extracting a method.");
        if (metrics.LongLines > 0)
            findings.Add($"{metrics.LongLines} line(s) exceed {maxLineLength} characters (longest {metrics.MaxLineLength}).");
        if (metrics.TrailingWhitespaceLines > 0)
            findings.Add($"{metrics.TrailingWhitespaceLines} line(s) end with trailing whitespace.");
        if (metrics.TodoCount > 0)
            findings.Add($"{metrics.TodoCount} TODO/FIXME marker(s) remain.");
        return findings;
    }

    // ------------------------------------------------------------------
    // Language detection
    // ------------------------------------------------------------------

    private sealed record Marker(string Language, Regex Pattern, int Weight);

    private static readonly Marker[] Markers =
    [
        // C#
        new("csharp", new(@"\busing\s+[\w.]+\s*;", RegexOptions.Compiled), 3),
        new("csharp", new(@"\bnamespace\s+[\w.]+\s*[;{]", RegexOptions.Compiled), 4),
        new("csharp", new(@"\bConsole\.(Write|Read)", RegexOptions.Compiled), 4),
        new("csharp", new(@"\bpublic\s+(?:sealed\s+|static\s+|abstract\s+|partial\s+)*(?:class|struct|record|interface|enum)\b", RegexOptions.Compiled), 3),
        new("csharp", new(@"\bstring\s+\w+\s*[=;)]", RegexOptions.Compiled), 2),
        new("csharp", new(@"\[(?:Http(?:Get|Post)|Route)\b", RegexOptions.Compiled), 4),
        // Java
        new("java", new(@"\bimport\s+java\.", RegexOptions.Compiled), 5),
        new("java", new(@"\bSystem\.out\.print", RegexOptions.Compiled), 5),
        new("java", new(@"\bpublic\s+static\s+void\s+main\s*\(\s*String", RegexOptions.Compiled), 5),
        new("java", new(@"@Override\b", RegexOptions.Compiled), 4),
        // TypeScript (checked before JavaScript)
        new("typescript", new(@"\b\w+\??\s*:\s*(?:string|number|boolean|any|unknown|never|void)\b(?!\s*[=!])", RegexOptions.Compiled), 3),
        new("typescript", new(@"\binterface\s+\w+", RegexOptions.Compiled), 4),
        new("typescript", new(@"\bimplements\s+\w+", RegexOptions.Compiled), 3),
        // JavaScript
        new("javascript", new(@"\bfunction\s+\w+\s*\(", RegexOptions.Compiled), 3),
        new("javascript", new(@"\b(?:const|let)\s+\w+\s*=", RegexOptions.Compiled), 3),
        new("javascript", new(@"\bconsole\.log\(", RegexOptions.Compiled), 4),
        new("javascript", new(@"\bmodule\.exports\b", RegexOptions.Compiled), 4),
        new("javascript", new(@"\brequire\(['""]", RegexOptions.Compiled), 3),
        new("javascript", new(@"=>", RegexOptions.Compiled), 2),
        new("javascript", new(@"===", RegexOptions.Compiled), 2),
        // Python
        new("python", new(@"\bdef\s+\w+\s*\(.*\)\s*:", RegexOptions.Compiled), 5),
        new("python", new(@"\belif\b", RegexOptions.Compiled), 5),
        new("python", new(@"\bself\b", RegexOptions.Compiled), 4),
        new("python", new(@"^\s*import\s+\w+", RegexOptions.Compiled | RegexOptions.Multiline), 3),
        new("python", new(@"\bprint\(", RegexOptions.Compiled), 2),
        new("python", new(@"^\s*@\w+", RegexOptions.Compiled | RegexOptions.Multiline), 2),
        // Go
        new("go", new(@"\bfunc\s+(?:\(\w+\s+\*?\w+\)\s+)?\w+\s*\(", RegexOptions.Compiled), 5),
        new("go", new(@"\bpackage\s+\w+", RegexOptions.Compiled), 5),
        new("go", new(@":=", RegexOptions.Compiled), 4),
        // Rust
        new("rust", new(@"\bfn\s+\w+\s*(?:<[^>]*>)?\s*\(", RegexOptions.Compiled), 5),
        new("rust", new(@"\blet\s+mut\b", RegexOptions.Compiled), 4),
        new("rust", new(@"\bimpl\b", RegexOptions.Compiled), 4),
        new("rust", new(@"\bpub\s+fn\b", RegexOptions.Compiled), 5),
        // C / C++
        new("cpp", new(@"#include\s*<", RegexOptions.Compiled), 5),
        new("cpp", new(@"\bstd::", RegexOptions.Compiled), 4),
        new("cpp", new(@"\bint\s+main\s*\(", RegexOptions.Compiled), 4),
        // Ruby
        new("ruby", new(@"^\s*def\s+\w+[?!]?\s*$", RegexOptions.Compiled | RegexOptions.Multiline), 4),
        new("ruby", new(@"\bputs\s+", RegexOptions.Compiled), 3),
        new("ruby", new(@"\bdo\s*\|", RegexOptions.Compiled), 3),
        // PHP
        new("php", new(@"<\?php", RegexOptions.Compiled), 6),
        // SQL
        new("sql", new(@"\bSELECT\b.+\bFROM\b", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline), 6),
        new("sql", new(@"\bINSERT\s+INTO\b", RegexOptions.Compiled | RegexOptions.IgnoreCase), 6),
        new("sql", new(@"\bCREATE\s+TABLE\b", RegexOptions.Compiled | RegexOptions.IgnoreCase), 6),
        new("sql", new(@"\bJOIN\b.+\bON\b", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline), 4),
        // Shell
        new("bash", new(@"^#!\s*/bin/\w+", RegexOptions.Compiled | RegexOptions.Multiline), 6),
        new("bash", new(@"^\s*(?:fi|then|done|esac)\s*$", RegexOptions.Compiled | RegexOptions.Multiline), 3),
        // Markup / data
        new("html", new(@"<!DOCTYPE\s+html|<html\b|<(?:div|span|p|body|head)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase), 5),
        new("css", new(@"[.#]\w+\s*\{[^}]*:[^}]*\}", RegexOptions.Compiled), 4),
        new("json", new(@"^\s*""[^""\r\n]+""\s*:\s*(?:""|\{|\[|-?\d|true|false|null)", RegexOptions.Compiled | RegexOptions.Multiline), 4),
        new("yaml", new(@"^[ \t]*-\s+\w+:.*$|^\w+:\s*$", RegexOptions.Compiled | RegexOptions.Multiline), 3),
    ];

    /// <summary>Canonical language name for a hint ("csharp" from "C#"); null when the hint says nothing.</summary>
    internal static string? NormalizeHint(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return null;
        return CodeLanguages.Normalize(language) switch
        {
            "" => null,
            "c" => "cpp",
            "sh" or "shell" or "console" => "bash",
            "yml" => "yaml",
            "md" => "markdown",
            var other => other,
        };
    }

    /// <summary>
    /// Heuristic language detection from syntax markers: every marker that
    /// matches adds weight to its language and the best score wins. Returns
    /// "unknown" when nothing matches (plain prose).
    /// </summary>
    public static string GuessLanguage(string source)
    {
        if (string.IsNullOrWhiteSpace(source)) return "unknown";

        var scores = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var marker in Markers)
            if (marker.Pattern.IsMatch(source))
                scores[marker.Language] = scores.GetValueOrDefault(marker.Language) + marker.Weight;

        if (scores.Count == 0) return "unknown";
        // TypeScript is a superset of JavaScript: a file only counts as
        // JavaScript when its plain-JS signal clearly beats the typed one.
        int js = scores.GetValueOrDefault("javascript");
        int ts = scores.GetValueOrDefault("typescript");
        if (js > 0 && ts > 0 && js > ts + 1) scores.Remove("typescript");
        else if (ts > 0 && js > 0) scores.Remove("javascript");
        // Java looks like C# to the generic markers; specific Java evidence wins.
        int java = scores.GetValueOrDefault("java");
        int csharp = scores.GetValueOrDefault("csharp");
        if (java > 0 && csharp > 0 && java >= csharp) scores.Remove("csharp");
        else if (java > 0 && csharp > 0) scores.Remove("java");

        return scores.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).First().Key;
    }
}
