using Cognify.Core;

namespace Cognify.Tests;

/// <summary>
/// Round 16 — quick math (number words, units, percent, dates,
/// self-checked arithmetic) and feedback loops (jokes, corrections,
/// patience).
/// </summary>
public class Round16Tests
{
    private static Mind SmallMind() => MindBuilder.Create("R16")
        .WithMemory().WithReasoning().WithEmotions().Build();

    // ---- FEATURE 65: number words ------------------------------------------

    [Fact]
    public void Number_Words_Are_Comprehended()
    {
        Assert.True(QuickMath.TryNumberWord("twenty-two", out var v1));
        Assert.Equal(22, v1);
        Assert.True(QuickMath.TryNumberWord("two hundred five", out var v2));
        Assert.Equal(205, v2);
        Assert.False(QuickMath.TryNumberWord("quokka", out _));
    }

    [Fact]
    public void Number_Word_Arithmetic_Is_Answered()
    {
        var mind = SmallMind();
        var reply = mind.Observe("what is twenty plus five");
        Assert.Contains("25", reply.Content);
    }

    // ---- FEATURE 75: units --------------------------------------------------

    [Fact]
    public void Units_Convert()
    {
        Assert.True(QuickMath.TryConvert("convert 5 km to miles", out var km));
        Assert.Contains("miles", km);
        Assert.True(QuickMath.TryConvert("100 f to c", out var temp));
        Assert.Contains("37.78", temp);
        Assert.False(QuickMath.TryConvert("5 apples to pears", out _));
    }

    // ---- FEATURE 76: percentages --------------------------------------------

    [Fact]
    public void Percentages_Compute()
    {
        Assert.True(QuickMath.TryPercent("what is 20% of 50", out var r));
        Assert.Contains("10", r);
    }

    // ---- FEATURE 77: date math ----------------------------------------------

    [Fact]
    public void Date_Math_Works()
    {
        Assert.True(QuickMath.TryDateMath("how many days until 2026-12-31",
            new DateTime(2026, 12, 20), out var r));
        Assert.Contains("11", r);
        Assert.True(QuickMath.TryDateMath("how many days since 2026-01-01",
            new DateTime(2026, 12, 20), out var r2));
        Assert.Contains("353", r2);
    }

    // ---- FEATURE 100: self-checked arithmetic ---------------------------------

    [Fact]
    public void Arithmetic_Is_Self_Checked()
    {
        Assert.True(QuickMath.TryArithmetic("12 * 15", out var r));
        Assert.Contains("180", r);
        Assert.Contains("checked twice", r);
    }

    // ---- FEATURE 85: joke feedback loop ---------------------------------------

    [Fact]
    public void Joke_Feedback_Loops()
    {
        var mind = SmallMind();
        mind.Observe("tell me a joke");
        var laugh = mind.Observe("haha that was funny");
        Assert.NotEqual("", laugh.Content);
        Assert.Contains("humor", mind.LastTrace!.StyleName.ToLowerInvariant());

        mind.Observe("tell me another joke");
        var groan = mind.Observe("meh, not funny");
        Assert.Contains("didn't land", groan.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 82: apology protocol ------------------------------------------

    [Fact]
    public void Corrections_Get_Apology()
    {
        var mind = SmallMind();
        var reply = mind.Observe("no, that is wrong");
        Assert.Contains("right", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 83: patience ----------------------------------------------------

    [Fact]
    public void Repeated_Question_Gets_Patient_Tone()
    {
        var mind = SmallMind();
        mind.Observe("do you like music?");
        mind.Observe("moving on");
        var second = mind.Observe("do you like music?");
        Assert.Contains("Happy to go over this again", second.Content,
            StringComparison.OrdinalIgnoreCase);
    }
}
