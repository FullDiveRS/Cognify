using Cognify.Core;

namespace Cognify.Tests;

/// <summary>
/// Round 17 — knowledge services: quiz mode with spaced repetition,
/// conversation summary, list/comparison rendering, contradiction
/// detection, and the citation habit.
/// </summary>
public class Round17Tests
{
    private static Mind SmallMind() => MindBuilder.Create("R17")
        .WithMemory().WithReasoning().WithEmotions().Build();

    // ---- FEATURES 91/92: quiz mode -----------------------------------------

    [Fact]
    public void Quiz_Mode_Asks_And_Checks()
    {
        var mind = SmallMind();
        mind.Observe("a quokka is a marsupial");

        var ask = mind.Observe("quiz me");
        Assert.Contains("quokka", ask.Content, StringComparison.OrdinalIgnoreCase);

        var answer = mind.Observe("it is a marsupial");
        Assert.Contains("correct", answer.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Quiz_With_No_Facts_Is_Honest()
    {
        var mind = SmallMind();
        var reply = mind.Observe("quiz me");
        Assert.Contains("nothing to quiz", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 93: summary ------------------------------------------------

    [Fact]
    public void Summary_Mode_Works()
    {
        var mind = SmallMind();
        mind.Observe("i love hiking in the mountains");
        mind.Observe("we should visit Norway next spring");
        var reply = mind.Observe("summarize our conversation");
        Assert.Contains("thread so far", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 88: list what you know ---------------------------------------

    [Fact]
    public void List_What_You_Know_Renders_Facts()
    {
        var mind = SmallMind();
        mind.Observe("a quokka is a marsupial");
        var reply = mind.Observe("list what you know about quokka");
        Assert.Contains("quokka", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("marsupial", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void List_With_No_Facts_Is_Honest()
    {
        var mind = SmallMind();
        var reply = mind.Observe("what do you know about zorp?");
        Assert.Contains("nothing", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 89: comparison -----------------------------------------------

    [Fact]
    public void Comparison_Renders_Both_Sides()
    {
        var mind = SmallMind();
        mind.Observe("a quokka is a marsupial");
        mind.Observe("a wallaby is a marsupial");
        mind.Observe("a wallaby has strong legs");
        var reply = mind.Observe("compare quokka and wallaby");
        Assert.Contains("quokka", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("wallaby", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(":", reply.Content);
    }

    // ---- FEATURE 57: contradiction detection ------------------------------------

    [Fact]
    public void Contradictions_Are_Flagged()
    {
        var mind = SmallMind();
        mind.Observe("a quokka is a marsupial");
        var second = mind.Observe("a quokka is a bird");
        Assert.Contains("previously", second.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 95: citation habit ---------------------------------------------

    [Fact]
    public void Answers_Credit_What_Was_Taught()
    {
        var mind = SmallMind();
        mind.Observe("a quokka is a marsupial");
        var reply = mind.Observe("what is a quokka?");
        Assert.Contains("taught me", reply.Content, StringComparison.OrdinalIgnoreCase);
    }
}
