using Cognify.Core;
using Cognify.Emotions;
using Cognify.Memory;

namespace Cognify.Tests;

/// <summary>
/// Round 11 — memory &amp; understanding deepening: consolidation replay,
/// coreference tracking, the debate module, dream mode, error diary.
/// </summary>
public class Round11Tests
{
    private static Mind SmallMind() => MindBuilder.Create("R11")
        .WithMemory().WithReasoning().WithEmotions().Build();

    // ---- FEATURE 13: consolidation replay -----------------------------------

    [Fact]
    public void Consolidate_Distills_Episodes_Once_And_Stores_Them()
    {
        var mind = SmallMind();
        mind.Memory!.Remember("the orca swims in the cold ocean today", MemoryKind.Episodic,
            importance: 0.4, source: "test");
        mind.Memory!.Remember("the market closed with a bright win today", MemoryKind.Episodic,
            importance: 0.4, source: "test");

        var summaries = mind.Consolidate(2);
        Assert.Equal(2, summaries.Count);
        Assert.All(summaries, s => Assert.StartsWith("earlier I learned about", s));
        Assert.Equal(2, mind.Consolidator.Done);

        // The gist is retrievable as a LongTerm fact.
        var recalled = mind.Memory!.Recall("orca ocean");
        Assert.Contains(recalled, m => m.Content.StartsWith("earlier I learned about"));

        // Sleep twice — each episode consolidates ONCE.
        Assert.Empty(mind.Consolidate(2));
        Assert.Equal(2, mind.Consolidator.Done);
    }

    // ---- FEATURE 23: coreference tracking --------------------------------------

    [Fact]
    public void Pronoun_Follow_Ups_Resolve_To_Last_Antecedent()
    {
        var mind = SmallMind();
        mind.Observe("the orca lives near iceland");
        var reply = mind.Observe("where does it live");

        // "it" resolved to the antecedent (iceland) — the orca episode
        // surfaced through the resolved query, and the reply references it.
        Assert.Contains(reply.RecalledMemories,
            m => m.Content.Contains("orca", StringComparison.OrdinalIgnoreCase));
        // The resolved query (not the raw pronoun) drove recall.
        Assert.Contains("resolved pronoun to 'where does iceland live'",
            mind.LastTrace!.Note, StringComparison.Ordinal);
        Assert.NotNull(mind.LastTrace!.Note);
        Assert.Contains("resolved", mind.LastTrace!.Note!, StringComparison.Ordinal);
    }

    // ---- FEATURE 35: debate module -------------------------------------------------

    [Fact]
    public void Debate_Weighs_Evidence_From_Both_Sides()
    {
        var mind = SmallMind();
        mind.Memory!.Remember("morning coffee tastes wonderful and bright",
            MemoryKind.LongTerm, importance: 0.8, source: "test");
        mind.Memory!.Remember("late coffee makes me tense and restless",
            MemoryKind.LongTerm, importance: 0.8, source: "test");

        var verdict = DebateEngine.Weigh("should I drink coffee",
            mind.Memory!.Recall("drink coffee", 5));

        Assert.Equal("drink coffee", verdict.Topic);
        Assert.Equal(1, verdict.Pro);
        Assert.Equal(1, verdict.Con);
        Assert.Equal("it depends", verdict.Side);
        Assert.Contains("case FOR", verdict.Render());
        Assert.Contains("case AGAINST", verdict.Render());
    }

    [Fact]
    public void Debate_Is_Answered_For_Should_Questions()
    {
        var mind = SmallMind();
        mind.Memory!.Remember("exercise feels great and bright", MemoryKind.LongTerm,
            importance: 0.8, source: "test");
        var reply = mind.Observe("should I exercise more");
        Assert.Contains("both sides", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("debate", mind.LastTrace!.StyleName);
    }

    // ---- FEATURE 50: dream mode -------------------------------------------------------

    [Fact]
    public void Dream_Rehearses_Dialogues_And_Consolidates()
    {
        var mind = SmallMind();
        mind.TrainAll(new[]
        {
            "#dialog hello there | greetings, traveler",
            "#dialog how are you | steady and curious",
        });
        mind.Observe("today the team had a great win");

        var report = mind.Dream(4);
        Assert.Contains(report, r => r.StartsWith("rehearsed: hello there"));
        Assert.Contains(report, r => r.StartsWith("rehearsed: how are you"));
        Assert.Contains(report, r => r.StartsWith("consolidated —"));
    }

    // ---- FEATURE 43: error diary ----------------------------------------------------------

    [Fact]
    public void Noted_Mistakes_Surface_On_Matching_Situations()
    {
        var mind = SmallMind();
        Assert.True(mind.NoteMistake("what is the capital of france", "say paris"));
        var reply = mind.Observe("quick question: what is the capital of france");
        Assert.Contains("note to self", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("say paris", reply.Content, StringComparison.OrdinalIgnoreCase);

        // Unrelated situations stay clean.
        var clean = mind.Observe("tell me about the tide");
        Assert.DoesNotContain("note to self", clean.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Negative_Feedback_Auto_Captures_The_Mistake()
    {
        var mind = SmallMind();
        mind.TrainAll(new[] { "#dialog hello | hi there" });
        mind.Observe("hello");                       // reply to be judged
        mind.Process(Stimulus.Feedback(-1));         // judged badly
        var again = mind.Observe("hello");
        Assert.Contains("note to self", again.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("be careful this time", again.Content, StringComparison.OrdinalIgnoreCase);
    }
}
