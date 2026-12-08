using System.Text.RegularExpressions;
using Cognify.Core;

namespace Cognify.Code;

/// <summary>
/// The code module: a developer mind. It recognizes two situations —
/// <list type="bullet">
/// <item><b>Code requests</b> ("write a function that...", "generate a class...")
/// → generates a scaffold via the configured <see cref="ICodeBackend"/>.</item>
/// <item><b>Code input</b> (fenced blocks or code-looking text)
/// → runs real static analysis (<see cref="CodeAnalyzer"/>) and reports metrics.</item>
/// </list>
/// </summary>
public sealed class CodeModule : CognitiveModuleBase
{
    private readonly CodeOptions _options;
    private readonly object _gate = new();
    private int _requestsHandled;
    private int _snippetsAnalyzed;

    /// <summary>Creates the code module with an optional custom generation backend.</summary>
    public CodeModule(CodeOptions options, ICodeBackend? backend = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        Backend = backend ?? new TemplateCodeBackend
        {
            Namespace = options.Namespace,
            SqlDialect = options.SqlDialect,
        };
    }

    /// <inheritdoc />
    public override string Name => "code";

    /// <inheritdoc />
    public override int Order => 46; // action band: response set here is kept by thinking (order 50)

    /// <summary>The active code-generation backend.</summary>
    public ICodeBackend Backend { get; }

    /// <summary>How many code requests have been handled.</summary>
    public int RequestsHandled { get { lock (_gate) return _requestsHandled; } }

    /// <summary>How many snippets have been analyzed.</summary>
    public int SnippetsAnalyzed { get { lock (_gate) return _snippetsAnalyzed; } }

    /// <summary>Generates code programmatically (also used by the cognitive cycle).</summary>
    public CodeResult Generate(string description, CodeRequestKind kind, string? language = null, string? name = null) =>
        Backend.Generate(new CodeRequest(description, kind, CodeLanguages.Normalize(language ?? _options.PreferredLanguage), name ?? ""));

    /// <summary>Analyzes a snippet with the static analyzer.</summary>
    public CodeMetrics Analyze(string source) => CodeAnalyzer.Analyze(source);

    /// <inheritdoc />
    public override void Process(CognitiveContext context)
    {
        if (context.Stimulus.Kind is StimulusKind.Image or StimulusKind.Audio or StimulusKind.Video or StimulusKind.Feedback)
            return;

        var text = context.EffectiveContent;
        if (string.IsNullOrWhiteSpace(text)) return;

        // ---- 1. Code input? (fenced blocks, or clearly code-like text) ----
        var snippets = new List<(string Source, string? Language)>();
        snippets.AddRange(ExtractFencedBlocks(context.Stimulus.Content));
        if (snippets.Count == 0 && ExtractUnfencedSnippet(text) is { } bare)
            snippets.Add(bare);

        if (snippets.Count > 0 && _options.AnalyzeInput)
        {
            var metrics = new List<CodeMetrics>();
            foreach (var (source, language) in snippets)
            {
                metrics.Add(CodeAnalyzer.Analyze(source, language: language));
                lock (_gate) _snippetsAnalyzed++;
            }

            var primary = metrics.OrderByDescending(m => m.CodeLines).First();
            context.Bag["code.metrics"] = primary;
            context.Bag["code.snippets"] = snippets.Count;
            Host?.Stream?.Add("code", $"analyzed {primary.LanguageGuess} snippet: {primary.Summarize()}");

            if (context.Response is null)
            {
                string report = snippets.Count == 1
                    ? Describe(primary)
                    : string.Join(" | ", metrics.Select(Describe));
                double confidence = 0.6 + (metrics.All(m => m.BracketsBalanced) ? 0.1 : 0);
                context.Response = new ResponseDraft($"I analyzed the {primary.LanguageGuess} snippet: {report}.", confidence, 860, "code-analysis");
            }
            return;
        }

        // ---- 2. Code request? --------------------------------------------
        var request = ParseRequest(text, _options);
        if (request is null) return;

        var result = Backend.Generate(new CodeRequest(request.Value.description, request.Value.kind,
            request.Value.language, request.Value.name));
        lock (_gate) _requestsHandled++;
        context.Bag["code.generated"] = result;
        string displayName = CodeLanguages.DisplayName(result.Language);
        Host?.Stream?.Add("code", $"generated {displayName} {result.Kind} scaffold ({result.Source.CountLines()} lines)");

        if (context.Response is null)
        {
            context.Response = new ResponseDraft(
                $"Here is a {displayName} scaffold for \"{request.Value.description}\":\n\n{result.Source}\n\n" +
                string.Join(' ', result.Notes),
                0.55, 861, "code-generation");
        }
    }

    /// <summary>Sets the response text for an analyzed snippet.</summary>
    private static string Describe(CodeMetrics metrics)
    {
        var parts = new List<string> { metrics.Summarize() };
        if (metrics.Findings.Count == 0)
            parts.Add(metrics.BracketsBalanced ? "Nothing to complain about." : "The brackets are unbalanced.");
        else
            parts.Add(string.Join(" ", metrics.Findings.Take(3)));
        return string.Join(" ", parts);
    }

    // ------------------------------------------------------------------
    // Request parsing
    // ------------------------------------------------------------------

    private static readonly Regex RequestVerbs = new(
        @"\b(write|create|generate|make|give me|show me|scaffold|build|implement|code)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex CodeNouns = new(
        @"\b(code|class|function|method|loop|query|sql|endpoint|script|program|module|service|api|route|controller)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex MediaIntent = new(
        @"\b(?:generate|create|make|draw|paint|render|animate|show|sing|play|synthesi[sz]e)\s+(?:me\s+)?(?:an?\s+|the\s+)?(?:image|picture|photo|drawing|video|animation|gif|audio|music|song|speech|sound)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Prefix = new(
        @"^\s*(?:hey\s+\w+[,.!]?\s*)?(?:please\s+)?(?:can|could|would)\s+you\s+?(?:please\s+)?(?:write|create|generate|make|give|show|scaffold|build|implement)\s+(?:me\s+)?(?:a|an|the)?\s*(?:c#|csharp|python|javascript|typescript|sql|java|golang|rust)?\s*|^\s*(?:please\s+)?(?:write|create|generate|make|give me|show me|scaffold|build|implement)\s+(?:me\s+)?(?:a|an|the)?\s*(?:c#|csharp|python|javascript|typescript|sql|java|golang|rust)?\s*",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex QueryKind = new(@"\bsql\b|\bquer(?:y|ies)\b|\bselect\b.*\bfrom\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex EndpointKind = new(@"\bendpoint\b|\bapi\b|\brest\b|\bcontroller\b|\broute\b|\bweb\s*service\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex LoopKind = new(@"\bloop\b|\bforeach\b|\bfor\s+each\b|\biterate\b|\biteration\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FunctionKind = new(@"\bfunction\b|\bmethod\b|\broutine\b|\bhelper\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ClassKind = new(@"\bclass\b|\bobject\b|\bstruct\b|\brecord\b|\bentity\b|\bmodel\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex TrailingPlease = new(@"\s*,?\s*please\s*[.!]?\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly (Regex Pattern, string Language)[] LanguageHints =
    [
        (new Regex(@"\bc\s*#|csharp|c\s*sharp|(?<=\s|^)\.net\b|dotnet", RegexOptions.Compiled), "csharp"),
        (new Regex(@"\bpython\b|\bpy\b", RegexOptions.Compiled), "python"),
        (new Regex(@"\btypescript\b", RegexOptions.Compiled), "typescript"),
        (new Regex(@"\bjavascript\b|\bjs\b|\bnode(?:\.js)?\b|ecmascript", RegexOptions.Compiled), "javascript"),
        (new Regex(@"\bsql\b|postgres|mysql|maria\s?db|sqlite|t\s*-?\s*sql", RegexOptions.Compiled), "sql"),
        (new Regex(@"\bjava\b(?!script)", RegexOptions.Compiled), "java"),
        (new Regex(@"\bgolang\b|\bgo\s+lang\b|\bgo\b(?=\s+(?:code|function|class|program|script))", RegexOptions.Compiled), "go"),
        (new Regex(@"\brust\b", RegexOptions.Compiled), "rust"),
    ];

    /// <summary>
    /// Parses a natural-language code request. The language comes from the
    /// text when it names one ("a python function…"), otherwise from
    /// <see cref="CodeOptions.PreferredLanguage"/>. Returns null for text
    /// that is not a code request (questions, media requests, plain prose).
    /// </summary>
    public static (string description, CodeRequestKind kind, string language, string? name)? ParseRequest(string text, CodeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return null;

        // A media request ("generate an image of a cat") is not a code request.
        if (MediaIntent.IsMatch(trimmed)) return null;
        if (!RequestVerbs.IsMatch(trimmed) || !CodeNouns.IsMatch(trimmed)) return null;

        var lower = trimmed.ToLowerInvariant();
        string language = CodeLanguages.Normalize(options.PreferredLanguage);
        foreach (var (pattern, candidate) in LanguageHints)
        {
            if (pattern.IsMatch(lower)) { language = candidate; break; }
        }

        var kind = CodeRequestKind.Generic;
        if (QueryKind.IsMatch(lower)) kind = CodeRequestKind.Query;
        else if (EndpointKind.IsMatch(lower)) kind = CodeRequestKind.Endpoint;
        else if (LoopKind.IsMatch(lower)) kind = CodeRequestKind.Loop;
        else if (FunctionKind.IsMatch(lower)) kind = CodeRequestKind.Function;
        else if (ClassKind.IsMatch(lower)) kind = CodeRequestKind.Class;

        // Description = the request text minus the imperative prefix and the trailing "please".
        var description = Prefix.Replace(trimmed, string.Empty).Trim();
        description = TrailingPlease.Replace(description, string.Empty).Trim();
        if (description.Length == 0) description = trimmed;

        return (description, kind, language, null);
    }

    // ------------------------------------------------------------------
    // Snippet extraction
    // ------------------------------------------------------------------

    private static readonly Regex FencePattern = new(
        @"(?ms)^[ \t]*(?<fence>`{3,}|~{3,})[ \t]*(?<info>[^\r\n]*)\r?\n(?<body>.*?)\r?\n[ \t]*\k<fence>[`~]*[ \t]*\r?$",
        RegexOptions.Compiled);

    /// <summary>
    /// Markdown fenced code blocks (``` or ~~~), with the language token of
    /// the info string when present. Handles several blocks per message.
    /// </summary>
    public static IReadOnlyList<(string Source, string? Language)> ExtractFencedBlocks(string text)
    {
        var blocks = new List<(string, string?)>();
        if (string.IsNullOrEmpty(text)) return blocks;
        foreach (Match match in FencePattern.Matches(text))
        {
            string body = match.Groups["body"].Value;
            if (body.Trim().Length == 0) continue;
            blocks.Add((body, FenceLanguage(match.Groups["info"].Value)));
        }
        return blocks;
    }

    /// <summary>Language token of a fence info string ("csharp" from "csharp title=...", null when absent).</summary>
    public static string? FenceLanguage(string info)
    {
        var token = info.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return CodeAnalyzer.NormalizeHint(token);
    }

    private static readonly Regex LineQuestion = new(@"\?(?:\s*$|\s*[)""])", RegexOptions.Compiled | RegexOptions.Multiline);

    /// <summary>
    /// Unfenced text that is still clearly code: at least three lines, a
    /// known language, and no line ending in a question mark.
    /// </summary>
    public static (string Source, string? Language)? ExtractUnfencedSnippet(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Count(l => l.Trim().Length > 0) < 3) return null;
        if (LineQuestion.IsMatch(text)) return null;
        string language = CodeAnalyzer.GuessLanguage(text);
        if (language == "unknown") return null;
        return (text.Trim(), language);
    }
}

/// <summary>Tiny extension used for line counts in messages.</summary>
internal static class StringLineExtensions
{
    /// <summary>Counts lines (\n-separated; CRLF-safe).</summary>
    public static int CountLines(this string s) =>
        s.Length == 0 ? 0 : s.Replace("\r\n", "\n", StringComparison.Ordinal).Count(c => c == '\n') + 1;
}
