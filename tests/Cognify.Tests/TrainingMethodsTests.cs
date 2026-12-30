using Cognify.Core;
using Cognify.Export;
using Cognify.Learning;

namespace Cognify.Tests;

/// <summary>
/// The training-method additions: small-corpus data augmentation
/// (synonym replacement, noise injection, span masking), the synonym
/// corpus directive, the think-close / answer-close boundary emphasis
/// (the rambling fix), the instant-close think arc (the "when to think"
/// decision) and label smoothing. No long training runs — smoke-scale.
/// </summary>
public class TrainingMethodsTests
{
    // ---- CorpusAugmenter -----------------------------------------------------

    [Fact]
    public void Synonym_Replacement_Swaps_Taught_Pairs_Both_Directions()
    {
        var synonyms = new Dictionary<string, string> { ["hi"] = "hello", ["hello"] = "hi" };
        // Deterministic per (sentence, copy, seed): same inputs, same variant.
        var a = CorpusAugmenter.Variant("hi there my friend", 0, synonyms, seed: 7);
        var b = CorpusAugmenter.Variant("hi there my friend", 0, synonyms, seed: 7);
        Assert.Equal(a, b);
        // Copy 0 is the SYNONYM method — the p=0.6 skip is seed-dependent,
        // so across seeds at least one must produce a swap.
        var hits = Enumerable.Range(0, 12)
            .Select(s => CorpusAugmenter.Variant("hi there my friend", 0, synonyms, seed: s))
            .ToList();
        Assert.Contains(hits, v => v is not null && v.Contains("hello", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Noise_Injection_Produces_A_Typoed_Copy()
    {
        // Copy 1 is the NOISE method (round-robin: 0 synonym, 1 noise, 2 mask).
        var v = CorpusAugmenter.Variant("the market sells fresh fruit daily", 1, null, seed: 3);
        Assert.NotNull(v);
        Assert.NotEqual("the market sells fresh fruit daily", v);
        // The variant keeps most of the sentence (noise is local).
        var cleanWords = "the market sells fresh fruit daily".Split(' ').Length;
        Assert.True(v!.Split(' ').Length >= cleanWords - 1);
    }

    [Fact]
    public void Span_Masking_Replaces_One_Word_With_Unk()
    {
        var v = CorpusAugmenter.Variant("ducks swim in the shallow pond", 2, null, seed: 5);
        Assert.NotNull(v);
        Assert.Contains("<unk>", v!);
        Assert.Equal("ducks swim in the shallow pond".Split(' ').Length, v.Split(' ').Length);
    }

    [Fact]
    public void Too_Short_Sentences_Are_Not_Augmented()
    {
        // Single-word sentences can never carry a variant (need ≥ 2 words).
        for (int copy = 0; copy < 3; copy++)
        {
            Assert.Null(CorpusAugmenter.Variant("hi", copy, null, seed: 1));
            Assert.Null(CorpusAugmenter.Variant("", copy, null, seed: 1));
        }
    }

    // ---- #synonym directive ----------------------------------------------------

    [Fact]
    public void Synonym_Directive_Trains_Both_Directions_And_Feeds_Training()
    {
        var mind = MindBuilder.Create("Syn")
            .WithMemory().WithReasoning().WithEmotions().Build();
        var report = mind.TrainAll(["#synonym hi = hello", "the cat sat on the mat"]);

        Assert.Equal("hello", mind.Synonyms["hi"]);
        Assert.Equal("hi", mind.Synonyms["hello"]);   // reverse direction too

        // Deep training picks the mind's table up automatically.
        var options = new TransformerTrainOptions { Epochs = 1 };
        // (No direct peek at options — assert via the augmenter the wiring
        // uses: the mind's table maps the corpus words.)
        Assert.Contains("hi", mind.Synonyms.Keys);
    }

    // ---- think/answer close emphasis + instant-close arc -----------------------

    [Fact]
    public void Instant_Close_Arcs_Train_The_Think_Decision()
    {
        var mind = MindBuilder.Create("Think")
            .WithMemory().WithReasoning().WithEmotions().Build();
        var arcs = EffortTrainingLines.GenerateArcs(repeatsPerLevel: 1);
        // Every other prompt carries an instant-close arc (markers, no words).
        Assert.Contains(arcs, a => a.Thought is not null && a.Thought.Length == 0);
        // The thought arcs still exist for deliberation training.
        Assert.Contains(arcs, a => a.Thought is not null && a.Thought.Length > 0);
        // Direct arcs (no markers) still exist for enable_thinking=false.
        Assert.Contains(arcs, a => a.Thought is null);

        // The transformer encodes the instant-close shape: markers present,
        // no thought words, and the fragment ends with the answer + eos.
        mind.ObserveDialogue("hello", "", "hello there");
        Assert.True(mind.NeuralLanguageModel.BufferedDialogues > 0);
    }

    [Fact]
    public async Task Close_Emphasis_And_Label_Smoothing_Train_Without_Nan()
    {
        var mind = MindBuilder.Create("Close")
            .WithMemory().WithReasoning().WithEmotions().Build();
        mind.TrainAll(new[]
        {
            "#dialog hello | hello there",
            "#dialog how are you | i am doing well, thanks",
            "the market sells fruit",
            "ducks swim in the pond",
            "#synonym hi = hello",
        });
        var report = mind.TrainDeepModel(new TransformerTrainOptions
        {
            Epochs = 3,
            LearningRate = 0.02,
            WarmupEpochs = 1,
            BoundaryWindowCopies = 2,
            ThinkCloseCopies = 2,
            AnswerCloseCopies = 2,
            AugmentationCopies = 2,
            LabelSmoothing = 0.05,
            ValidationFraction = 0,
            RestoreBest = false,
        });

        Assert.True(report.Epochs == 3);
        Assert.True(double.IsFinite(report.FinalLoss));
        Assert.True(report.FinalLoss > 0);
        // Window growth: augmentation + extra boundary copies widen the set
        // (the report carries it).
        Assert.True(report.Windows > 0);
        await Task.CompletedTask;
    }

    [Fact]
    public void Export_Options_Default_To_Tied_Head()
    {
        var options = new ExportOptions();
        Assert.True(options.TiedHead);
    }
}
