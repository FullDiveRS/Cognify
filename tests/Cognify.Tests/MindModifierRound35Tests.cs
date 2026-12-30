// ROUND 35 — MindModifier back in Main, the two modify options, and the
// mindbuilder tool (python twin: tests/test_round35_mindmodifier_core.py).
using Cognify.Core;
using Cognify.ModelMod;
using Xunit;

public class MindModifierRound35Tests
{
    private static string TinyGguf(string path)
    {
        var rng = new Random(11);
        double[] Norm() { var v = new double[8]; Array.Fill(v, 1.0); return v; }
        double[] Rand(int n) => Enumerable.Range(0, n).Select(_ => (rng.NextDouble() - 0.5) * 0.1).ToArray();
        var tensors = new Dictionary<string, Tensor>
        {
            ["blk.0.attn_norm.weight"] = Tensor.FromDoubles(Norm(), new[] { 8 }),
            ["blk.0.attn_q.weight"] = Tensor.FromDoubles(Rand(64), new[] { 8, 8 }),
            ["token_embd.weight"] = Tensor.FromDoubles(Rand(128), new[] { 16, 8 }),
        };
        new GgufFile().Write(path, tensors,
            new Dictionary<string, object> { ["general.name"] = "tiny-r35" });
        return path;
    }

    // -- the move -----------------------------------------------------------
    [Fact]
    public void ModelMod_Lives_In_The_Main_Assembly()
    {
        Assert.Equal(typeof(Mind).Assembly, typeof(ModelModifier).Assembly);
        Assert.Equal(typeof(Mind).Assembly, typeof(GgufFile).Assembly);
    }

    // -- option 2: modify an existing .gguf model file ------------------------
    [Fact]
    public void ForGguf_Describes_And_Applies_Tensor_Surgery()
    {
        var dir = Path.Combine(Path.GetTempPath(), "r35-cs", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var src = TinyGguf(Path.Combine(dir, "tiny.gguf"));

        var mm = MindModifier.ForGguf(src)
            .ScaleNorms(1.5, "norm")
            .QuantizeInt8("q_proj");
        var plan = mm.Describe();
        Assert.Contains("tiny.gguf", plan);
        Assert.Contains("norm", plan);

        var reports = mm.Apply();
        Assert.Single(reports);
        Assert.Contains("model-surgery", reports[0]);
        Assert.Contains(">>", reports[0]);

        var saved = mm.BuildToFile();
        Assert.True(File.Exists(saved), saved);
        var st = new SafeTensorFile().Read(saved);
        // gguf names map to HF style on load — the surgery survives
        var normName = st.Names().First(n => n.Contains("input_layernorm"));
        var norm = st.Get(normName).AsDoubles();
        Assert.All(norm, v => Assert.Equal(1.5, v, 5));
        Assert.Contains(st.Names(), n => n.Contains("q_proj.weight.scale"));
    }

    [Fact]
    public void BindGguf_Runs_Both_Options()
    {
        var dir = Path.Combine(Path.GetTempPath(), "r35-cs", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var src = TinyGguf(Path.Combine(dir, "tiny.gguf"));

        using var mind = MindBuilder.Create("R35").Build();
        var mm = mind.Modify()
            .WithKnowledge(new[] { "cal runs on honest falsifications" })
            .BindGguf(src)
            .ScaleNorms(1.2, "norm");
        var reports = mm.Apply();
        Assert.Contains(reports, r => r.StartsWith("[model-surgery]"));
        Assert.Contains(reports, r => r.StartsWith("[teach]"));
    }

    // -- the mindbuilder tool: MindBuilder-like calling BY the model ---------
    [Fact]
    public void MindBuilderTool_Edits_The_Mind()
    {
        using var mind = MindBuilder.Create("R35").WithGoals().Build();
        var reply = MindTools.TryInvoke(mind, "@mindbuilder(trait openness 0.9)")?.Item2 ?? "";
        Assert.Contains("set_trait", reply);

        reply = MindTools.TryInvoke(mind, "@mindbuilder(teach whales are mammals)")?.Item2 ?? "";
        Assert.Contains("teach", reply);

        reply = MindTools.TryInvoke(mind, "@mindbuilder(goal stay curious)")?.Item2 ?? "";
        Assert.Contains("goal added", reply);

        reply = MindTools.TryInvoke(mind, "@mindbuilder(nonsense op)")?.Item2 ?? "";
        Assert.Contains("operations are", reply);
    }

    [Fact]
    public void MindBuilderTool_Gguf_Ops_On_A_Bound_File()
    {
        var dir = Path.Combine(Path.GetTempPath(), "r35-cs", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var src = TinyGguf(Path.Combine(dir, "tiny.gguf"));

        using var mind = MindBuilder.Create("R35").WithGgufModel(src).Build();
        var reply = MindTools.TryInvoke(mind, "gguf scale norm 1.4")?.Item2 ?? "";
        Assert.Contains("model-surgery", reply);
        Assert.Contains("saved", reply);
        var saved = reply[(reply.LastIndexOf("saved ") + 6)..].Split(' ')[0];
        Assert.True(File.Exists(saved), saved);
    }

    [Fact]
    public void MindBuilderTool_Gguf_Without_A_Binding_Is_Honest()
    {
        using var mind = MindBuilder.Create("R35").Build();
        var reply = MindTools.TryInvoke(mind, "gguf scale norm 1.4")?.Item2 ?? "";
        Assert.Contains("no .gguf model bound", reply);
    }

    [Fact]
    public void Explicit_Call_Speaks_In_The_Pipeline()
    {
        using var mind = MindBuilder.Create("R35").WithGoals().Build();
        var response = mind.Ask("@mindbuilder(goal write the tests)");
        Assert.Contains("goal added", response.Content);
        Assert.Equal("tool", response.StyleName);
        // the tool also rides the mind's ToolModule registry when attached
    }

    [Fact]
    public void Non_Tool_Asks_Never_Invoke_The_Tool()
    {
        using var mind = MindBuilder.Create("R35").Build();
        var response = mind.Ask("what is a fox?");
        Assert.NotEqual("tool", response.StyleName);
    }
}
