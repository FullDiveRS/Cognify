using Cognify.Core;
using Cognify.Export;
using Cognify.Learning;

namespace Cognify.Tests;

/// <summary>
/// FinoNext — the llama-family architecture knobs (RMSNorm, RoPE, SwiGLU,
/// grouped-query attention, no biases, AdamW): the math branches, the training
/// loop and the exported GGUF. The equivalence and export checks are exact;
/// the arc test is the same acid test that once exposed every serving bug on
/// the classic architecture, now run on the llama-style one.
/// </summary>
public class FinoNextTests
{
    /// <summary>The llama-style recipe at unit-test scale.</summary>
    private static TransformerConfig NextConfig(int seed = 11) => new()
    {
        Dim = 32,
        Heads = 4,
        KvHeads = 2,
        Layers = 2,
        ContextLen = 20,
        FfnMult = 2,
        Dropout = 0.0,
        LearningRate = 0.02,
        Seed = seed,
        BatchSize = 8,
        MaxWindowsPerEpoch = 256,
        Norm = NormKind.RmsNorm,
        Position = PositionKind.Rope,
        Ffn = FfnKind.SwiGlu,
        Biases = false,
        WeightDecay = 0.01,
    };

    private static readonly string[] TrainLines =
    [
        "the cat sat on the mat",
        "the dog sat on the rug",
        "the cat ran to the mat",
    ];

    [Fact]
    public void Gqa_With_All_Kv_Heads_Computes_Exactly_The_Mha_Graph()
    {
        // KvHeads = Heads is mathematically the classic full multi-head layout:
        // same seed, same data, same training — the two models must agree to
        // the last bit (the GQA branch reuses the MHA indexing when kv == h).
        var mha = new TransformerLM(NextConfig() with { KvHeads = 0 });
        var gqa = new TransformerLM(NextConfig() with { KvHeads = 4 });
        foreach (var line in TrainLines)
        {
            mha.Observe(line);
            gqa.Observe(line);
        }
        var options = new TransformerTrainOptions { Epochs = 3, ValidationFraction = 0 };
        mha.Train(options);
        gqa.Train(options);

        var ids = new List<int> { 6, 7, 8 };   // "the cat sat" — first observed words
        var a = mha.PredictNextIds(ids, 5, includeSpecials: true);
        var b = gqa.PredictNextIds(ids, 5, includeSpecials: true);
        Assert.Equal(a.Count, b.Count);
        for (int i = 0; i < a.Count; i++)
        {
            Assert.Equal(a[i].TokenId, b[i].TokenId);
            Assert.Equal(a[i].Probability, b[i].Probability, 12);
        }
    }

    [Fact]
    public void Llama_Style_Training_Reduces_Loss_With_AdamW_And_Cosine()
    {
        var lm = new TransformerLM(NextConfig());
        foreach (var line in TrainLines) lm.Observe(line);
        var report = lm.Train(new TransformerTrainOptions
        {
            Epochs = 12,
            WarmupEpochs = 2,
            CosineMinFraction = 0.1,
            ValidationFraction = 0,
        });
        Assert.True(report.FinalLoss < report.InitialLoss,
            $"loss must fall ({report.InitialLoss:F3} -> {report.FinalLoss:F3})");
        // The schedule is visible in the report: warmup ramps up, cosine ends
        // at the floor fraction of the base rate.
        Assert.True(report.LearningRates![0] < report.LearningRates![1],
            "warmup must ramp the rate up");
        Assert.True(report.LearningRates![^1] < 0.11 * 0.02 + 1e-9,
            $"cosine must end near the floor (got {report.LearningRates![^1]:F5})");
    }

    [Fact]
    public void Parameter_Count_Matches_The_Llama_Style_Tensors_Exactly()
    {
        // Dim 8 / Heads 2 / KvHeads 1 / Layers 1 / FfnMult 2, vocab 6 (word
        // specials only), ctx 6, RoPE (no position table), no biases, SwiGlu:
        // wte 6*8 = 48; per block: ln1 8, wq 64, wk 32 (kv 8), wv 32, wo 64,
        // ln2 8, f1/f3/f2 = 3 * (16*8) = 384; lnf 8 → 648.
        var lm = new TransformerLM(new TransformerConfig
        {
            Dim = 8, Heads = 2, KvHeads = 1, Layers = 1, ContextLen = 6, FfnMult = 2,
            Norm = NormKind.RmsNorm, Position = PositionKind.Rope,
            Ffn = FfnKind.SwiGlu, Biases = false,
        });
        Assert.Equal(648, lm.ParameterCount);
    }

    [Fact]
    public void Llama_Style_Snapshot_Roundtrip_Restores_The_Distribution()
    {
        var lm = new TransformerLM(NextConfig());
        foreach (var line in TrainLines) lm.Observe(line);
        lm.Train(3);
        var json = lm.Serialize();
        var restored = new TransformerLM(NextConfig());
        Assert.True(restored.TryRestore(json));
        var ids = new List<int> { 6, 7, 8 };
        var a = lm.PredictNextIds(ids, 3, includeSpecials: true);
        var b = restored.PredictNextIds(ids, 3, includeSpecials: true);
        Assert.Equal(a.Count, b.Count);
        for (int i = 0; i < a.Count; i++)
        {
            Assert.Equal(a[i].TokenId, b[i].TokenId);
            // Serialize rounds weights to 6 decimals (the library's snapshot
            // precision contract) — probabilities agree to that precision.
            Assert.Equal(a[i].Probability, b[i].Probability, 6);
        }
    }

    [Fact]
    public void Llama_Style_Export_Produces_A_Loadable_Llama_Gguf()
    {
        var mind = MindBuilder.Create("FinoNextTest")
            .WithTransformer(c => c with
            {
                Dim = 16, Heads = 4, KvHeads = 2, Layers = 1, ContextLen = 12,
                FfnMult = 2, Dropout = 0.0, LearningRate = 0.02,
                Norm = NormKind.RmsNorm, Position = PositionKind.Rope,
                Ffn = FfnKind.SwiGlu, Biases = false, WeightDecay = 0.01,
            })
            .WithThinking(t => t.At(ThinkingLevel.Medium).UpTo(ThinkingCeiling.Only3).Enable(true))
            .Build();
        foreach (var arc in EffortTrainingLines.GenerateArcs(repeatsPerLevel: 1))
            mind.ObserveDialogue(arc.User, arc.Thought, arc.Answer, arc.Effort);
        mind.TrainDeepModel(new TransformerTrainOptions
        {
            Epochs = 12, LearningRate = 0.02, Decay = 0.995,
            BoundaryWindowCopies = 3, RestoreBest = false, ValidationFraction = 0,
        });

        string path = Path.Combine(Path.GetTempPath(),
            $"finonext-test-{Guid.NewGuid():N}.gguf");
        try
        {
            var result = MindExporter.ExportGgufForLlamaCpp(mind, path,
                new ExportOptions { ModelName = "FinoNextTest", LlamaCppContextLength = 2048 });
            Assert.True(File.Exists(path));
            Assert.Equal(2048, result.ContextLength);

            var report = GgufDiagnostics.Inspect(path);
            Assert.True(report.SpecValid, report.Render());
            Assert.Equal("llama", report.Architecture);
            Assert.True(report.LoadableByStockLlamaCpp, report.Render());
            Assert.True(report.Issues.Count == 0, report.Render());

            // The tensor set of the llama graph: no biases, no position table,
            // gate + up + down per block. TiedHead (default) omits
            // output.weight — llama.cpp reuses token_embd as the head.
            Assert.Equal(2 + 9, report.TensorCount);       // embd + 1 block + output_norm
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Dialogue_Arcs_Teach_The_Think_Protocol_On_The_Llama_Style_Model()
    {
        // The acid test that once exposed the close-decision gap, the LR decay
        // death and the position-interpolation bug on the classic architecture
        // — now on RMSNorm + RoPE + SwiGLU + GQA weights.
        var lm = new TransformerLM(NextConfig());
        foreach (var arc in EffortTrainingLines.GenerateArcs(repeatsPerLevel: 3))
            lm.ObserveDialogue(arc.User, arc.Thought, arc.Answer, arc.Effort);
        lm.Train(new TransformerTrainOptions
        {
            Epochs = 90,
            LearningRate = 0.02,
            WarmupEpochs = 2,
            CosineMinFraction = 0.1,
            BoundaryWindowCopies = 3,
            RestoreBest = false,
            ValidationFraction = 0,
        });

        var vocab = lm.ExportVocab();
        var ids_ = new Dictionary<string, int>(vocab.Select((t, i) => KeyValuePair.Create(t, i)));
        int Word(string w) => ids_[w];
        var cue = new List<int> { Word("user"), Word("hello"), TransformerLM.EosTokenId,
            Word("assistant"), Word("thought"), TransformerLM.ThinkTokenId };

        // 1. The close DECISION: cue + thought, no </think> in the prefix —
        //    the model must emit the marker itself.
        var prefix = new List<int>(cue);
        prefix.AddRange("i weigh the words".Split(' ').Select(Word));
        var top = lm.PredictNextIds(prefix, 5, includeSpecials: true);
        Assert.NotEmpty(top);
        Assert.True(top[0].TokenId == TransformerLM.ThinkEndTokenId,
            "the model must predict </think> after the thought ends, got: " +
            string.Join(" ", top.Select(a => $"{a.Token}:{a.Probability:F3}")));

        // 2. The answer bridge: after </think> the trained answer follows.
        var closed = new List<int>(cue);
        closed.AddRange("i weigh the words".Split(' ').Select(Word));
        closed.Add(TransformerLM.ThinkEndTokenId);
        var afterClose = lm.PredictNextIds(closed, 5);
        Assert.NotEmpty(afterClose);
        Assert.True(afterClose[0].Token == "hello",
            "expected 'hello' after </think>, got: " +
            string.Join(" ", afterClose.Select(a => $"{a.Token}:{a.Probability:F3}")));
    }
}
