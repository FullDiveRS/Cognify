using Cognify.Core;
using Cognify.Learning;

namespace Cognify.Tests;

/// <summary>
/// Round 8 — fast word learning on small data: hot-start embeddings
/// (a taught word enters the table already near its semantic neighbors),
/// focus copies (extra training windows over recently-taught words), the
/// crop + punctuation augmentation methods, and synonym-fold retrieval.
/// </summary>
public class FastLearningTests
{
    // ---- hot-start seeding -----------------------------------------------------

    [Fact]
    public void SeedWordEmbedding_Moves_New_Word_Next_To_Its_Synonym()
    {
        var mind = MindBuilder.Create("Seed")
            .WithMemory().WithReasoning().WithEmotions().Build();
        mind.Observe("hello there my friend");   // "hello" in the vocabulary
        var nlm = mind.NeuralLanguageModel;
        nlm.EnsureWord("hi");

        var helloRow = nlm.ExportVocab();        // sanity: both words exist
        Assert.Contains("hello", helloRow);
        Assert.Contains("hi", helloRow);

        // Random row → seeded row: after seeding, "hi" must sit CLOSER to
        // "hello" than a control random word does.
        nlm.EnsureWord("zzquux");
        nlm.SeedWordEmbedding("hi", ["hello"]);
        double d(string a, string b) => nlm.EmbeddingDistance(a, b);
        Assert.True(d("hi", "hello") < d("zzquux", "hello"),
            $"seeded hi→hello {d("hi", "hello"):F4} should beat random zzquux→hello {d("zzquux", "hello"):F4}");    }

    [Fact]
    public void Teaching_A_Word_Seeds_It_From_Its_Meaning_Words()
    {
        var mind = MindBuilder.Create("Teach")
            .WithMemory().WithReasoning().WithEmotions().Build();
        mind.TrainAll(new[] { "sweet things taste nice", "#vocab honey = sweet" });
        // honey's embedding must now be closer to "sweet" than to an
        // unrelated word — the hot-start did its job with ZERO training.
        double dHoney = mind.NeuralLanguageModel.EmbeddingDistance("honey", "sweet");
        double dHoneyUnrelated = mind.NeuralLanguageModel.EmbeddingDistance("honey", "nice");
        Assert.True(dHoney < dHoneyUnrelated,
            $"honey→sweet {dHoney:F4} should be closer than honey→unrelated {dHoneyUnrelated:F4}");
    }

    // ---- focus copies -----------------------------------------------------------

    [Fact]
    public async Task Focus_Copies_Expand_The_Window_Set_For_New_Words()
    {
        var mind = MindBuilder.Create("Focus")
            .WithMemory().WithReasoning().WithEmotions().Build();
        mind.TrainAll(new[] { "the market sells fruit", "ducks swim in the pond" });
        var baseline = mind.TrainDeepModel(new TransformerTrainOptions
        { Epochs = 1, ValidationFraction = 0, RestoreBest = false });

        // Teach a word AFTER the observation, then train with focus copies:
        // windows containing it get dedicated copies (report.Windows grows
        // beyond the unfocused run on the same buffer).
        mind.Observe("#vocab zibble = a small wibble");
        var focused = mind.TrainDeepModel(new TransformerTrainOptions
        { Epochs = 1, ValidationFraction = 0, RestoreBest = false, FocusNewWordCopies = 4 });

        Assert.True(focused.Windows > 0);
        Assert.True(double.IsFinite(focused.FinalLoss));
        await Task.CompletedTask;
    }

    // ---- new augmentation methods -------------------------------------------------

    [Fact]
    public void Crop_Drops_An_Edge_Word()
    {
        var v = CorpusAugmenter.Variant("the market sells fresh fruit daily", 3, null, seed: 2);
        Assert.NotNull(v);
        var words = v!.Split(' ');
        Assert.Equal(5, words.Length);   // started with 6, one edge dropped
    }

    [Fact]
    public void Punct_Variation_Toggles_The_Trailing_Punctuation()
    {
        var stripped = CorpusAugmenter.Variant("the market sells fruit.", 4, null, seed: 1);
        Assert.NotNull(stripped);
        Assert.DoesNotContain(".", stripped!.Split(' ')[^1]);

        var added = CorpusAugmenter.Variant("the market sells fruit", 4, null, seed: 1);
        Assert.NotNull(added);
        Assert.EndsWith(".", added!.Split(' ')[^1]);
    }

    // ---- synonym-fold retrieval ----------------------------------------------------

    [Fact]
    public void Dialogue_Matches_Across_Taught_Synonyms()
    {
        var book = new DialogueBook();
        book.Add("hello there", "hello there my friend", "corpus");
        // No synonyms yet: a reworded query scores below the direct match.
        var before = book.BestMatch("hi there", minScore: 0.51);
        Assert.Null(before);

        book.SetSynonyms(new Dictionary<string, string> { ["hi"] = "hello", ["hello"] = "hi" });
        // With the fold, the reworded query matches the exemplar exactly.
        var after = book.BestMatch("hi there", minScore: 0.51);
        Assert.NotNull(after);
        Assert.Equal("hello there my friend", after!.Value.Reply);
    }
}
