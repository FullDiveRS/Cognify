using System.Text.RegularExpressions;

namespace Cognify.CodingAgent;

/// <summary>
/// ROUND 23 — the coding agent's addon layer, built on the merged
/// WithCode()/WithCodingAgent() capability. Six addons: AgentMode (the
/// multi-step plan → draft → audit → revise → verify → report runner),
/// PatchJournal, WorkspaceMap, ReviewNotes, TestReportParser and
/// CommandAllowlist. All additive: the band path keeps its exact
/// response shape; addons only record and expose more.
/// </summary>

/// <summary>Agent mode — one agent run, from plan to report.</summary>
public sealed class AgentRun
{
    public string Task { get; init; } = "";
    public string Language { get; init; } = "";
    public string TaskKind { get; init; } = "";
    public List<string> Steps { get; init; } = new();
    public string Code { get; init; } = "";
    public List<string> Findings { get; init; } = new();
    public string? VerifyError { get; init; }
    public string Report { get; init; } = "";
    public string FileName { get; init; } = "";
}

/// <summary>Addon 1 — agent mode: the multi-step task runner.</summary>
public sealed class AgentMode
{
    public int StepBudget { get; set; } = 6;

    public AgentRun Run(string task, int cycle)
    {
        var language = CodingAgentModule.DetectLanguage(task);
        var kind = CodingAgentModule.DetectTask(task);
        var steps = new List<string>
        {
            $"plan: {kind} in {language} — {task.Trim()[..Math.Min(80, task.Trim().Length)]}",
        };

        var code = CodingAgentModule.DraftCode(task, language, kind);
        steps.Add($"draft: {code.Split('\n').Length} lines scaffolded");

        var findings = CodingAgentModule.AuditCode(code, language);
        steps.Add($"audit: {findings.Count} finding(s)");

        var (revised, applied) = CodingAgentModule.ReviseCode(code, findings);
        if (applied.Count > 0) steps.Add("revise: " + string.Join("; ", applied));
        findings = CodingAgentModule.AuditCode(revised, language);

        string? verifyError = null;
        if (language == "python")
        {
            verifyError = CodingAgentModule.VerifyPython(revised);
            steps.Add(verifyError is null
                ? "verify: syntax gate not available here (run the CognifyPy twin's compile check)"
                : $"verify: syntax error — {verifyError}");
        }

        var fileName = FileNameFor(task, language, kind);
        var summary = language == "python"
            ? $"{char.ToUpper(kind[0])}{kind[1..]} scaffold for {language}: audited, {applied.Count} fix(es) applied ({revised.Split('\n').Length} lines). Run it through your toolchain to verify — the compile() gate lives in the CognifyPy twin. {revised.Replace("\n", " ")}"
            : $"{char.ToUpper(kind[0])}{kind[1..]} scaffold for {language}: audited, {applied.Count} fix(es) applied ({revised.Split('\n').Length} lines). {revised.Replace("\n", " ")}";

        return new AgentRun
        {
            Task = task,
            Language = language,
            TaskKind = kind,
            Steps = steps.Take(StepBudget).ToList(),
            Code = revised,
            Findings = findings.Select(f => $"{f.Severity}: line {f.Line} {f.Message}").ToList(),
            VerifyError = verifyError,
            Report = summary + " Here is the draft:\n" + revised,
            FileName = fileName,
        };
    }

    internal static string FileNameFor(string task, string language, string kind)
    {
        var words = Regex.Matches(task.ToLowerInvariant(), @"[a-z]+")
            .Select(m => m.Value)
            .Where(w => !new[] { "write", "create", "make", "generate", "build", "a", "an", "the", "that", "with", "for", "class", "function" }.Contains(w))
            .Take(2).ToList();
        if (words.Count == 0) words.Add(kind);
        var name = string.Concat(words.Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
        if (name.Length == 0) name = "Scaffold";
        return language == "python" ? $"{name}.py" : $"{name}.cs";
    }
}

/// <summary>Addon 2 — patch journal: every agent action, recorded.</summary>
public sealed class PatchJournal
{
    private readonly List<(int Cycle, string Action, string Summary)> _entries = new();

    public void Record(int cycle, string action, string summary) =>
        _entries.Add((cycle, action, summary));

    public IReadOnlyList<(int Cycle, string Action, string Summary)> Entries => _entries;
    public int Size => _entries.Count;

    public string? LastPatch() =>
        _entries.Count == 0 ? null : $"{_entries[^1].Action}: {_entries[^1].Summary}";
}

/// <summary>Addon 3 — workspace map: the files the agent created or edited.</summary>
public sealed class WorkspaceMap
{
    private readonly Dictionary<string, (string Language, int Lines)> _files =
        new(StringComparer.OrdinalIgnoreCase);

    public void AddFile(string name, string language, int lines) =>
        _files[name] = (language, lines);

    public IReadOnlyDictionary<string, (string Language, int Lines)> Files => _files;

    public string Summary() =>
        _files.Count == 0
            ? "The workspace is empty — no files written yet."
            : "Workspace: " + string.Join("; ",
                _files.Select(kv => $"{kv.Key} ({kv.Value.Language}, {kv.Value.Lines} lines)")) + ".";
}

/// <summary>Addon 4 — review notes: audit findings as a human-readable review.</summary>
public sealed class ReviewNotes
{
    public IReadOnlyList<string> NotesFor(IEnumerable<string> findings)
    {
        var list = findings.ToList();
        if (list.Count == 0) return new[] { "Review: clean — no findings on the latest draft." };
        return list.Select(f => $"Review note: {f}").ToList();
    }
}

/// <summary>Addon 5 — test report parser: pytest/unittest output in, counts out.</summary>
public sealed class TestReportParser
{
    public (int Passed, int Failed, int Errors, string Summary) Parse(string output)
    {
        var passed = 0;
        var failed = 0;
        var errors = 0;
        var m = Regex.Match(output ?? "", @"(\d+) passed");
        if (m.Success) passed = int.Parse(m.Groups[1].Value);
        m = Regex.Match(output ?? "", @"(\d+) failed");
        if (m.Success) failed = int.Parse(m.Groups[1].Value);
        m = Regex.Match(output ?? "", @"(\d+) error");
        if (m.Success) errors = int.Parse(m.Groups[1].Value);
        if (passed == 0 && failed == 0 && errors == 0 && !string.IsNullOrEmpty(output))
        {
            var dots = Regex.Matches(output, @"\.");
            passed = dots.Count;
        }
        var verdict = failed == 0 && errors == 0
            ? $"all green — {passed} passed"
            : $"not green — {passed} passed, {failed} failed, {errors} error(s)";
        return (passed, failed, errors, verdict);
    }
}

/// <summary>Addon 6 — command allowlist: what the agent may actually execute.</summary>
public sealed class CommandAllowlist
{
    private readonly HashSet<string> _allowed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Default deny: the agent reports commands instead of running them.</summary>
    public bool CanRun(string command) => _allowed.Contains((command ?? "").Trim());

    public void Allow(string command) => _allowed.Add((command ?? "").Trim());

    public void Revoke(string command) => _allowed.Remove((command ?? "").Trim());

    public IReadOnlyCollection<string> Allowed => _allowed;

    public string VerdictFor(string command) => CanRun(command)
        ? $"allowed — '{command.Trim()}' is on the run list."
        : $"report-only — '{(command ?? "").Trim()}' is not on the run list, so I describe it instead of running it.";
}

/// <summary>The bundle: every addon, attached to the merged capability.</summary>
public sealed class AgentBundle
{
    public AgentMode Agent { get; } = new();
    public PatchJournal Journal { get; } = new();
    public WorkspaceMap Workspace { get; } = new();
    public ReviewNotes Review { get; } = new();
    public TestReportParser Tests { get; } = new();
    public CommandAllowlist Commands { get; } = new();

    /// <summary>ROUND 24 — the 44 llama.cpp-compatible addons
    /// (prompt/context, sampling, GGUF/model, server ops, agent glue).</summary>
    public LlamaBundle Llama { get; } = new();
}
