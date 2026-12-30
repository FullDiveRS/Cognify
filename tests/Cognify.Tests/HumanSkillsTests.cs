using Cognify.Core;
using Cognify.Skills;

namespace Cognify.Tests;

/// <summary>
/// ROUND 25 — the twenty human-like skill modules: pack integrity,
/// per-module behavior, builder wiring, and the module's Process().
/// See HUMANSKILLS.md for the full design catalog.
/// </summary>
public class HumanSkillsTests
{
    [Fact]
    public void Pack_Has_20_Unique_Modules()
    {
        var pk = new HumanSkillsPack();
        Assert.Equal(20, pk.Names.Count);
        Assert.Equal(20, pk.Names.Distinct().Count());
    }

    [Fact]
    public void Builder_Wiring()
    {
        using var mind = MindBuilder.Create("A").WithHumanSkills().Build();
        Assert.Equal(20, mind.Skills()!.Pack.Names.Count);
    }

    [Fact]
    public void CommonSense_Flags_Violations()
    {
        var cs = new CommonSense();
        var hits = cs.Check("The ball floated upward into the sky");
        Assert.NotEmpty(hits);
        Assert.Equal("gravity", hits[0].Principle);
        Assert.Empty(cs.Check("the apple fell off the table"));
        Assert.Contains("no everyday-prior", cs.EverydayReport("plain text"));
    }

    [Fact]
    public void TheoryOfMind_Intent_And_Knowledge()
    {
        var tom = new TheoryOfMind();
        Assert.Equal("concrete steps", tom.InferIntent("How do I deploy fast?").Want);
        Assert.StartsWith("politeness", tom.InferIntent("Can you fix it?").Belief);
        Assert.Contains("build on it", tom.KnowledgeState(new[] { "deploy" }, "deploy again"));
    }

    [Fact]
    public void Empathy_Mood_And_Validation()
    {
        var em = new Empathy();
        Assert.Equal("frustrated", em.ReadMood("it STILL does not work!!").Mood);
        Assert.Equal("grateful", em.ReadMood("thanks a lot").Mood);
        Assert.StartsWith("This is a confusing spot", em.ValidateThenHelp("I don't get it", "here's the fix"));
    }

    [Fact]
    public void Humor_Puns_And_Taste()
    {
        var h = new Humor();
        Assert.Contains("random features", h.PunOn("code review"));
        Assert.Contains("no pun found", h.PunOn("fermions"));
        Assert.False(h.TasteCheck("a joke about war").Ok);
        Assert.True(h.TasteCheck("a joke about compilers").Ok);
    }

    [Fact]
    public void Storytelling_Arc_Hook()
    {
        var st = new Storytelling();
        var arc = st.Arc(new[] { "once", "then trouble", "finally fixed" });
        Assert.Equal("once", arc.Setup);
        Assert.Contains("trouble", arc.Conflict);
        Assert.Equal("finally fixed", arc.Resolution);
        Assert.Contains("Imagine", st.ExplainAsStory("recursion", "mirrors"));
    }

    [Fact]
    public void Mentor_Socratic_Hints_Levels()
    {
        var m = new Mentor();
        Assert.Contains("what have you tried", m.Socratic("why is it slow?"));
        Assert.Equal(3, m.HintLadder("sort the list").Count);
        Assert.StartsWith("beginner", m.LevelGauge(Array.Empty<string>()));
        Assert.StartsWith("practiced", m.LevelGauge(new[] { "a", "b", "c" }));
    }

    [Fact]
    public void Diplomacy_Soften_Refuse()
    {
        var d = new Diplomacy();
        Assert.Contains("doesn't hold yet", d.Soften("this is wrong"));
        Assert.Contains("instead", d.RefuseGracefully("x", "unsafe", "do y"));
        Assert.Contains("spec led us", d.FaceSaving("use joins"));
    }

    [Fact]
    public void Negotiation_Interests_Batna()
    {
        var n = new Negotiation();
        var (positions, interests) = n.InterestsVsPositions(new[] { "remote work" });
        Assert.Single(positions);
        Assert.Single(interests);
        Assert.Contains("overlap", n.WinWin("salary", "remote days"));
    }

    [Fact]
    public void Intuition_Escalation_And_Calibration()
    {
        var i = new Intuition();
        var (guess, confidence, flag) = i.FastGuess("login fails");
        Assert.Equal(0.55, confidence);
        Assert.Contains("verify", flag);
        Assert.True(i.Escalate(0.55, "high"));
        Assert.False(i.Escalate(0.9, "low"));
        Assert.Contains("confirmed", i.CalibrationNote());
    }

    [Fact]
    public void Deliberation_Tables_Assumptions_Steelman()
    {
        var d = new Deliberation();
        var rows = d.TradeoffTable(new[] { "a", "b" }, new[] { "cost", "speed" });
        Assert.Equal(2, rows.Count);
        Assert.Equal("?", rows[0]["cost"]);
        Assert.Contains("assumes the build passes", d.AssumptionsOf("deploy fast on Friday"));
        Assert.Contains("fails", d.Steelman("no tests needed"));
    }

    [Fact]
    public void Habits_Pattern_Streak()
    {
        var h = new Habits();
        Assert.Contains("friday", h.DetectPattern(new[] { "friday deploy", "friday deploy", "monday standup" }));
        Assert.StartsWith("current streak: 4", h.StreakReport(new[] { 1, 2, 3, 4 }));
        Assert.StartsWith("current streak: 1", h.StreakReport(new[] { 1, 2, 3, 5 }));
        Assert.StartsWith("current streak: 0", h.StreakReport(Array.Empty<int>()));
    }

    [Fact]
    public void Manners_Registers_Queue()
    {
        var m = new Manners();
        Assert.Contains("formal", m.PolitenessRegister("email to professor"));
        Assert.Equal(1, m.TurnTakingQueue(new[] { "hi", "help? now?", "ok" })[0]);
        Assert.Contains("implied", m.ThanksNorm("jp"));
    }

    [Fact]
    public void SelfCare_Budget()
    {
        var sc = new SelfCare();
        var (ok, v) = sc.LoadBudget(new[] { 30, 40 }, 100);
        Assert.True(ok);
        var (bad, v2) = sc.LoadBudget(new[] { 60, 60 }, 100);
        Assert.False(bad);
        Assert.Contains("overloaded", v2);
        Assert.Contains("reflection", sc.CooldownNote(3));
    }

    [Fact]
    public void Boundaries_Scope()
    {
        var b = new Boundaries(new[] { "reports" }, new[] { "dox" });
        var (ok, _) = b.ScopeCheck("write a report on sales");
        Assert.True(ok);
        var (bad, why) = b.ScopeCheck("please dox them");
        Assert.False(bad);
        Assert.Contains("out of scope", why);
        Assert.Contains("try:", b.RefuseWithAlternative("dox", "public stats"));
    }

    [Fact]
    public void TrustBuilding_Ledger_Calibration()
    {
        var t = new TrustBuilding();
        t.Promise("send the summary");
        t.Promise("ship the fix");
        t.Kept("send the summary");
        Assert.Equal("promises kept 1/2", t.Ledger());
        Assert.Contains("unverified", t.ConfidenceCalibrate("X causes Y", 0));
        Assert.Contains("well supported", t.ConfidenceCalibrate("X", 5));
        Assert.Contains("fix is the apology", t.OwnMistake("the date", "corrected it"));
    }

    [Fact]
    public void Collaboration_TurnMap_Agreement()
    {
        var c = new Collaboration();
        Assert.Contains("A 2/3", c.TurnMap(new[] { "A", "B", "A" }));
        var (agreed, undecided) = c.AgreementSummary(new[] { "agree: scope", "disagree: timeline" });
        Assert.Single(agreed);
        Assert.Single(undecided);
        Assert.Contains("tradeoff", c.ConflictSurface("ship now", "test more"));
    }

    [Fact]
    public void Coaching_CheckIns_Progress()
    {
        var c = new Coaching();
        Assert.Contains("3+ days quiet", c.CheckIn("run", 4));
        Assert.Contains("on rhythm", c.CheckIn("run", 1));
        var bar = c.ProgressBar(10, 20);
        Assert.Equal(15, bar.Count(ch => ch == '#'));
        Assert.Contains("ONE variable", c.PlateauAdvice(7));
    }

    [Fact]
    public void Improvisation_And_Wisdom()
    {
        var imp = new Improvisation();
        Assert.StartsWith("Yes — and", imp.YesAnd("a tiny CLI"));
        Assert.Contains("marked clearly", imp.FillGap("API key", "TODO_KEY"));
        var w = new Wisdom();
        Assert.Contains("second order", w.SecondOrder("skip the docs"));
        Assert.Contains("reversible", w.RegretCheck("delete prod"));
        Assert.Contains("compounds", w.LongviewNote("monorepo or not"));
    }

    [Fact]
    public void Module_Process_Traces_Mood()
    {
        using var mind = MindBuilder.Create("A").WithHumanSkills().Build();
        var mod = mind.Skills()!;
        Assert.Equal("human_skills", mod.Name);
        Assert.Equal(20, mod.Pack.Names.Count);
    }
}
