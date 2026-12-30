using Cognify.Core;
using Cognify.Extension.Addons;
using Cognify.Fleet;

namespace Cognify.Tests;

/// <summary>
/// ROUND 22 — the fleet: all fifty micro-modules, the stateful
/// companions and the addons. See FEATURES3.md for the catalog.
/// ROUND 36 — the fleet is an ADDON: the with_* surface lives on the
/// addons MindBuilder (Cognify.Extension.Addons.FleetMindBuilder); the
/// core MindBuilder builds fleet-free minds honestly.
/// </summary>
public class FleetTests
{
    private static Mind Build(params Func<FleetMindBuilder, FleetMindBuilder>[] mods)
    {
        var b = FleetMindBuilder.Create("fleet").WithMemory().WithReasoning().WithEmotions();
        foreach (var m in mods) b = m(b);
        return b.Build();
    }

    private static IEnumerable<(string Name, Func<FleetMindBuilder, FleetMindBuilder> With, string Input, string Expect)> Rows()
    {
        yield return ("rhyme", b => b.WithRhymeBook(), "rhyme with cat", "hat");
        yield return ("opposite", b => b.WithOpposites(), "what is the opposite of hot?", "cold");
        yield return ("synonym", b => b.WithSynonyms(), "another word for happy?", "glad");
        yield return ("translate", b => b.WithTranslator(), "how do you say hello in spanish?", "hola");
        yield return ("acronym-meaning", b => b.WithAcronymMeanings(), "what does NASA stand for?", "Aeronautics");
        yield return ("capital", b => b.WithCapitalCities(), "what is the capital of France?", "Paris");
        yield return ("currency", b => b.WithCurrencyBook(), "what is the currency of Japan?", "yen");
        yield return ("language", b => b.WithLanguageBook(), "what language do they speak in Brazil?", "Portuguese");
        yield return ("emoji", b => b.WithEmojiBook(), "emoji for coffee", "☕");
        yield return ("zodiac", b => b.WithZodiac(), "zodiac sign for march 15?", "Pisces");
        yield return ("birthstone", b => b.WithBirthstones(), "birthstone for april?", "diamond");
        yield return ("color-mix", b => b.WithColorMixing(), "what do red and blue make?", "purple");
        yield return ("metaphor", b => b.WithMetaphors(), "metaphor for love?", "fire");
        yield return ("simile", b => b.WithSimiles(), "simile for brave?", "lion");
        yield return ("morse", b => b.WithMorse(), "morse code for sos", "---");
        yield return ("spelling", b => b.WithSpellingBee(), "spell elephant", "e-l-e-p-h-a-n-t");
        yield return ("leetspeak", b => b.WithLeetspeak(), "say elephant in leetspeak", "3l3ph4n7");
        yield return ("pig-latin", b => b.WithPigLatin(), "pig latin for elephant", "elephantway");
        yield return ("backwards", b => b.WithBackwardsSpeaker(), "say python backwards", "nohtyp");
        yield return ("acronymize", b => b.WithAcronymMaker(), "acronym for mind built with code", "MBWC");
        yield return ("letter-count", b => b.WithLetterCounter(), "how many letters in elephant?", "8 letters");
        yield return ("word-count", b => b.WithWordCounter(), "how many words in the quick brown fox?", "4 words");
        yield return ("palindrome", b => b.WithPalindromeCheck(), "is level a palindrome?", "is yes");
        yield return ("pluralize", b => b.WithPluralizer(), "what is the plural of leaf?", "leaves");
        yield return ("shout", b => b.WithShouter(), "shout hello there", "HELLO THERE");
        yield return ("whisper", b => b.WithWhisperer(), "whisper HELLO THERE", "... hello there.");
        yield return ("reading-time", b => b.WithReadingTime(), "reading time for " + string.Join(" ", Enumerable.Repeat("word", 45)), "1 minute");
        yield return ("roman-to", b => b.WithRomanNumerals(), "roman numeral for 49?", "XLIX");
        yield return ("roman-from", b => b.WithRomanNumerals(), "what is XIV in numbers?", "14");
        yield return ("binary-to", b => b.WithBinary(), "binary for 42?", "101010");
        yield return ("binary-from", b => b.WithBinary(), "what is 101010 in decimal?", "42");
        yield return ("prime", b => b.WithPrimeCheck(), "is 97 prime?", "97 is");
        yield return ("factors", b => b.WithPrimeCheck(), "prime factors of 84?", "2 × 2 × 3 × 7");
        yield return ("gcd", b => b.WithGcdLcm(), "gcd of 12 and 18?", "is 6.");
        yield return ("lcm", b => b.WithGcdLcm(), "lcm of 4 and 6?", "is 12.");
        yield return ("percent", b => b.WithPercentOf(), "what percent of 120 is 30?", "25%");
        yield return ("tip", b => b.WithTipCalc(), "tip on a 40 dollar bill at 15 percent?", "46.00");
        yield return ("split", b => b.WithSplitBill(), "split 90 dollars between 4 people?", "22.50");
        yield return ("age", b => b.WithAgeFromYear(), "how old is someone born in 1990?",
            DateTime.UtcNow.Year.ToString());
        yield return ("weekday", b => b.WithWeekdayOf(), "what weekday was 2024-01-01?", "Monday");
        yield return ("days-between", b => b.WithDaysBetween(), "how many days between 2024-01-01 and 2024-03-01?", "60 days");
        yield return ("today", b => b.WithDateToday(), "what is the date today?", DateTime.UtcNow.Year.ToString());
        yield return ("nickname", b => b.WithNicknameForge(), "nickname for alexandra?", "Lexi");
        yield return ("joke", b => b.WithJokeBook(), "tell me a joke", "scarecrow");
        yield return ("pun", b => b.WithPunBook(), "pun about time", "unwind");
        yield return ("magic8", b => b.WithMagic8ball(), "magic 8 ball, will it rain?", "certain");
        yield return ("dice", b => b.WithDiceRoller(), "roll a dice", "5");
        yield return ("coin", b => b.WithCoinFlipper(), "flip a coin", "heads");
        yield return ("rps", b => b.WithRockPaperScissors(), "rock paper scissors rock", "I win");
        yield return ("riddle-ask", b => b.WithRiddleBook(), "tell me a riddle", "keys");
    }

    [Fact]
    public void Fleet_Registry_Can_Hold_All_Fifty()
    {
        // Fifty distinct builder methods exist and all attach.
        var all = FleetMindBuilder.Create("all");
        foreach (var (_, with, _, _) in Rows()) all = with(all);
        using var mind50 = all.Build();
        Assert.Equal(50, mind50.Fleet.Count);
        using var bare = Build();
        Assert.Empty(bare.FleetState);
    }

    [Fact]
    public void All_Fifty_Fleet_Modules_Respond()
    {
        foreach (var (name, with, input, expect) in Rows())
        {
            using var mind = with(FleetMindBuilder.Create("fleet")).Build();
            var reply = mind.Observe(input).Content;
            Assert.True(reply.Contains(expect, StringComparison.OrdinalIgnoreCase),
                $"{name}: got '{reply}', wanted '{expect}'");
        }
    }

    // ---- stateful companions ---------------------------------------------

    [Fact]
    public void Notes_Round_Trip()
    {
        using var mind = Build(b => b.WithNoteKeeper());
        Assert.Contains("noted", mind.Observe("note to self: buy milk").Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("buy milk", mind.Observe("what are my notes?").Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void List_Round_Trip()
    {
        using var mind = Build(b => b.WithListBook());
        mind.Observe("add milk to my list");
        Assert.Contains("milk", mind.Observe("show my list").Content, StringComparison.OrdinalIgnoreCase);
        mind.Observe("remove milk from my list");
        Assert.Contains("empty", mind.Observe("show my list").Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Pronouns_Round_Trip()
    {
        using var mind = Build(b => b.WithPronounBook());
        mind.Observe("my pronouns are they/them");
        Assert.Contains("they/them", mind.Observe("what are my pronouns?").Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Riddle_Answer_Reveal()
    {
        using var mind = Build(b => b.WithRiddleBook());
        mind.Observe("tell me a riddle");
        Assert.Contains("piano", mind.Observe("what is the answer to the riddle?").Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Number_Guess_Round()
    {
        using var mind = Build(b => b.WithNumberGuess());
        Assert.Contains("1 and 100", mind.Observe("play number guess").Content);
        Assert.Contains("got it", mind.Observe("is it 42").Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Dice_And_Coin_Multi()
    {
        using var mind = Build(b => b.WithDiceRoller(), b2 => b2.WithCoinFlipper());
        Assert.Contains("total", mind.Observe("roll 3 dice").Content, StringComparison.OrdinalIgnoreCase);
        var reply = mind.Observe("flip 4 coins").Content;
        Assert.Contains("heads", reply, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("tails", reply, StringComparison.OrdinalIgnoreCase);
    }

    // ---- the addons -------------------------------------------------------

    [Fact]
    public void Kb_Access_Tracking()
    {
        using var mind = Build();
        mind.Observe("a quokka is a marsupial");
        mind.Observe("what do you know about a quokka?");
        Assert.Contains("quokka", mind.Knowledge!.MostAccessed(3));
        Assert.True(mind.Knowledge.Touch("quokka") >= 2);
    }

    [Fact]
    public void Tool_Audit()
    {
        using var mind = FleetMindBuilder.Create("audit").WithMemory().WithReasoning().WithTools().Build();
        mind.InvokeTool("clock", null);
        Assert.NotEmpty(mind.ToolAudit());
    }

    [Fact]
    public void Confidence_Trend_And_Snapshot()
    {
        using var mind = Build(b => b.WithJokeBook());
        for (var i = 0; i < 4; i++) mind.Observe("tell me a joke");
        Assert.True(double.IsFinite(mind.ConfidenceTrend()));
        var snapshot = mind.StatsSnapshot();
        Assert.True((int)snapshot["fleet_modules"] == 1);
        Assert.True((int)snapshot["cycles"] >= 4);
    }

    [Fact]
    public void Set_Induction_Toggles()
    {
        using var mind = Build();
        var before = mind.Config.Reasoning.AllowInduction;
        mind.SetInduction(!before);
        Assert.Equal(!before, mind.Config.Reasoning.AllowInduction);
    }
}
