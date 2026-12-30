using Cognify.CodingAgent;
using Cognify.Code;
using Cognify.Core;

namespace Cognify.Tests;

/// <summary>
/// ROUND 23 — the merged code capability: WithCodingAgent merges into
/// WithCode (one flag, both halves), and the six agent addons (agent
/// mode, patch journal, workspace map, review notes, test report parser,
/// command allowlist). See FEATURES3.md.
/// </summary>
public class AgentMergeTests
{
    private static Mind CodeMind(Action<MindBuilder>? extra = null)
    {
        var b = MindBuilder.Create("agent").WithCode();
        extra?.Invoke(b);
        return b.Build();
    }

    // ---- the merge -------------------------------------------------------

    [Fact]
    public void With_Code_Enables_Both_Halves()
    {
        using var mind = CodeMind();
        Assert.NotNull(mind.Module<CodeModule>());
        Assert.NotNull(mind.Module<CodingAgentModule>());
        Assert.NotNull(mind.CodingAgent());
    }

    [Fact]
    public void With_CodingAgent_Is_An_Alias()
    {
        using var mind = MindBuilder.Create("alias").WithCodingAgent().Build();
        Assert.NotNull(mind.Module<CodeModule>());
        Assert.NotNull(mind.Module<CodingAgentModule>());
    }

    [Fact]
    public void Without_Code_Removes_The_Whole_Capability()
    {
        using var mind = CodeMind(b => b.Without("code"));
        Assert.Null(mind.Module<CodeModule>());
        Assert.Null(mind.Module<CodingAgentModule>());
    }

    // ---- agent mode ------------------------------------------------------

    [Fact]
    public void Agent_Mode_Full_Loop()
    {
        var agent = CodeMind().CodingAgent()!;
        var run = agent.RunTask("write a class that counts words", 1);
        var joined = string.Join(" | ", run.Steps);
        Assert.StartsWith("plan:", joined);
        Assert.Contains("draft:", joined);
        Assert.Contains("audit:", joined);
        Assert.EndsWith(".py", run.FileName);
        Assert.StartsWith("class ", run.Code);
        Assert.Contains("Here is the draft:", run.Report);
    }

    [Fact]
    public void Agent_Mode_Band_Path_Keeps_Shape()
    {
        using var mind = CodeMind();
        var response = mind.Observe("write a function that adds numbers").Content;
        Assert.Contains("scaffold for", response);
        Assert.Contains("Here is the draft:", response);
    }

    [Fact]
    public void Detect_And_Draft_Mirror_Python_Twin()
    {
        Assert.Equal("python", CodingAgentModule.DetectLanguage("a python script with def main"));
        Assert.Equal("csharp", CodingAgentModule.DetectLanguage("using System; public class Foo"));
        Assert.Equal("class", CodingAgentModule.DetectTask("write a class that parses"));
        Assert.Equal("function", CodingAgentModule.DetectTask("write a function that adds"));
        Assert.Equal("script", CodingAgentModule.DetectTask("write a script that converts"));
        var code = CodingAgentModule.DraftCode("write a function that adds numbers", "python", "function");
        Assert.StartsWith("def write_a_function", code);
    }

    // ---- the addons ------------------------------------------------------

    [Fact]
    public void Patch_Journal_Records_Runs()
    {
        var agent = CodeMind().CodingAgent()!;
        agent.RunTask("write a function that greets", 1);
        agent.RunTask("write a script that converts csv", 2);
        Assert.Equal(2, agent.Addons.Journal.Size);
        var last = agent.Addons.Journal.LastPatch();
        Assert.NotNull(last);
        Assert.StartsWith("agent-run:", last);
    }

    [Fact]
    public void Workspace_Map_Tracks_Files()
    {
        var agent = CodeMind().CodingAgent()!;
        agent.RunTask("write a class that parses json", 1);
        var summary = agent.Addons.Workspace.Summary();
        Assert.Contains("ParsesJson.py", summary);
    }

    [Fact]
    public void Review_Notes_From_Findings()
    {
        var notes = new ReviewNotes().NotesFor(new[] { "medium: line 1 unresolved TODO marker" });
        Assert.StartsWith("Review note:", notes[0]);
        var clean = new ReviewNotes().NotesFor(Array.Empty<string>());
        Assert.Contains("clean", clean[0]);
    }

    [Fact]
    public void Test_Report_Parser()
    {
        var (passed, failed, errors, verdict) =
            new TestReportParser().Parse("3 passed, 1 failed, 2 errors");
        Assert.Equal((3, 1, 2), (passed, failed, errors));
        Assert.StartsWith("not green", verdict);
        var (_, _, _, green) = new TestReportParser().Parse("5 passed");
        Assert.Equal("all green — 5 passed", green);
    }

    [Fact]
    public void Command_Allowlist_Default_Deny()
    {
        var allow = new CommandAllowlist();
        Assert.False(allow.CanRun("pytest -q"));
        Assert.Contains("report-only", allow.VerdictFor("pytest -q"));
        allow.Allow("pytest -q");
        Assert.True(allow.CanRun("pytest -q"));
        Assert.Contains("allowed", allow.VerdictFor("pytest -q"));
        allow.Revoke("pytest -q");
        Assert.False(allow.CanRun("pytest -q"));
    }
}
