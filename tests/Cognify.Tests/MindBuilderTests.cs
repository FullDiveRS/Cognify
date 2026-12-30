using Cognify.Core;

namespace Cognify.Tests;

/// <summary>Tests for the fluent MindBuilder and the Mind kernel.</summary>
public class MindBuilderTests
{
    [Fact]
    public void Create_WithName_BuildsMind()
    {
        using var mind = MindBuilder.Create("TestMind").Build();
        Assert.Equal("TestMind", mind.Name);
        Assert.StartsWith("mind-", mind.Id);
        Assert.Equal(0, mind.CycleCount);
    }

    [Fact]
    public void Create_WithBlankName_Throws()
    {
        Assert.Throws<MindConfigurationException>(() => MindBuilder.Create("  ").Build());
    }

    [Fact]
    public void DefaultMind_HasNoModules()
    {
        using var mind = MindBuilder.Create("Minimal").Build();
        Assert.Empty(mind.Modules);
    }

    [Fact]
    public void WithAllModules_AttachesAllCapabilities()
    {
        using var mind = MindBuilder.Create("Full").WithAllModules().Build();
        // ROUND 36: human_skills rides WithAllModules again (round-33 drift
        // fixed) — the 20 capabilities + the self-improvement module riding
        // on learning.
        Assert.Equal(21, mind.Modules.Count);
        Assert.True(mind.HasModule<Cognify.Skills.HumanSkillsModule>());
        Assert.True(mind.HasModule<Cognify.Emotions.EmotionModule>());
        Assert.True(mind.HasModule<Cognify.Reasoning.ReasoningModule>());
        Assert.True(mind.HasModule<Cognify.Thinking.ThinkingModule>());
        Assert.True(mind.HasModule<Cognify.Learning.SelfLearningModule>());
        Assert.True(mind.HasModule<Cognify.Memory.MemoryModule>());
        Assert.True(mind.HasModule<Cognify.Goals.GoalModule>());
        Assert.True(mind.HasModule<Cognify.Personality.PersonalityModule>());
        Assert.True(mind.HasModule<Cognify.Perception.VisionModule>());
        Assert.True(mind.HasModule<Cognify.Audio.AudioModule>());
        Assert.True(mind.HasModule<Cognify.Embeddings.EmbeddingModule>());
        Assert.True(mind.HasModule<Cognify.Multilingual.MultilingualModule>());
        Assert.True(mind.HasModule<Cognify.Tools.ToolModule>());
        Assert.True(mind.HasModule<Cognify.Code.CodeModule>());
        Assert.True(mind.HasModule<Cognify.Generation.MediaGenerationModule>());
        Assert.True(mind.HasModule<Cognify.CodingAgent.CodingAgentModule>());
        Assert.True(mind.HasModule<Cognify.DataAnalytics.DataAnalyticsModule>());
        Assert.True(mind.HasModule<Cognify.Music.MusicModule>());
        Assert.True(mind.HasModule<Cognify.Security.SecurityModule>());
        Assert.True(mind.HasModule<Cognify.Translation.TranslationModule>());
    }

    [Fact]
    public void Modules_RunInOrder()
    {
        using var mind = MindBuilder.Create("Ordered").WithAllModules().Build();
        var orders = mind.Modules.Select(m => m.Order).ToList();
        Assert.Equal(orders.OrderBy(o => o), orders);
    }

    [Fact]
    public void TypedAccessors_WorkWhenEnabled_AreNullWhenDisabled()
    {
        using var full = MindBuilder.Create("Full").WithAllModules().Build();
        Assert.NotNull(full.EmotionalState);
        Assert.NotNull(full.Knowledge);
        Assert.NotNull(full.Memory);
        Assert.NotNull(full.GoalSystem);
        Assert.NotNull(full.Learning);
        Assert.NotNull(full.Stream);
        Assert.NotNull(full.Personality);

        using var bare = MindBuilder.Create("Bare").Build();
        Assert.Null(bare.EmotionalState);
        Assert.Null(bare.Knowledge);
    }

    [Fact]
    public void Process_BareMind_ProducesFallbackResponse()
    {
        using var mind = MindBuilder.Create("Bare").Build();
        var response = mind.Process("hello world");
        Assert.False(string.IsNullOrWhiteSpace(response.Content));
        Assert.Equal(1, mind.CycleCount);
        Assert.Equal(-1, response.StyleId); // fallback style
    }

    [Fact]
    public void CycleCompleted_EventFires()
    {
        using var mind = MindBuilder.Create("Events").Build();
        MindResponse? captured = null;
        mind.CycleCompleted += (_, e) => captured = e.Response;
        mind.Process("trigger");
        Assert.NotNull(captured);
        Assert.Equal(1, captured!.CycleNumber);
    }

    [Fact]
    public void ModuleError_DoesNotStopCycle()
    {
        using var mind = MindBuilder.Create("Errors").Build();
        mind.AttachModule(new ExplodingModule());
        string? failed = null;
        mind.ModuleError += (_, e) => failed = e.ModuleName;
        var response = mind.Process("still works");
        Assert.Equal("exploder", failed);
        Assert.False(string.IsNullOrWhiteSpace(response.Content));
    }

    private sealed class ExplodingModule : CognitiveModuleBase
    {
        public override string Name => "exploder";
        public override int Order => 1;
        public override void Process(CognitiveContext context) =>
            throw new InvalidOperationException("boom");
    }

    [Fact]
    public void CustomModule_CanRespond()
    {
        using var mind = MindBuilder.Create("Custom")
            .WithModule(new EchoModule())
            .Build();
        var response = mind.Process("anything");
        Assert.Equal("echo:anything", response.Content);
        Assert.Equal(99, response.StyleId);
    }

    private sealed class EchoModule : CognitiveModuleBase
    {
        public override string Name => "echo";
        public override int Order => 99;
        public override void Process(CognitiveContext context) =>
            context.Response = new ResponseDraft($"echo:{context.Stimulus.Content}", 1.0, 99, "echo");
    }

    [Fact]
    public async Task ProcessAsync_Works()
    {
        using var mind = MindBuilder.Create("Async").Build();
        var response = await mind.ProcessAsync(Stimulus.Text("hi"));
        Assert.False(string.IsNullOrWhiteSpace(response.Content));
    }

    // ---- Observe + Stats: parity with the Python twin --------------------

    [Fact]
    public void Observe_FeedsTheCycleWithoutDemandingAnAnswer()
    {
        using var mind = MindBuilder.Create("Watcher").WithMemory().WithReasoning().Build();
        var response = mind.Observe("sparrows are birds");
        Assert.False(string.IsNullOrWhiteSpace(response.Content));
        Assert.Equal(1, mind.CycleCount);
        // The observation is remembered like any other statement.
        Assert.NotNull(mind.Memory!.Recall("sparrows", max: 3).FirstOrDefault());
        // And taught as a fact via the reasoning module's own parse step.
        Assert.Equal(1, mind.Reasoning!.Knowledge.FactCount);
    }

    [Fact]
    public void Stats_MirrorsThePythonTwinShape()
    {
        using var mind = MindBuilder.Create("Mirror")
            .WithThinking().WithReasoning().WithMemory().WithEmotions()
            .WithGoals(g => g.AddGoal("learn sailing", priority: 0.8))
            .WithPersonality(p => p.Traits(openness: 0.7))
            .WithSelfLearning()
            .Build();
        mind.Teach("birds are animals");
        mind.Observe("hello world");
        mind.EmotionalState!.Feel(Cognify.Emotions.EmotionType.Joy, 0.3);

        var stats = mind.Stats();
        Assert.Equal("Mirror", stats["name"]);
        Assert.True((int)stats["cycles"]! >= 1);
        Assert.Equal(1, stats["facts"]);
        Assert.True((int)stats["memories"]! >= 2);
        Assert.Equal(1, stats["goals_open"]);

        var capabilities = (System.Collections.IEnumerable)stats["capabilities"]!;
        Assert.Contains(capabilities.Cast<string>(), c => c == "reasoning");

        var personality = Assert.IsType<Dictionary<string, double>>(stats["personality"]);
        Assert.Equal(5, personality.Count);
        Assert.Equal(0.7, personality["openness"], 6);

        // The Python twin keeps emotion keys snake_case ("high_spirits").
        var emotions = Assert.IsType<Dictionary<string, double>>(stats["emotions"]);
        Assert.Contains("joy", emotions.Keys);

        var thinking = Assert.IsType<Dictionary<string, object?>>(stats["thinking"]);
        Assert.True((bool)thinking["enabled"]!);
        Assert.Equal(50, ((Dictionary<string, int>)thinking["level_budgets"]!)["low"]);

        var expression = Assert.IsType<Dictionary<string, object?>>(stats["expression"]);
        Assert.Contains("show_thinking", expression.Keys);

        var learning = Assert.IsType<Dictionary<string, object?>>(stats["learning"]);
        Assert.Contains("neural_weight", learning.Keys);
    }
}
