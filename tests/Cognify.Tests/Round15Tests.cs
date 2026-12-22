using Cognify.Core;
using Cognify.Learning;

namespace Cognify.Tests;

/// <summary>
/// Round 15 — input guards, preference learning, social protocol,
/// abbreviation expansion.
/// </summary>
public class Round15Tests
{
    private static Mind SmallMind() => MindBuilder.Create("R15")
        .WithMemory().WithReasoning().WithEmotions().Build();

    // ---- FEATURES 97/98: guards -------------------------------------------

    [Fact]
    public void Silence_Is_Acknowledged()
    {
        var mind = SmallMind();
        var reply = mind.Observe("   ");
        Assert.Contains("here", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("guard", mind.LastTrace!.StyleName);
    }

    [Fact]
    public void Duplicate_Is_Called_Out()
    {
        var mind = SmallMind();
        mind.Observe("good morning");
        var second = mind.Observe("good morning");
        Assert.Contains("twice", second.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 99: breadth ---------------------------------------------

    [Fact]
    public void Very_Long_Input_Gets_Breadth()
    {
        var mind = SmallMind();
        var longText = string.Join(' ', Enumerable.Repeat("please consider this detail", 20));
        var reply = mind.Observe(longText);
        Assert.Contains("a lot", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 79: preference learning ------------------------------------

    [Fact]
    public void Preferences_Are_Learned_And_Acknowledged()
    {
        var mind = SmallMind();
        var like = mind.Observe("i like green tea");
        Assert.Contains("green tea", like.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(mind.Preferences.Likes, l => l.Contains("green tea", StringComparison.OrdinalIgnoreCase));

        var dislike = mind.Observe("i hate loud noise");
        Assert.Contains("loud noise", dislike.Content, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(mind.Preferences.Dislikes);
    }

    // ---- FEATURES 80/81/84: social protocol -----------------------------------

    [Fact]
    public void Sad_News_Gets_Empathy()
    {
        var mind = SmallMind();
        var reply = mind.Observe("i feel really exhausted today");
        Assert.Contains("sorry", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Good_News_Is_Celebrated()
    {
        var mind = SmallMind();
        var reply = mind.Observe("i passed my driving test");
        Assert.Contains("congratulations", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Compliments_Get_Gracious_Thanks()
    {
        var mind = SmallMind();
        var reply = mind.Observe("you're awesome");
        Assert.Contains("thank", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 66: abbreviations --------------------------------------------

    [Fact]
    public void Abbreviations_Are_Expanded()
    {
        Assert.StartsWith("by the way", InputRepair.ExpandAbbreviations("btw the sky is blue"));
        Assert.StartsWith("for your information", InputRepair.ExpandAbbreviations("FYI"));
    }
}
