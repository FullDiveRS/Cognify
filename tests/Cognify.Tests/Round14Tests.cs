using Cognify.Core;

namespace Cognify.Tests;

/// <summary>
/// Round 14 — social polish and self-access: humor, politeness protocol,
/// goal reflection, inner monologue. Also the round-13 fix: a teaching
/// turn is acknowledged no matter which style replies.
/// </summary>
public class Round14Tests
{
    private static Mind SmallMind() => MindBuilder.Create("R14")
        .WithMemory().WithReasoning().WithEmotions().WithGoals(
            g => g.AddGoal("make the user smile", 0.9, "kindness")).Build();

    // ---- FEATURE 17: humor -------------------------------------------------

    [Fact]
    public void Joke_Requests_Get_A_Joke_From_The_Book()
    {
        var mind = SmallMind();
        var first = mind.Observe("tell me a joke");
        Assert.Equal("humor", mind.LastTrace!.StyleName);
        Assert.Contains("?", first.Content);

        var second = mind.Observe("tell me another joke");
        Assert.NotEqual(first.Content, second.Content);
    }

    // ---- FEATURE 21: politeness protocol -------------------------------------

    [Fact]
    public void Gratitude_Is_Welcomed_And_Please_Is_Honored()
    {
        var mind = SmallMind();
        var thanks = mind.Observe("thank you for everything");
        Assert.Contains("welcome", thanks.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("polite", mind.LastTrace!.StyleName);

        var pleased = mind.Observe("please tell me what you can do");
        Assert.StartsWith("Of course", pleased.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 38: goal reflection ------------------------------------------

    [Fact]
    public void The_Mind_Can_Reflect_On_Its_Goals()
    {
        var mind = SmallMind();
        var reply = mind.Observe("what are your goals?");
        Assert.Contains("make the user smile", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("priority", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 32: inner monologue --------------------------------------------

    [Fact]
    public void The_Mind_Can_Replay_Its_Thought_Stream()
    {
        var mind = SmallMind();
        mind.Observe("what is on your mind?");
        var quiet = mind.LastResponse!.Content;
        Assert.False(quiet.Contains("inner monologue", StringComparison.OrdinalIgnoreCase));

        var thinking = MindBuilder.Create("R14T")
            .WithMemory().WithReasoning().WithEmotions()
            .WithThinking(t => t.Steps(3)).Build();
        thinking.Observe("hello there");
        var reply = thinking.Observe("what are you thinking about?");
        Assert.Contains("inner monologue", reply.Content, StringComparison.OrdinalIgnoreCase);
    }
}
