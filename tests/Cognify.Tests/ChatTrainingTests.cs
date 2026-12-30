using Cognify.Core;
using Cognify.Learning;

namespace Cognify.Tests;

/// <summary>
/// The chat/training fixes: validation-driven early stopping with
/// restore-best, the honest evaluation split (unk targets vs. known-token
/// loss, one scored pair per adjacent token pair), and the dialogue arcs
/// that teach the exported think-marker protocol.
/// </summary>
public class ChatTrainingTests
{
    // Deterministic tiny model; ctx 12 so a dialogue arc fits whole.
    private static TransformerConfig TinyConfig(int seed = 11) => new()
    {
        Dim = 32,
        Heads = 4,
        Layers = 2,
        ContextLen = 20,   // a plain arc (17 tokens) fits whole, user turn included
        FfnMult = 2,
        Dropout = 0.0,
        LearningRate = 0.02,
        Seed = seed,
        BatchSize = 8,
        MaxWindowsPerEpoch = 256,
    };

    private static readonly string[] TrainLines =
    [
        "the cat sat on the mat",
        "the dog sat on the rug",
        "the cat ran to the mat",
    ];

    private static readonly string[] ValLines =
    [
        "the cat sat on the rug",
        "the dog ran to the mat",
    ];

    [Fact]
    public void EarlyStopping_Watches_HeldOut_Loss_And_Restores_Best_Weights()
    {
        var lm = new TransformerLM(TinyConfig());
        foreach (var line in TrainLines) lm.Observe(line);
        // Small validation lines + a huge patience budget the TRAINING loss
        // would happily keep improving through; the run must stop on the
        // held-out loss instead and roll back to its best epoch.
        var report = lm.Train(new TransformerTrainOptions
        {
            Epochs = 200,
            Patience = 4,
            MinDelta = 1e-4,
            ValidationLines = ValLines,
        });
        Assert.True(report.StoppedEarly || report.ValidationLosses![^1] <= report.BestValidationLoss + 1e-9,
            "must stop on the held-out loss, not run every epoch");
        Assert.Equal(report.Epochs, report.ValidationLosses!.Count);
        Assert.True(report.RestoredBest, "restore-best must put the weights back to the best epoch");
        // The exact restore guarantee: scoring the validation lines at the
        // returned weights reproduces the best held-out loss recorded during
        // the run (the same forward-only scoring, deterministic).
        var (loss, _) = lm.Evaluate(ValLines);
        Assert.True(Math.Abs(loss - report.BestValidationLoss!.Value) < 1e-6,
            $"restored weights must score {report.BestValidationLoss:F6}, got {loss:F6}");
    }

    [Fact]
    public void Validation_Fraction_Splits_The_Buffer_Tail_By_Default()
    {
        var lm = new TransformerLM(TinyConfig());
        for (int i = 0; i < 20; i++) lm.Observe(TrainLines[i % TrainLines.Length]);
        var report = lm.Train(new TransformerTrainOptions { Epochs = 3 });
        // Default ValidationFraction 0.15 of 20 items = 3 held-out items →
        // validation was measured even without explicit lines.
        Assert.NotNull(report.ValidationLosses);
        Assert.Equal(3, report.ValidationLosses!.Count);
        Assert.True(report.BestValidationLoss is not null && !double.IsNaN(report.BestValidationLoss.Value));
    }

    [Fact]
    public void Evaluate_Scores_Each_Adjacent_Pair_Exactly_Once()
    {
        var lm = new TransformerLM(TinyConfig());
        foreach (var line in TrainLines) lm.Observe(line);
        lm.Train(5);
        // Framing (no <bos>: prompts run without one): words + <eos> →
        // len = words + 1 → pairs = len - 1 = words.
        var (_, tokens) = lm.Evaluate(ValLines);
        int expected = ValLines.Sum(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Equal(expected, tokens);
    }

    [Fact]
    public void Evaluate_Separates_Unk_Targets_From_The_Known_Token_Loss()
    {
        var lm = new TransformerLM(TinyConfig());
        foreach (var line in TrainLines) lm.Observe(line);
        lm.Train(20);
        // "xylophone" was never observed: its target is <unk>, clamped at
        // 27.63 nats — the detailed report must isolate that from the real
        // learning signal.
        var result = lm.EvaluateDetailed(["the cat saw a xylophone"]);
        Assert.True(result.UnkTokens > 0, "unseen word must surface as an unk target");
        Assert.True(result.KnownTokenLoss < result.Loss,
            $"known-only loss {result.KnownTokenLoss:F3} must beat the unk-clamped {result.Loss:F3}");
        Assert.Equal(Math.Log(lm.VocabularySize), result.UniformLoss, 6);
    }

    [Fact]
    public void Dialogue_Arcs_Teach_The_Think_Markers_And_The_Answer_Bridge()
    {
        var lm = new TransformerLM(TinyConfig());
        foreach (var arc in EffortTrainingLines.GenerateArcs(repeatsPerLevel: 3))
            lm.ObserveDialogue(arc.User, arc.Thought, arc.Answer, arc.Effort);
        lm.Train(new TransformerTrainOptions { Epochs = 150, LearningRate = 0.02, Decay = 0.995, RestoreBest = false, BoundaryWindowCopies = 3 });

        // The think markers exist as tokens and are predicted content: after
        // the cue the model opens a thought (a content word, not <eos>), and
        // after the thought closes with </think> it speaks the trained answer.
        var vocab = lm.ExportVocab();
        var ids_ = new Dictionary<string, int>(vocab.Select((t, i) => KeyValuePair.Create(t, i)));
        int Word(string w) => ids_[w];
        var userHello = new[] { Word("user"), Word("hello") };
        var cue = new List<int> { userHello[0], userHello[1], TransformerLM.EosTokenId,
            Word("assistant"), Word("thought"), TransformerLM.ThinkTokenId };
        var afterCue = lm.PredictNextIds(cue, 3);
        Assert.NotEmpty(afterCue);
        Assert.True(afterCue[0].TokenId >= 6, "after <think> the model must produce a content word");

        var thought = "i weigh the words".Split(' ').Select(Word);
        var closed = cue.Concat(thought).Append(TransformerLM.ThinkEndTokenId).ToList();
        var afterClose = lm.PredictNextIds(closed, 5);
        Assert.NotEmpty(afterClose);
        // "hello" prompt's arc answer is "hello there".
        Assert.True(afterClose[0].Token == "hello",
            "expected 'hello' after </think>, got: " +
            string.Join(" ", afterClose.Select(a => $"{a.Token}:{a.Probability:F3}")));
    }

    [Fact]
    public void Think_Close_Marker_Is_Predicted_From_The_Thought_End()
    {
        var lm = new TransformerLM(TinyConfig());
        foreach (var arc in EffortTrainingLines.GenerateArcs(repeatsPerLevel: 3))
            lm.ObserveDialogue(arc.User, arc.Thought, arc.Answer, arc.Effort);
        lm.Train(new TransformerTrainOptions { Epochs = 150, LearningRate = 0.02, Decay = 0.995, RestoreBest = false, BoundaryWindowCopies = 3 });

        // The close DECISION, unlike the bridge test above: cue + the trained
        // thought with NO </think> in the prefix — the model must emit the
        // marker itself. The old boundary set trained </think> only as
        // CONTEXT (it never appeared as a target), so greedy decoding
        // chained pool phrases forever and never closed a thought.
        var vocab = lm.ExportVocab();
        var ids_ = new Dictionary<string, int>(vocab.Select((t, i) => KeyValuePair.Create(t, i)));
        int Word(string w) => ids_[w];
        var prefix = new List<int> { Word("user"), Word("hello"), TransformerLM.EosTokenId,
            Word("assistant"), Word("thought"), TransformerLM.ThinkTokenId };
        prefix.AddRange("i weigh the words".Split(' ').Select(Word));
        // includeSpecials is REQUIRED here: the default ranking hides
        // <eos>/<think>/</think> entirely, which once made every close-decision
        // probe read P(</think>)=0 and hid a working fix behind a measurement
        // artifact. llama.cpp never filters them when serving.
        var top = lm.PredictNextIds(prefix, 5, includeSpecials: true);
        Assert.NotEmpty(top);
        Assert.True(top[0].TokenId == TransformerLM.ThinkEndTokenId,
            "the model must predict </think> after the thought ends, got: " +
            string.Join(" ", top.Select(a => $"{a.Token}:{a.Probability:F3}")));
    }

    [Fact]
    public void Direct_Answer_Arc_Answers_The_Bare_Assistant_Cue()
    {
        var lm = new TransformerLM(TinyConfig());
        foreach (var arc in EffortTrainingLines.GenerateArcs(repeatsPerLevel: 3))
            lm.ObserveDialogue(arc.User, arc.Thought, arc.Answer, arc.Effort);
        lm.Train(new TransformerTrainOptions { Epochs = 150, LearningRate = 0.02, Decay = 0.995, RestoreBest = false, BoundaryWindowCopies = 3 });

        // enable_thinking=false renders "user hello<eos>assistant" — the
        // direct-answer arc trains exactly that: the answer follows at once.
        var vocab = lm.ExportVocab();
        var ids_ = new Dictionary<string, int>(vocab.Select((t, i) => KeyValuePair.Create(t, i)));
        int Word(string w) => ids_[w];
        var ids = new List<int> { Word("user"), Word("goodbye"), TransformerLM.EosTokenId, Word("assistant") };
        var top = lm.PredictNextIds(ids, 3);
        Assert.NotEmpty(top);
        Assert.True(top[0].Token == "see",   // "goodbye" → "see you tomorrow"
            "expected 'see' after the bare assistant cue, got: " +
            string.Join(" ", top.Select(a => $"{a.Token}:{a.Probability:F3}")));
    }

    [Fact]
    public void GenerateArcs_Covers_Every_Cue_Rendering()
    {
        var arcs = EffortTrainingLines.GenerateArcs(repeatsPerLevel: 2);
        // 8 prompts × (1 direct + 1 plain + 5 effort levels) × 2 repeats.
        Assert.Equal(EffortTrainingLines.ArcPrompts.Count * 7 * 2, arcs.Count);
        foreach (var prompt in EffortTrainingLines.ArcPrompts)
        {
            var mine = arcs.Where(a => a.User == prompt.User).ToList();
            Assert.Contains(mine, a => a.Thought is null && a.Effort is null);           // direct
            Assert.Contains(mine, a => a.Thought is not null && a.Effort is null);       // plain
            foreach (var level in EffortTrainingLines.Levels)
                Assert.Contains(mine, a => a.Effort == level && a.Thought is not null);
        }
    }

    [Fact]
    public void Dialogue_Arcs_Survive_Snapshot_Roundtrip()
    {
        var lm = new TransformerLM(TinyConfig());
        foreach (var arc in EffortTrainingLines.GenerateArcs(repeatsPerLevel: 1))
            lm.ObserveDialogue(arc.User, arc.Thought, arc.Answer, arc.Effort);
        lm.Train(5);
        var json = lm.Serialize();
        var restored = new TransformerLM(TinyConfig());
        Assert.True(restored.TryRestore(json));
        Assert.Equal(lm.BufferedDialogues, restored.BufferedDialogues);
        // Same next-token distribution after the think-close marker.
        var vocab = lm.ExportVocab();
        var ids_ = new Dictionary<string, int>(vocab.Select((t, i) => KeyValuePair.Create(t, i)));
        int Word(string w) => ids_[w];
        var ids = new List<int> { Word("user"), Word("hello"), TransformerLM.EosTokenId,
            Word("assistant"), Word("thought"), TransformerLM.ThinkTokenId,
            Word("i"), Word("weigh"), Word("the"), Word("words"),
            TransformerLM.ThinkEndTokenId };
        var a = lm.PredictNextIds(ids, 1);
        var b = restored.PredictNextIds(ids, 1);
        Assert.Equal(a[0].Token, b[0].Token);
        Assert.Equal(a[0].Probability, b[0].Probability, 6);
    }
}
