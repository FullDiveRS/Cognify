using Cognify.Core;
using Cognify.Emotions;

namespace Cognify.Tests;

/// <summary>
/// Round 13 — honesty, time, tone, night-life: knowledge boundaries,
/// calendar awareness, emotion-aware style, dream journal.
/// </summary>
public class Round13Tests
{
    private static Mind SmallMind() => MindBuilder.Create("R13")
        .WithMemory().WithReasoning().WithEmotions().Build();

    // ---- FEATURE 19: knowledge boundaries ---------------------------------

    [Fact]
    public void Unknown_Lookup_Questions_Get_An_Honest_Boundary()
    {
        var mind = SmallMind();
        var reply = mind.Observe("what is a quokka?");
        Assert.Contains("don't actually know", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("quokka", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("boundary", mind.LastTrace!.StyleName);
    }

    [Fact]
    public void Taught_Facts_Still_Win_Over_The_Boundary()
    {
        var mind = SmallMind();
        mind.TrainAll(new[] { "a quokka is a small Australian marsupial" });
        var reply = mind.Observe("what is a quokka?");
        Assert.DoesNotContain("don't actually know", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("marsupial", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 49: calendar awareness -----------------------------------

    [Fact]
    public void Date_Questions_Are_Answered_From_The_Clock()
    {
        var mind = SmallMind();
        mind.Clock = static () => new DateTime(2026, 12, 19, 10, 0, 0);
        var reply = mind.Observe("what day is it today?");
        Assert.Contains("today is Saturday, December 19, 2026", reply.Content);
        Assert.Equal("calendar", mind.LastTrace!.StyleName);
    }

    // ---- FEATURE 51: dream journal ------------------------------------------

    [Fact]
    public void Dreams_Are_Journaled_And_Visitable()
    {
        var mind = SmallMind();
        Assert.Equal(0, mind.DreamJournal.Count);
        mind.Observe("what did you dream about?");
        Assert.Contains("haven't dreamed yet", mind.LastResponse!.Content);

        mind.TrainAll(new[] { "#dialog say the night sky | the night sky over the harbour" });
        mind.Dream(4);
        Assert.Equal(1, mind.DreamJournal.Count);

        var reply = mind.Observe("what did you dream about?");
        Assert.Contains("my last dream", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("night sky", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(mind.RecentDreams(3));
    }

    // ---- FEATURE 44: emotion-aware style ---------------------------------------

    [Fact]
    public void Replies_Bend_Toward_The_Speaker_Feeling()
    {
        var sad = SmallMind();
        var sadReply = sad.Observe("I am so sad and lonely today, I keep crying over the loss");
        Assert.StartsWith("I'm sorry", sadReply.Content, StringComparison.OrdinalIgnoreCase);

        var glad = SmallMind();
        var gladReply = glad.Observe("I am elated and thrilled, this is absolutely wonderful news!");
        Assert.StartsWith("That's wonderful!", gladReply.Content, StringComparison.OrdinalIgnoreCase);

        var calm = SmallMind();
        var calmReply = calm.Observe("tell me about the weather");
        Assert.False(calmReply.Content.StartsWith("I'm sorry", StringComparison.OrdinalIgnoreCase));
        Assert.False(calmReply.Content.StartsWith("That's wonderful!", StringComparison.OrdinalIgnoreCase));
    }
}
