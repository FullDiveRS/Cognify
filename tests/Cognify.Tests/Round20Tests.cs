using Cognify.Core;

namespace Cognify.Tests;

/// <summary>
/// Round 20 — the last FEATURES2 backlog: spelling confidence (61),
/// sentence-shape variety (62), third-party facts (64) and the
/// verbatim-echo audit (67).
/// </summary>
public class Round20Tests
{
    private static Mind SmallMind() => MindBuilder.Create("R20")
        .WithMemory().WithReasoning().WithEmotions().Build();

    // ---- FEATURE 62: sentence-shape variety ----------------------------------

    [Fact]
    public void Acknowledgments_Rotate()
    {
        Assert.NotEqual(Round20Helpers.AcknowledgmentFor(0), Round20Helpers.AcknowledgmentFor(1));
        Assert.Equal(Round20Helpers.AcknowledgmentFor(0), Round20Helpers.AcknowledgmentFor(5));
    }

    [Fact]
    public void Promises_Rotate_And_Keep_The_Marker()
    {
        Assert.NotEqual(Round20Helpers.PromiseFor(0, 1), Round20Helpers.PromiseFor(1, 1));
        Assert.Contains("new fact", Round20Helpers.PromiseFor(3, 2));
    }

    [Fact]
    public void Teaching_Turns_Never_Repeat_The_Template()
    {
        var mind = SmallMind();
        var replies = new List<string>();
        foreach (var line in new[] { "2 + 2 is 4", "3 + 3 is 6", "10 + 10 is 20", "5 + 5 is 10" })
            replies.Add(mind.Observe(line).Content);
        for (var i = 0; i < replies.Count; i++)
            for (var j = i + 1; j < replies.Count; j++)
                Assert.NotEqual(replies[i], replies[j]);
    }

    // ---- FEATURE 61: spelling confidence ------------------------------------------

    [Fact]
    public void FoldNotes_Name_The_Correction()
    {
        Assert.Equal(" (I read \"teh\" as \"the\")",
            Round20Helpers.FoldNote("i like teh cat", "i like the cat"));
        Assert.Null(Round20Helpers.FoldNote("same text", "same text"));
    }

    [Fact]
    public void Folded_Typos_Are_Named_In_The_Reply()
    {
        var mind = SmallMind();
        mind.Train("fluffy", "soft and gentle");
        var reply = mind.Observe("i like the flufy cat");
        Assert.Contains("I read", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 64: third-party facts ------------------------------------------------

    [Fact]
    public void Remember_That_Stores_A_Fact_About_A_Person()
    {
        var mind = SmallMind();
        var reply = mind.Observe("remember that bob is a chef");
        Assert.Contains("bob", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(mind.Knowledge!.Query("bob", null, null).FirstOrDefault());
        var who = mind.Observe("who did i mention?");
        Assert.Contains("bob", who.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Person_Index_Is_Honest_When_Empty()
    {
        var mind = SmallMind();
        var who = mind.Observe("who did i mention?");
        Assert.Contains("no names", who.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 67: verbatim-echo audit -------------------------------------------------

    [Fact]
    public void Unframed_Echoes_Get_Framing()
    {
        var verdict = Round20Helpers.Check(
            "the quick brown fox jumps over lazy dogs",
            "the quick brown fox jumps over lazy dogs");
        Assert.NotNull(verdict);
        Assert.StartsWith("I heard you:", verdict!.Framed);

        Assert.Null(Round20Helpers.Check("short", "short"));
        Assert.Null(Round20Helpers.Check(
            "the quick brown fox jumps over lazy dogs",
            "I registered 'the quick brown fox jumps over lazy dogs' as new."));
        Assert.Null(Round20Helpers.Check(
            "the quick brown fox jumps over lazy dogs",
            "Foxes are quick; dogs are lazy by nature, mostly."));
    }
}
