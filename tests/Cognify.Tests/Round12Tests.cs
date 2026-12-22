using Cognify.Core;
using Cognify.Memory;

namespace Cognify.Tests;

/// <summary>
/// Round 12 — social &amp; self deepening: autobiographical timeline,
/// turn-taking policy, user modeling, idiom handling.
/// </summary>
public class Round12Tests
{
    private static Mind SmallMind() => MindBuilder.Create("R12")
        .WithMemory().WithReasoning().WithEmotions().Build();

    // ---- FEATURE 12: autobiographical timeline ------------------------------

    [Fact]
    public void Timeline_Records_Milestones_And_Vivid_Moments()
    {
        var mind = SmallMind();
        mind.TrainAll(new[] { "#dialog hello | hi there" });
        mind.Process(new Cognify.Core.Stimulus(
            "a shocking and heartbreaking event happened", StimulusKind.Text, 0.9));
        mind.Consolidate(2);

        var story = mind.LifeStory(10);
        Assert.Contains(story, s => s.Contains("learned my first dialogues"));
        Assert.Contains(story, s => s.Contains("vivid moment"));
        Assert.Contains(story, s => s.Contains("consolidated my first memories"));
        // Entries are cycle-stamped, oldest first.
        Assert.All(story, s => Assert.StartsWith("cycle ", s));
    }

    // ---- FEATURE 48: turn-taking policy ----------------------------------------

    [Fact]
    public void Trivial_Back_Channels_Get_A_Brief_Acknowledgment()
    {
        Assert.True(TurnPolicy.IsTrivial("ok"));
        Assert.True(TurnPolicy.IsTrivial("hmm"));
        Assert.False(TurnPolicy.IsTrivial("where is the orca?"));

        var mind = SmallMind();
        var brief = mind.Observe("ok");
        Assert.Equal("noted.", brief.Content);
        Assert.Equal("turn-policy", mind.LastTrace!.StyleName);

        var full = mind.Observe("ok fine, what is cognify");
        Assert.NotEqual("noted.", full.Content);
    }

    // ---- FEATURE 46: user modeling ------------------------------------------------

    [Fact]
    public void User_Model_Observes_The_Speaker()
    {
        var mind = SmallMind();
        mind.Observe("I really love coffee in the morning");
        mind.Observe("coffee again please, I drink coffee daily");
        mind.Observe("this coffee tastes wonderful");

        var profile = mind.Profile();
        Assert.Equal("3", profile["turns"]);
        Assert.Contains("coffee", profile["favorite_topics"]);
        Assert.Equal("positive", profile["mood_trend"]);

        // The model answers "what do you know about me" with what it saw.
        var reply = mind.Observe("what do you know about me");
        Assert.Contains("coffee", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("3 turns", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 25: idiom handler -----------------------------------------------

    [Fact]
    public void Idiom_Meaning_Questions_Are_Answered_From_The_Table()
    {
        var mind = SmallMind();
        var reply = mind.Observe("what does break a leg mean");
        Assert.Contains("good luck", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("idiom", mind.LastTrace!.StyleName);

        var other = mind.Observe("what does piece of cake mean");
        Assert.Contains("very easy", other.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Idioms_In_Ordinary_Text_Get_A_Transparency_Note()
    {
        var mind = SmallMind();
        var reply = mind.Observe("I will perform tonight, break a leg");
        Assert.Contains("I know that idiom", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("good luck", reply.Content, StringComparison.OrdinalIgnoreCase);
        // A trained dialogue answer is trusted to handle the idiom itself.
        mind.TrainAll(new[] { "#dialog break a leg | luck is on your side" });
        var handled = mind.Observe("break a leg");
        Assert.Equal("luck is on your side", handled.Content);
        Assert.DoesNotContain("I know that idiom", handled.Content, StringComparison.OrdinalIgnoreCase);
    }
}
