using Cognify.Core;
using Cognify.Emotions;
using Cognify.Learning;
using Cognify.Memory;

namespace Cognify.Tests;

/// <summary>
/// Round 10 — inner life, memory dynamics, self-awareness: slow mood with
/// mood-congruent recall, deliberate forgetting, prospective memory,
/// curiosity goals, typo tolerance, morphology, length governor,
/// confidence calibration, self-model, explanation trace.
/// </summary>
public class Round10Tests
{
    private static Mind SmallMind() => MindBuilder.Create("R10")
        .WithMemory().WithReasoning().WithEmotions().Build();

    private static EmotionalState Feel(EmotionType type, double amount)
    {
        var state = new EmotionalState();
        state.Feel(type, amount);
        return state;
    }

    // ---- FEATURE 1 + 2: slow mood + mood-congruent recall -----------------

    [Fact]
    public void SlowMood_Sours_On_Repeated_Negatives_And_Recovers()
    {
        var mood = new SlowMood();
        Assert.Equal("steady", mood.Word());
        for (int i = 0; i < 6; i++)
            mood.Update(Feel(EmotionType.Sadness, 0.8), StimulusKind.Feedback);
        Assert.True(mood.Valence < -0.2, $"valence {mood.Valence}");
        Assert.Equal("tense", mood.Word());
        double sour = mood.Valence;
        for (int i = 0; i < 12; i++)
            mood.Update(null, StimulusKind.Text);          // decay toward neutral
        Assert.True(mood.Valence > sour, "mood recovers toward neutral by decay");
    }

    [Fact]
    public void Recall_Ordering_Follows_Mood()
    {
        var mood = new SlowMood();
        var records = new List<Memory.MemoryRecord>
        {
            new("the team had a great win today", MemoryKind.Episodic, 0.5, EmotionType.Joy, 0.4, "test"),
            new("he failed the exam and felt bad", MemoryKind.Episodic, 0.5, EmotionType.Sadness, 0.4, "test"),
            new("the meeting is at four", MemoryKind.Episodic, 0.5, null, 0.0, "test"),
        };
        mood.Update(Feel(EmotionType.Sadness, 0.9), StimulusKind.Feedback);
        mood.Update(Feel(EmotionType.Sadness, 0.9), StimulusKind.Feedback);
        mood.Update(Feel(EmotionType.Sadness, 0.9), StimulusKind.Feedback);
        var ordered = mood.OrderRecall(records);
        Assert.True(ordered[0].Content.Contains("bad") || ordered[0].Content.Contains("failed"),
            $"first under low mood: {ordered[0].Content}");
        for (int i = 0; i < 6; i++)
            mood.Update(Feel(EmotionType.Joy, 0.9), StimulusKind.Feedback);
        var ordered2 = mood.OrderRecall(records);
        Assert.True(ordered2[0].Content.Contains("great") || ordered2[0].Content.Contains("win"),
            $"first under bright mood: {ordered2[0].Content}");
    }

    // ---- FEATURE 3: deliberate forgetting ----------------------------------

    [Fact]
    public void ForgetWeakest_Archives_Weak_Memories_Without_Deleting()
    {
        var mind = SmallMind();
        mind.Memory!.Remember("the vault code is 4471", MemoryKind.LongTerm,
            importance: 0.1, source: "test");
        mind.Memory!.Remember("my strongest promise: feed the cat", MemoryKind.LongTerm,
            importance: 0.95, source: "test");
        var archived = mind.ForgetWeakest(10);
        Assert.Contains(archived, m => m.Content.Contains("vault code"));
        Assert.True(mind.Memory!.ArchivedCount >= 1);
        // The past is shelved, not burned: a strong query still raises it.
        var raised = mind.Memory!.Recall("vault code");
        Assert.Contains(raised, m => m.Content.Contains("4471"));
    }

    // ---- FEATURE 11: prospective memory -------------------------------------

    [Fact]
    public void Reminder_Fires_When_Trigger_Appears()
    {
        var mind = SmallMind();
        Assert.True(mind.AddReminder("rent money", "pay the rent before Friday"));
        Assert.Equal(1, mind.Reminders.Pending);

        var before = mind.Observe("hello there");
        Assert.DoesNotContain("rent", before.Content, StringComparison.OrdinalIgnoreCase);

        var fired = mind.Observe("let's talk about the rent money situation");
        Assert.Contains("pay the rent before Friday", fired.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, mind.Reminders.Pending);          // one-shot consumed
    }

    // ---- FEATURE 6: curiosity engine ----------------------------------------

    [Fact]
    public void Curiosity_Creates_A_Goal_For_Unknown_Word_And_Completes_It()
    {
        var mind = MindBuilder.Create("Curious")
            .WithMemory().WithReasoning().WithEmotions().WithGoals().Build();
        for (int i = 0; i < 3; i++)
            mind.Observe("tell me about quixotic adventures please");

        mind.CuriosityScanForTest(8);
        var goal = mind.GoalSystem?.AllGoals()
            .FirstOrDefault(g => g.Name == "learn about quixotic");
        Assert.NotNull(goal);

        mind.TrainAll(new[] { "#vocab quixotic = idealistic and impractical" });
        mind.CuriosityScanForTest(16);
        Assert.True(mind.Curiosity.TopGaps().All(g => g.Word != "quixotic"));
    }

    // ---- FEATURE 21: typo tolerance ------------------------------------------

    [Fact]
    public void Typos_Fold_To_Known_Words_And_Nonsense_Does_Not()
    {
        var known = new HashSet<string> { "hello", "there", "friend", "weather" };
        Assert.Equal("hello there friend", InputRepair.FoldTypos("helo there friend", known));
        Assert.Equal("weather there", InputRepair.FoldTypos("wheather there", known));
        // Distance-2 gibberish stays untouched — never invents words.
        Assert.Equal("xyzzyq there", InputRepair.FoldTypos("xyzzyq there", known));
    }

    [Fact]
    public void Typo_In_Dialogue_Still_Finds_Trained_Reply()
    {
        var mind = SmallMind();
        mind.TrainAll(new[] { "#dialog hello there | greetings, traveler" });
        var reply = mind.Observe("hello theer");
        Assert.Contains("traveler", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 22: morphology ----------------------------------------------

    [Fact]
    public void Morphology_Answers_Unknown_Words_From_Known_Parts()
    {
        var mind = SmallMind();
        mind.TrainAll(new[] { "#vocab happy = feeling glad and pleased" });
        var reply = mind.Observe("what does unhappiness mean");
        Assert.Contains("happy", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 28: length governor ------------------------------------------

    [Fact]
    public void Governor_Trims_Long_Replies_For_Small_Talk()
    {
        Assert.Equal(1, ResponseGovernor.TargetSentences("hi"));
        Assert.Equal(2, ResponseGovernor.TargetSentences("what is a transformer"));
        Assert.Equal(3, ResponseGovernor.TargetSentences(
            "explain, in detail, how the attention mechanism works and why it needs positional encoding, please"));
        string longReply = "One. Two. Three. Four.";
        Assert.Equal("One. Two.", ResponseGovernor.Trim(longReply, 2));
    }

    // ---- FEATURE 37: calibration -----------------------------------------------

    [Fact]
    public void Calibration_Tracks_Brier_And_Reports_OverConfidence()
    {
        var tracker = new CalibrationTracker();
        for (int i = 0; i < 10; i++) tracker.Record(0.9, i % 2 == 0);
        Assert.True(tracker.BrierScore() > 0.2);
        Assert.Contains("over-confident", tracker.Report());
        var good = new CalibrationTracker();
        for (int i = 0; i < 20; i++) good.Record(i % 2 == 0 ? 0.9 : 0.1, i % 2 == 0);
        Assert.True(good.BrierScore() < 0.1);
    }

    // ---- FEATURE 41: self-model ---------------------------------------------------

    [Fact]
    public void Can_You_Questions_Get_Honest_Answers()
    {
        var mind = SmallMind();
        Assert.Contains("yes", mind.Observe("can you remember things").Content,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not yet", mind.Observe("can you juggle flaming torches").Content,
            StringComparison.OrdinalIgnoreCase);
        mind.RegisterSkill("write haiku poetry", new[] { "haiku", "poem" }, 0.8);
        Assert.Contains("haiku", mind.Observe("can you write a haiku poem").Content,
            StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 45: explanation trace ---------------------------------------------

    [Fact]
    public void Why_Did_You_Say_That_Renders_The_Decision_Path()
    {
        var mind = SmallMind();
        mind.TrainAll(new[] { "#dialog what is cognify | a small mind, built from scratch" });
        mind.Observe("what is cognify");
        var why = mind.Observe("why did you say that");
        Assert.Contains("trained dialogue", why.Content);
        Assert.Contains("confidence", why.Content);
    }
}
