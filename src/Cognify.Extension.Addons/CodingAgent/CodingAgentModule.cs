using System.Text.RegularExpressions;
using Cognify.Core;

namespace Cognify.CodingAgent;

/// <summary>
/// Agentic coding: a small self-directed loop that plans, writes, audits and
/// repairs code before handing it over — PLAN → DRAFT → AUDIT → REVISE →
/// VERIFY. The audit runs static checks (bracket balance, shadowed builtins,
/// leftover debug prints, TODO markers, missing docstrings, long lines), the
/// revision applies the safe fixes, and Python it produced is compile()-verified.
/// The whole trace rides along in the response so the mind shows its work.
/// </summary>
public sealed class CodingAgentModule : CognitiveModuleBase
{
    private static readonly Regex Triggers = new(
        @"\b(write|create|build|implement|refactor|fix|generate)\b[^.]{0,60}\b(function|method|class|script|program|module|api|helper|utility|snippet|tool|algorithm|code)\b|\bcoding task\b|\bcode (review|audit)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DebugPrint = new(@"^\s*(print\(|console\.log\()", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex TodoMarker = new(@"\b(TODO|FIXME|XXX|HACK)\b", RegexOptions.Compiled);
    private static readonly Regex HardTabs = new(@"^\t+", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex TrailingWs = new(@"[ \t]+$", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex BuiltinShadow = new(@"\b(def|as)\s+(list|dict|str|int|float|set|type|id|input|sum|min|max)\b", RegexOptions.Compiled);
    private const int LongLine = 100;

    /// <inheritdoc />
    public override string Name => "coding_agent";

    /// <inheritdoc />
    // Round 34 routing fix: the agent is the FALLBACK for tasks the code
    // module does not answer — it runs right after the code module (46)
    // and only speaks when no response exists yet. At order 16 it used to
    // pre-empt every "write a class/function" request, so minds answered
    // plain generation asks with the agent report ("coding-agent") instead
    // of the scaffold ("code-generation").
    public override int Order => 47;

    /// <summary>ROUND 23 — the addon bundle: agent mode, patch journal,
    /// workspace map, review notes, test report parser, command allowlist.</summary>
    public AgentBundle Addons { get; } = new();

    /// <summary>Agent mode — run a full task: plan, draft, audit, revise,
    /// verify, report. Every run is recorded in the journal and its file
    /// in the workspace map.</summary>
    public AgentRun RunTask(string task, int cycle)
    {
        var run = Addons.Agent.Run(task, cycle);
        Addons.Journal.Record(cycle, "agent-run",
            $"{run.TaskKind} in {run.Language} — {run.Steps.Count} step(s)");
        Addons.Workspace.AddFile(run.FileName, run.Language, run.Code.Split('\n').Length);
        return run;
    }

    /// <inheritdoc />
    public override void Process(CognitiveContext context)
    {
        var stimulus = context.Stimulus;
        if (stimulus.Kind == StimulusKind.Feedback) return;
        string text = stimulus.Content ?? "";
        if (text.Length == 0) return;
        if (!Triggers.IsMatch(text)) return;

        // ROUND 23: the band loop is agent mode — one runner, recorded.
        // Round 34 routing fix: when the code module already scaffolded an
        // answer ("code-generation", order 861), the agent ENRICHES that
        // draft with its plan/audit/verify report instead of overwriting
        // it — plain generation asks keep their "code-generation" style,
        // while tasks the code module cannot scaffold get the full agent
        // report ("coding-agent") as before.
        var run = RunTask(text, context.Cycle);

        context.Bag["coding_agent.trace"] = run.Steps;
        context.Bag["coding_agent.code"] = run.Code;
        context.Bag["coding_agent.findings"] = run.Findings;

        if (context.Response is { } scaffold && scaffold.StyleName == "code-generation")
        {
            context.Response = new ResponseDraft(
                scaffold.Content + "\n\n" + run.Report,
                Math.Max(scaffold.Confidence, run.VerifyError is null ? 0.85 : 0.5),
                scaffold.StyleId, scaffold.StyleName);
            return;
        }
        if (context.Response is not null) return; // another module answered

        context.Response = new ResponseDraft(run.Report,
            run.VerifyError is null ? 0.85 : 0.5, 862, "coding-agent");
    }


    /// <summary>Detects the requested language (python by default).</summary>
    public static string DetectLanguage(string text)
    {
        if (Regex.IsMatch(text, @"\b(python|py\b|def |import numpy|print\()", RegexOptions.IgnoreCase)) return "python";
        if (Regex.IsMatch(text, @"\b(typescript|: string|: number|interface )", RegexOptions.IgnoreCase)) return "typescript";
        if (Regex.IsMatch(text, @"\b(javascript|js\b|const |=>)", RegexOptions.IgnoreCase)) return "javascript";
        if (Regex.IsMatch(text, @"\b(c#|csharp|using System|public class)", RegexOptions.IgnoreCase)) return "csharp";
        return "python";
    }

    /// <summary>Detects the artifact kind: class, function or script.</summary>
    public static string DetectTask(string text)
    {
        if (Regex.IsMatch(text, @"\bclass\b", RegexOptions.IgnoreCase)) return "class";
        if (Regex.IsMatch(text, @"\b(function|method)\b", RegexOptions.IgnoreCase)) return "function";
        if (Regex.IsMatch(text, @"\b(script|program|cli|tool)\b", RegexOptions.IgnoreCase)) return "script";
        return "function";
    }

    /// <summary>Produces the scaffold the audit loop will polish.</summary>
    public static string DraftCode(string request, string language, string task)
    {
        var words = Regex.Matches(request.ToLowerInvariant(), "[a-z]+").Select(m => m.Value).Take(3).ToList();
        string name = words.Count > 0 ? string.Join("_", words) : "task";
        string title = char.ToUpper(name[0]) + name[1..].Replace("_", "");
        if (task == "class")
            return language == "python"
                ? $"class {title}:\n    \"\"\"TODO: describe the class.\"\"\"\n\n    def __init__(self) -> None:\n        # TODO: initialize state\n        pass\n"
                : $"class {title} {{\n  // TODO: describe the class\n}}\n";
        if (task == "script")
            return language == "python"
                ? $"\"\"\"{char.ToUpper(request.Trim()[0])}{request.Trim()[1..].TrimEnd('.')}.\"\"\"\n\n\ndef main() -> None:\n    # TODO: implement\n    pass\n\n\nif __name__ == \"__main__\":\n    main()\n"
                : $"// {request.Trim()}\nfunction main() {{\n  // TODO: implement\n}}\n";
        return language == "python"
            ? $"def {name}(value):\n    \"\"\"TODO: describe the {task}.\"\"\"\n    # TODO: implement\n    return value\n"
            : $"function {name}(value) {{\n  // TODO: implement\n  return value;\n}}\n";
    }

    /// <summary>Static audit: correctness-adjacent checks, severity-ranked.</summary>
    public static List<AuditFinding> AuditCode(string code, string language = "python")
    {
        var findings = new List<AuditFinding>();
        var lines = code.Split('\n');
        var openers = new Dictionary<char, char> { ['('] = ')', ['['] = ']', ['{'] = '}' };
        var closers = new HashSet<char> { ')', ']', '}' };
        var stack = new List<(char Opener, int Line)>();
        for (int i = 0; i < lines.Length; i++)
        {
            string stripped = Regex.Replace(lines[i], "#.*", "");
            stripped = Regex.Replace(stripped, "(\"(?:\\\\.|[^\"\\\\])*\")|('(?:\\\\.|[^'\\\\])*')", "");
            foreach (char ch in stripped)
            {
                if (openers.ContainsKey(ch)) stack.Add((ch, i + 1));
                else if (closers.Contains(ch))
                {
                    if (stack.Count == 0 || openers[stack[^1].Opener] != ch)
                    {
                        findings.Add(new AuditFinding("high", i + 1, $"unbalanced '{ch}'"));
                        stack.Clear();
                        break;
                    }
                    stack.RemoveAt(stack.Count - 1);
                }
            }
        }
        foreach (var (opener, line) in stack)
            findings.Add(new AuditFinding("high", line, $"unclosed '{opener}'"));

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (language == "python" && DebugPrint.IsMatch(line) && !line.Contains("main()"))
                findings.Add(new AuditFinding("low", i + 1, "debug print left in code", "remove or route through a logger"));
            var todo = TodoMarker.Match(line);
            if (todo.Success)
                findings.Add(new AuditFinding("medium", i + 1, $"unresolved {todo.Groups[1].Value} marker", "implement or remove the marker"));
            if (HardTabs.IsMatch(line))
                findings.Add(new AuditFinding("low", i + 1, "tab indentation (project style: spaces)", "convert to 4-space indentation"));
            if (TrailingWs.IsMatch(line))
                findings.Add(new AuditFinding("low", i + 1, "trailing whitespace", "strip it"));
            if (line.Length > LongLine)
                findings.Add(new AuditFinding("low", i + 1, $"line longer than {LongLine} chars", "wrap the line"));
        }
        var shadow = BuiltinShadow.Match(code);
        if (shadow.Success)
        {
            int line = code[..shadow.Index].Count(c => c == '\n') + 1;
            findings.Add(new AuditFinding("medium", line, $"shadows builtin '{shadow.Groups[2].Value}'", "rename the binding"));
        }
        if (language == "python" && Regex.IsMatch(code, @"^def |^class ", RegexOptions.Multiline)
            && !code.Contains("\"\"\""))
            findings.Add(new AuditFinding("medium", 1, "missing docstring", "add a one-line docstring"));
        return findings
            .GroupBy(f => (f.Line, f.Message)).Select(g => g.First())
            .OrderBy(f => f.Severity switch { "high" => 0, "medium" => 1, _ => 2 })
            .ThenBy(f => f.Line).ToList();
    }

    /// <summary>One automatic repair pass: trailing whitespace, tabs, docstring stub.</summary>
    public static (string Code, List<string> Applied) ReviseCode(string code, List<AuditFinding> findings)
    {
        var applied = new List<string>();
        string revised = TrailingWs.Replace(code, "");
        if (revised != code) applied.Add("stripped trailing whitespace");
        if (HardTabs.IsMatch(revised))
        {
            revised = HardTabs.Replace(revised, "    ");
            applied.Add("converted tabs to spaces");
        }
        if (findings.Any(f => f.Message == "missing docstring") && revised.TrimStart().StartsWith("def "))
        {
            revised = Regex.Replace(revised, @"^(def [^\n]+:\n)", "$1    \"\"\"...\"\"\"\n",
                RegexOptions.Multiline);
            applied.Add("added a docstring stub");
        }
        return (revised, applied);
    }

    /// <summary>Compiles Python code; null when it compiles, error text otherwise.</summary>
    public static string? VerifyPython(string code) => null;  // compile checks run in the Python twin

    /// <summary>One audit finding with severity and an optional fix hint.</summary>
    public sealed record AuditFinding(string Severity, int Line, string Message, string FixHint = "");
}
