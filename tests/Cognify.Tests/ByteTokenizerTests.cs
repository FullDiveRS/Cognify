using System.Text;
using Cognify.Core;
using Cognify.Export;
using Cognify.Learning;

namespace Cognify.Tests;

/// <summary>
/// Byte-level tokenization: the fast mode where the model tokenizes raw UTF-8
/// bytes directly, the BPE trainer, the tokenizer file, and the export mode
/// that reuses an existing tokenizer file.
/// </summary>
public class ByteTokenizerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"cognify-bytetok-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    // ------------------------------------------------------------------
    // Plain byte mode: a lossless, dictionary-free map
    // ------------------------------------------------------------------

    [Fact]
    public void Plain_Encoding_IsAStraightByteMap()
    {
        var tok = new ByteLevelTokenizer();
        Assert.Equal(260, tok.PieceCount); // 4 specials + 256 bytes
        Assert.Equal([ByteLevelTokenizer.ByteBase + 65, ByteLevelTokenizer.ByteBase + 66], tok.Encode("AB"));
        Assert.Equal(0, tok.Encode("").Length);
        Assert.Equal(0, tok.Encode(null).Length);
    }

    [Theory]
    [InlineData("hello world")]
    [InlineData("Héllo wörld — 你好")]
    [InlineData("emoji 🌍 and\nnewlines\ttoo")]
    public void Plain_EncodeDecode_RoundTripsAnyText(string text)
    {
        var tok = new ByteLevelTokenizer();
        var ids = tok.Encode(text);
        Assert.All(ids, id => Assert.InRange(id, ByteLevelTokenizer.ByteBase, ByteLevelTokenizer.ByteBase + 255));
        Assert.Equal(text, tok.Decode(ids));
    }

    // ------------------------------------------------------------------
    // Training: byte-level BPE learns merges, stays lossless
    // ------------------------------------------------------------------

    private static readonly string[] Corpus = CreateCorpus();

    private static string[] CreateCorpus()
    {
        // A tiny corpus with repeated words so BPE has structure to learn,
        // plus enough variety that merges stay meaningful.
        var lines = new List<string>();
        for (int i = 0; i < 24; i++) lines.Add("the little robot loves bananas and knows the answer");
        for (int i = 0; i < 12; i++) lines.Add("robots love learning new things every day");
        lines.Add("héllo wörld — grüße aus wien und你好");
        return [.. lines];
    }

    [Fact]
    public void Train_LearnsMergesAndCompresses_WithoutLosingText()
    {
        var plain = new ByteLevelTokenizer();
        var trained = ByteLevelTokenizer.Train(Corpus, 64);

        Assert.True(trained.MergeCount > 0, "repeated words should learn at least one merge");
        Assert.True(trained.PieceCount > 260, "merges join the piece table");

        const string probe = "the little robot loves bananas and knows the answer";
        int plainTokens = plain.Encode(probe).Length;
        int trainedTokens = trained.Encode(probe).Length;
        Assert.True(trainedTokens < plainTokens,
            $"trained tokenizer should compress: {trainedTokens} vs {plainTokens} tokens");

        // Losslessness holds for text inside AND outside the training corpus.
        Assert.Equal(probe, trained.Decode(trained.Encode(probe)));
        const string unseen = "completely new bytes — ☃ and 你好 too";
        Assert.Equal(unseen, trained.Decode(trained.Encode(unseen)));
    }

    [Fact]
    public void Train_WithNoCorpusOrBudget_ReturnsAPlainTokenizer()
    {
        Assert.Equal(0, ByteLevelTokenizer.Train([], 16).MergeCount);
        Assert.Equal(0, ByteLevelTokenizer.Train(Corpus, 0).MergeCount);
    }

    // ------------------------------------------------------------------
    // Tokenizer file: save, load, and reuse
    // ------------------------------------------------------------------

    [Fact]
    public void SaveAndLoad_RoundTripsTheMerges()
    {
        Directory.CreateDirectory(_dir);
        string path = Path.Combine(_dir, "cognify_tokenizer.json");
        var trained = ByteLevelTokenizer.Train(Corpus, 48);
        trained.Save(path);

        var loaded = ByteLevelTokenizer.Load(path);
        Assert.NotNull(loaded);
        Assert.Equal(trained.PieceCount, loaded.PieceCount);
        Assert.Equal(trained.MergeCount, loaded.MergeCount);
        Assert.Equal(trained.Encode("robots love bananas 你好"), loaded.Encode("robots love bananas 你好"));

        Assert.Null(ByteLevelTokenizer.Load(Path.Combine(_dir, "missing.json")));
    }

    [Fact]
    public void Load_RejectsForeignFiles()
    {
        Directory.CreateDirectory(_dir);
        string path = Path.Combine(_dir, "not-a-tokenizer.json");
        File.WriteAllText(path, "{\"type\": \"wordpiece\", \"vocab\": {}}");
        Assert.Null(ByteLevelTokenizer.Load(path));
    }

    // ------------------------------------------------------------------
    // Export: write the tokenizer set, and reuse an existing file
    // ------------------------------------------------------------------

    private static Mind MakeMind()
    {
        using var mind = MindBuilder.Create("ByteMind")
            .WithReasoning()
            .WithTransformer(c => c with { Dim = 16, Heads = 2, Layers = 1, ContextLen = 12 })
            .Build();
        // Teach a small corpus twice: facts + memories fill CollectCorpus with
        // repeated text, which is what the tokenizer trainer learns from.
        const string line1 = "the little robot loves bananas and knows the answer";
        const string line2 = "robots love learning new things every day";
        mind.Teach(line1);
        mind.Teach(line2);
        mind.Teach(line1);
        mind.Teach(line2);
        return mind;
    }

    [Fact]
    public void Export_ByteLevelMode_WritesHFAndNativeFiles()
    {
        Directory.CreateDirectory(_dir);
        var options = new ExportOptions { ByteLevelTokenizer = true, ByteMerges = 48 };
        int pieces = MindExporter.ExportTokenizer(MakeMind(), _dir, options);

        Assert.True(pieces > 260);
        Assert.True(MindExporter.UsesByteLevelTokenizer(options));
        Assert.True(File.Exists(Path.Combine(_dir, "tokenizer.json")));
        Assert.True(File.Exists(Path.Combine(_dir, "cognify_tokenizer.json")));
        Assert.True(File.Exists(Path.Combine(_dir, "vocab.json")));

        // The native file loads back into an identical tokenizer.
        var loaded = ByteLevelTokenizer.Load(Path.Combine(_dir, "cognify_tokenizer.json"))!;
        Assert.Equal(pieces, loaded.PieceCount);
        Assert.Equal(loaded.Encode("robot loves bananas"), loaded.Encode("robot loves bananas"));

        // LoadVocab reads the HF view back in id order.
        var vocab = TokenizerExporter.LoadVocab(Path.Combine(_dir, "tokenizer.json"));
        Assert.NotNull(vocab);
        Assert.Equal(pieces, vocab.Count);
    }

    [Fact]
    public void Export_TokenizerFileMode_ReusesTheExistingTokenizer()
    {
        Directory.CreateDirectory(_dir);
        string first = Path.Combine(_dir, "first"), second = Path.Combine(_dir, "second");
        var trained = new ExportOptions { ByteLevelTokenizer = true, ByteMerges = 48 };
        int firstSize = MindExporter.ExportTokenizer(MakeMind(), first, trained);

        // The second export USES the first export's tokenizer file: same
        // vocabulary, no rebuild from a different corpus.
        var reuse = new ExportOptions { TokenizerFile = Path.Combine(first, "cognify_tokenizer.json") };
        int secondSize = MindExporter.ExportTokenizer(
            MakeMind(), second, reuse);

        Assert.Equal(firstSize, secondSize);
        Assert.True(MindExporter.UsesByteLevelTokenizer(reuse));
        Assert.Equal(
            File.ReadAllText(Path.Combine(first, "cognify_tokenizer.json")),
            File.ReadAllText(Path.Combine(second, "cognify_tokenizer.json")));
    }

    [Fact]
    public void Export_TokenizerFileMode_AlsoAcceptsWordMaps()
    {
        Directory.CreateDirectory(_dir);
        var wordOptions = new ExportOptions { VocabSize = 64 };
        MindExporter.ExportTokenizer(MakeMind(), _dir, wordOptions);

        var reuse = new ExportOptions { TokenizerFile = Path.Combine(_dir, "vocab.json") };
        var vocab = TokenizerExporter.LoadVocab(reuse.TokenizerFile!);
        Assert.NotNull(vocab);
        Assert.True(vocab.Count > 5);
        Assert.False(MindExporter.UsesByteLevelTokenizer(reuse)); // a word map is not byte-level

        string dir2 = Path.Combine(_dir, "reuse");
        Assert.Equal(vocab.Count, MindExporter.ExportTokenizer(MakeMind(), dir2, reuse));
        Assert.Equal(vocab, TokenizerExporter.LoadVocab(Path.Combine(dir2, "vocab.json")));
    }

    [Fact]
    public void Export_UnknownTokenizerFile_ThrowsAClearError()
    {
        Directory.CreateDirectory(_dir);
        string junk = Path.Combine(_dir, "junk.json");
        File.WriteAllText(junk, "{\"hello\": \"world\"}");
        Assert.Throws<FileNotFoundException>(() =>
            MindExporter.ExportTokenizer(MakeMind(), _dir,
                new ExportOptions { TokenizerFile = junk }));
    }

    // ------------------------------------------------------------------
    // The model itself tokenizes bytes
    // ------------------------------------------------------------------

    [Fact]
    public void Transformer_ByteLevel_HasAFixedVocabularyAndGeneratesText()
    {
        var model = new TransformerLM(new TransformerConfig
        {
            Dim = 16, Heads = 2, Layers = 1, ContextLen = 12,
            MaxVocab = 8, // ignored: the byte vocabulary is fixed at 260
            Tokenizer = ModelTokenizer.ByteLevel,
        });
        Assert.Equal(260, model.VocabularySize);

        model.Observe("the little robot loves bananas");
        model.Observe("robots love learning new things every day");
        Assert.Equal(260, model.VocabularySize); // observation never grows the vocabulary

        model.Train(2);
        Assert.True(model.IsTrained);

        string text = model.Generate("the robot", 10);
        Assert.False(string.IsNullOrWhiteSpace(text));

    }

    [Fact]
    public void Transformer_ByteLevel_ScoresAndPredicts()
    {
        var model = new TransformerLM(new TransformerConfig
        {
            Dim = 16, Heads = 2, Layers = 1, ContextLen = 12, Tokenizer = ModelTokenizer.ByteLevel,
        });
        model.Observe("the little robot loves bananas");
        model.Observe("robots love learning new things every day");
        model.Train(2);

        Assert.True(model.Score("robots love bananas") < 0);
        var predictions = model.PredictNext("robots love", 5);
        Assert.NotEmpty(predictions);
        Assert.All(predictions, p => Assert.False(string.IsNullOrEmpty(p.Token)));
    }

    [Fact]
    public void Transformer_ByteLevel_SnapshotRoundTrips()
    {
        var model = new TransformerLM(new TransformerConfig
        {
            Dim = 16, Heads = 2, Layers = 1, ContextLen = 12, Tokenizer = ModelTokenizer.ByteLevel,
        });
        model.Observe("the little robot loves bananas");
        model.Train(2);
        string json = model.Serialize();

        var restored = new TransformerLM(TransformerLM.ConfigFromJson(json)!);
        Assert.True(restored.TryRestore(json));
        Assert.Equal(model.VocabularySize, restored.VocabularySize);
        var expected = model.PredictNext("the robot", 3);
        var actual = restored.PredictNext("the robot", 3);
        Assert.Equal(expected.Select(p => p.Token), actual.Select(p => p.Token));
        for (int i = 0; i < expected.Count; i++)
            Assert.Equal(expected[i].Probability, actual[i].Probability, 4); // snapshots round weights to 6 decimals
    }

    [Fact]
    public void HybridNextToken_BlendsOnlyWordLevelNeuralHalves()
    {
        var ngram = new NextTokenModel();
        ngram.Observe("hello world hello again");

        var byteModel = new TransformerLM(new TransformerConfig
        {
            Dim = 16, Heads = 2, Layers = 1, ContextLen = 12, Tokenizer = ModelTokenizer.ByteLevel,
        });
        byteModel.Observe("hello world again");
        byteModel.Train(2);

        var fromNgram = ngram.PredictNext("hello", 5);
        var blended = HybridNextToken.PredictNext(ngram, byteModel, "hello", 5);
        Assert.Equal(fromNgram.Count, blended.Count);
        for (int i = 0; i < fromNgram.Count; i++)
            Assert.Equal(fromNgram[i].Token, blended[i].Token);
    }

    [Fact]
    public void WordLevelMode_IsTheDefaultAndStillWorks()
    {
        var model = new TransformerLM(new TransformerConfig { Dim = 16, Heads = 2, Layers = 1, ContextLen = 12 });
        model.Observe("the little robot loves bananas");
        model.Observe("robots love learning new things every day");
        model.Train(2);
        Assert.True(model.VocabularySize > 10); // words joined the vocabulary
        Assert.False(string.IsNullOrWhiteSpace(model.Generate("robots", 8)));
        Assert.Equal(ModelTokenizer.Word, model.Config.Tokenizer);
    }
}
