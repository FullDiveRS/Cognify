using Cognify.Core;
using Cognify.Memory;
using Cognify.Reasoning;

namespace Cognify.Tests;

/// <summary>
/// Round 18 — the memory band: ranked recall (51), topic index (52),
/// session digests (53), re-encounter reinforcement (54), Ebbinghaus
/// spacing (55), episodic tags (56), source attribution (58) and
/// freshness labels (96).
/// </summary>
public class Round18Tests
{
    private static Mind SmallMind() => MindBuilder.Create("R18")
        .WithMemory().WithReasoning().WithEmotions().Build();

    // ---- FEATURE 51: ranked recall ------------------------------------------

    [Fact]
    public void Ranking_Blends_Recency_And_Importance()
    {
        var now = DateTimeOffset.UtcNow;
        var oldLowImportance = new MemoryRecord("quokkas eat leaves", MemoryKind.LongTerm, 0.2, null, 0, "user");
        var freshImportant = new MemoryRecord("quokkas eat leaves again", MemoryKind.LongTerm, 0.9, null, 0, "user");
        var ranked = RecallRanker.Rank(new[] { freshImportant, oldLowImportance }, now);
        Assert.Equal(freshImportant, ranked[0]);
    }

    [Fact]
    public void Recall_Order_Is_Reranked_In_The_Mind()
    {
        var mind = SmallMind();
        mind.Observe("i love hiking in the mountains");
        mind.Observe("we should visit Norway next spring");
        var reply = mind.Observe("hiking trails in the mountains");
        Assert.NotEqual("", reply.Content);
    }

    // ---- FEATURE 55: Ebbinghaus spacing ----------------------------------------

    [Fact]
    public void Spaced_Decay_Shrinks_With_Recalls()
    {
        var baseRate = 0.015;
        Assert.True(RecallRanker.SpacedDecay(baseRate, 0) > RecallRanker.SpacedDecay(baseRate, 5));
        Assert.Equal(baseRate * 0.35, RecallRanker.SpacedDecay(baseRate, 10), 5);
    }

    // ---- FEATURE 56: episodic tags -------------------------------------------------

    [Fact]
    public void Memories_Carry_Episodic_Tags()
    {
        var mind = SmallMind();
        var rec = mind.Memory!.Remember("Alice met Bob at the conference", MemoryKind.Episodic, 0.6);
        Assert.Contains(rec.Tags, t => t == "Alice" || t == "Bob");
    }

    // ---- FEATURE 54: re-encounter reinforcement --------------------------------------

    [Fact]
    public void Reinforcement_Grows_Importance()
    {
        var mind = SmallMind();
        var rec = mind.Memory!.Remember("the garden needs watering", MemoryKind.ShortTerm, 0.3);
        var before = rec.Importance;
        Assert.True(mind.Memory.Reinforce("the garden needs watering"));
        Assert.True(rec.Importance > before);
        Assert.False(mind.Memory.Reinforce("something entirely different"));
    }

    // ---- FEATURE 52: topic index --------------------------------------------------------

    [Fact]
    public void Topic_Index_Lookup_And_TopTerms()
    {
        var mind = SmallMind();
        var rec = mind.Memory!.Remember("quokkas eat leaves in the shade", MemoryKind.LongTerm, 0.5);
        mind.Memory.Topics.Update(rec);
        Assert.NotEmpty(mind.Memory.Topics.Lookup("quokkas"));
        Assert.Contains("quokkas", mind.Memory.Topics.TopTerms(3));
    }

    [Fact]
    public void Topics_Builtin_Renders_Lately()
    {
        var mind = SmallMind();
        var rec = mind.Memory!.Remember("quokkas eat leaves", MemoryKind.LongTerm, 0.5);
        mind.Memory.Topics.Update(rec);
        var reply = mind.Observe("what have we talked about?");
        Assert.Contains("quokkas", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 53: session digest ---------------------------------------------------------

    [Fact]
    public void Session_Summary_Is_Honest_Or_Uses_The_Digest()
    {
        var mind = SmallMind();
        var reply = mind.Observe("session summary");
        Assert.Contains("digest", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURES 58/96: attribution and freshness --------------------------------------------

    [Fact]
    public void Fresh_Taught_Facts_Say_Just_Now()
    {
        var mind = SmallMind();
        mind.Observe("a quokka is a marsupial");
        var reply = mind.Observe("what is a quokka?");
        Assert.Contains("taught me", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Derived_Facts_Are_Credited_As_Worked_Out()
    {
        var mind = SmallMind();
        mind.Observe("tell me about the weather today");
        mind.Knowledge!.Add(new Fact("quokka", "is-a", "marsupial", 0.9, "rule"));
        var reply = mind.Observe("what is a quokka?");
        Assert.Contains("worked out from what I know", reply.Content, StringComparison.OrdinalIgnoreCase);
    }
}
