// ROUND 36 — the fleet is an addon, the Add(ModuleName) family on an
// existing .gguf, and WithDepthDistillation on the main MindBuilder
// (python twin: tests/test_round36_fleet_addon_and_add_module.py).
using Cognify.Core;
using Cognify.Extension.Addons;
using Cognify.ModelMod;
using Xunit;

public class Round36Tests
{
    private static string TinyGguf(string path)
    {
        var rng = new Random(36);
        double[] Norm() { var v = new double[8]; Array.Fill(v, 1.0); return v; }
        double[] Rand(int n) => Enumerable.Range(0, n).Select(_ => (rng.NextDouble() - 0.5) * 0.1).ToArray();
        var tensors = new Dictionary<string, Tensor>
        {
            ["blk.0.attn_norm.weight"] = Tensor.FromDoubles(Norm(), new[] { 8 }),
            ["blk.0.attn_q.weight"] = Tensor.FromDoubles(Rand(64), new[] { 8, 8 }),
            ["token_embd.weight"] = Tensor.FromDoubles(Rand(128), new[] { 16, 8 }),
        };
        new GgufFile().Write(path, tensors,
            new Dictionary<string, object> { ["general.name"] = "tiny-r36" });
        return path;
    }

    private static (string Src, string Out) TempPair()
    {
        var dir = Path.Combine(Path.GetTempPath(), "r36-cs", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var src = TinyGguf(Path.Combine(dir, "tiny.gguf"));
        return (src, Path.Combine(dir, "out.safetensors"));
    }

    private static Dictionary<string, string> Meta(string path)
        => new SafeTensorFile().Read(path).Metadata;

    // -- the fleet is an addon now -----------------------------------------
    [Fact]
    public void Core_Builder_Has_No_Fleet_Surface()
    {
        // compile-time honesty: these methods live on FleetMindBuilder only.
        var b = MindBuilder.Create("core");
        Assert.IsNotType<FleetMindBuilder>(b);
        using var mind = b.WithMemory().WithReasoning().Build();
        Assert.Equal(0, mind.Fleet.Count);
    }

    [Fact]
    public void FleetMindBuilder_Is_The_Addons_MindBuilder()
    {
        var mind = FleetMindBuilder.Create("fleet")
            .Describe("party tricks")
            .WithMemory().WithReasoning().WithEmotions()
            .WithRhymeBook().WithLanguageBook().WithCoinFlipper()
            .Build();
        Assert.Equal(3, mind.Fleet.Count);
        Assert.Contains("hat", mind.Observe("rhyme with cat").Content, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(mind.Observe("flip a coin").Content));
    }

    [Fact]
    public void Fleet_Contract_Is_Core_Owned()
    {
        // core keeps the runner contract; the addons implement it.
        Assert.Equal(typeof(Mind).Assembly, typeof(IMicroFleetModule).Assembly);
        Assert.Equal(typeof(Mind).Assembly, typeof(MindFleet).Assembly);
        Assert.Equal(typeof(FleetMindBuilder).Assembly, typeof(Cognify.Fleet.MicroModule).Assembly);
    }

    // -- Add(ModuleName) on an existing .gguf ------------------------------
    [Fact]
    public void AddThinking_Writes_Ceiling_And_Budget()
    {
        var (src, outPath) = TempPair();
        var reports = MindModifier.ForGguf(src, outPath)
            .AddThinking(ThinkingLevel.High, ThinkingCeiling.Only3)
            .Apply();
        Assert.Contains(reports, r => r.Contains("add_thinking"));
        var meta = Meta(outPath);
        Assert.Equal("true", meta["cognify.thinking.enabled"]);
        Assert.Equal("high", meta["cognify.thinking.level"]);
        Assert.Equal("only3", meta["cognify.thinking.ceiling"]);
        Assert.Equal(200, int.Parse(meta["cognify.thinking.budget"]));
    }

    [Fact]
    public void AddToolCalling_Injects_The_Mindbuilder_Spec()
    {
        var (src, outPath) = TempPair();
        MindModifier.ForGguf(src, outPath)
            .AddToolCalling()
            .AddMemory()
            .Apply();
        var meta = Meta(outPath);
        Assert.Equal("true", meta["cognify.tool_calling.enabled"]);
        Assert.Equal("mindbuilder", meta["cognify.tool_calling.tool"]);
        Assert.Equal("true", meta["cognify.memory.enabled"]);
        Assert.Contains("tool_calling", meta["cognify.modules.added"]);
        Assert.Contains("memory", meta["cognify.modules.added"]);
    }

    [Fact]
    public void AddModule_By_Name_And_Unknown_Is_Honest()
    {
        var (src, _) = TempPair();
        var mm = MindModifier.ForGguf(src);
        mm.AddModule("reasoning").AddModule("tool_use");
        Assert.Contains("reasoning", mm.Describe());
        var ex = Assert.Throws<CognifyException>(() => mm.AddModule("smell"));
        Assert.Contains("unknown module", ex.Message);
        var ex2 = Assert.Throws<CognifyException>(() => mm.AddModule("personality"));
        Assert.Contains("needs a trait", ex2.Message);
    }

    [Fact]
    public void Add_Family_Requires_A_Bound_Model()
    {
        using var mind = MindBuilder.Create("M").Build();
        var ex = Assert.Throws<CognifyException>(
            () => new MindModifier(mind).AddThinking());
        Assert.Contains("bind", ex.Message);
    }

    [Fact]
    public void Add_Personality_Goals_Learning_Knowledge_Tags()
    {
        var (src, outPath) = TempPair();
        MindModifier.ForGguf(src, outPath)
            .AddPersonality("Openness", 0.9)
            .AddGoals("learn daily")
            .AddLearning(0.2)
            .AddKnowledge("whales are mammals")
            .Apply();
        var meta = Meta(outPath);
        Assert.Equal("openness", meta["cognify.personality.trait"]);
        Assert.Equal("0.9", meta["cognify.personality.value"]);
        Assert.Equal("learn daily", meta["cognify.goals.goals"]);
        Assert.Equal("0.2", meta["cognify.learning.rate"]);
        Assert.Contains("whales are mammals", meta["cognify.knowledge.lines"]);
    }

    [Fact]
    public void Model_Surgery_Prefix_Is_Honest()
    {
        // round-35 regression: the report prefix was corrupted to a typo.
        var (src, outPath) = TempPair();
        var reports = MindModifier.ForGguf(src, outPath)
            .ScaleNorms(1.1).Apply();
        Assert.Contains(reports, r => r.StartsWith("[model-surgery]"));
        var saved = MindModifier.ForGguf(src, outPath).ScaleNorms(1.1).BuildToFile();
        Assert.True(File.Exists(saved));
    }

    // -- depth distillation names ------------------------------------------
    [Fact]
    public void MindModifier_AddDepthDistillation_Queues_And_Applies()
    {
        using var mind = MindBuilder.Create("D")
            .WithTransformer(c => c with { Dim = 16, Heads = 2, Layers = 1, Loop = 3 })
            .Build();
        mind.TrainAll(new[] { "the sky is blue", "grass is green", "fire is hot" });
        var mm = new MindModifier(mind)
            .AddDepthDistillation(new[] { "the sky is blue", "grass is green" },
                teacherLoop: 3, studentLoop: 1, epochs: 1);
        Assert.Contains("distillation", mm.Describe());
        var reports = mm.Apply();
        Assert.Contains(reports, r => r.Contains("distillation:"));
        Assert.Equal(1, mind.NeuralLanguageModel.Config.Loop);
    }

    [Fact]
    public void MindModifier_WithDepthDistillation_Is_The_Legacy_Alias()
    {
        using var mind = MindBuilder.Create("D").Build();
        mind.TrainAll(new[] { "a", "b c", "d e f" });
        var reports = new MindModifier(mind)
            .WithDepthDistillation(new[] { "a b" }, teacherLoop: 2, studentLoop: 1, epochs: 1)
            .Apply();
        Assert.Contains(reports, r => r.Contains("distillation:"));
    }

    [Fact]
    public void Builder_WithDepthDistillation_Distills_At_Build_Time()
    {
        using var mind = MindBuilder.Create("Distilled")
            .WithDepthDistillation(
                new[] { "the sky is blue today", "the grass is green outside",
                        "the fire is hot inside", "the sea is cold tonight" },
                teacherLoop: 3, studentLoop: 1, epochs: 1)
            .Build();
        Assert.NotNull(mind.DepthDistillationReport);
        Assert.Contains("distillation:", mind.DepthDistillationReport);
        Assert.Contains("->1", mind.DepthDistillationReport);
        Assert.Equal(1, mind.NeuralLanguageModel.Config.Loop);
    }

    [Fact]
    public void Builder_WithDepthDistillation_Validates()
    {
        Assert.Throws<MindConfigurationException>(() =>
            MindBuilder.Create("x").WithDepthDistillation(teacherLoop: 2, studentLoop: 2));
        Assert.Throws<MindConfigurationException>(() =>
            MindBuilder.Create("x").WithDepthDistillation(teacherLoop: 9, studentLoop: 1));
    }

    [Fact]
    public void Builder_WithDepthDistillation_Empty_Pool_Skips_Honestly()
    {
        using var mind = MindBuilder.Create("Empty").WithDepthDistillation().Build();
        Assert.NotNull(mind.DepthDistillationReport);
        Assert.Contains("skipped", mind.DepthDistillationReport);
    }

    // -- WithAllModules drift fix ------------------------------------------
    [Fact]
    public void WithAllModules_Enables_HumanSkills_Again()
    {
        // round-33 split drift: human_skills stopped riding WithAllModules.
        using var mind = MindBuilder.Create("Full")
            .WithAllModules()
            .Without("audio", "tools", "generation", "code")
            .Build();
        Assert.True(mind.HasModule<Cognify.Thinking.ThinkingModule>());
        Assert.Contains(mind.Modules, m => m.Name.Contains("human", StringComparison.OrdinalIgnoreCase)
                                           || m.Name.Contains("skill", StringComparison.OrdinalIgnoreCase));
    }
}
