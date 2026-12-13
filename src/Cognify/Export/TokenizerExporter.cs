using System.Text;
using System.Text.Json;

namespace Cognify.Export;

/// <summary>
/// Builds a Hugging Face <c>tokenizer.json</c> (WordPiece model) plus the
/// companion <c>vocab.json</c> and <c>special_tokens_map.json</c> from the
/// mind's own text corpus (knowledge base facts, memories, name/description).
/// The resulting files load with Hugging Face <c>tokenizers</c>:
/// <code>tok = tokenizers.Tokenizer.from_file("tokenizer.json")</code>.
/// </summary>
public static class TokenizerExporter
{
    /// <summary>Special tokens prepended to the vocab (HF-conventional ids 0..4).</summary>
    public static readonly string[] SpecialTokens =
        { "[PAD]", "[UNK]", "[BOS]", "[EOS]", "[MASK]" };

    /// <summary>
    /// Collects the mind's text corpus: all knowledge-base facts, long-term
    /// memories, episodes, and the mind's name/description.
    /// </summary>
    public static List<string> CollectCorpus(Cognify.Core.Mind mind)
    {
        var corpus = new List<string>();

        corpus.Add(mind.Config.Name);
        if (!string.IsNullOrWhiteSpace(mind.Config.Description))
            corpus.Add(mind.Config.Description);

        var reasoning = mind.Module<Cognify.Reasoning.ReasoningModule>();
        if (reasoning is not null)
            foreach (var fact in reasoning.Knowledge.AllFacts())
                corpus.Add($"{fact.Subject} {fact.Predicate} {fact.Object}");

        var memory = mind.Module<Cognify.Memory.MemoryModule>();
        if (memory is not null)
        {
            foreach (var m in memory.LongTermMemories()) corpus.Add(m.Content);
            foreach (var e in memory.Episodes()) corpus.Add(e.Content);
            foreach (var s in memory.RecentShortTerm()) corpus.Add(s.Content);
        }

        return corpus;
    }

    /// <summary>
    /// Builds the word vocabulary (lowercased, frequency-ranked) from the corpus.
    /// Returns tokens in id order (specials first).
    /// </summary>
    public static List<string> BuildVocab(IReadOnlyList<string> corpus, int maxVocabSize)
    {
        var frequency = new Dictionary<string, int>();
        foreach (var line in corpus)
        {
            foreach (var word in Tokenize(line))
                frequency[word] = frequency.GetValueOrDefault(word) + 1;
        }

        var ranked = frequency
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Key)
            .Take(Math.Max(0, maxVocabSize - SpecialTokens.Length))
            .ToList();

        var vocab = new List<string>(SpecialTokens);
        foreach (var word in ranked)
            if (!vocab.Contains(word))
                vocab.Add(word);
        return vocab;
    }

    /// <summary>Simple word tokenizer: lowercase, strip punctuation, split on whitespace.</summary>
    private static IEnumerable<string> Tokenize(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) yield break;
        foreach (var raw in text.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var cleaned = new string(raw.Where(char.IsLetterOrDigit).ToArray());
            if (cleaned.Length > 0) yield return cleaned;
        }
    }

    /// <summary>
    /// Loads a vocabulary from an existing tokenizer file so an export can USE
    /// it instead of rebuilding from the corpus. Accepts a Hugging Face
    /// <c>tokenizer.json</c> (model.vocab) or a plain <c>vocab.json</c>
    /// token→id map. Returns the tokens in id order, or null when the file
    /// holds neither.
    /// </summary>
    public static List<string>? LoadVocab(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            JsonElement map = default;
            if (root.TryGetProperty("model", out var model) &&
                model.ValueKind == JsonValueKind.Object &&
                model.TryGetProperty("vocab", out var inner) &&
                inner.ValueKind == JsonValueKind.Object && IsTokenMap(inner))
                map = inner;
            else if (IsTokenMap(root))
                map = root;
            if (map.ValueKind == default) return null;

            var entries = new SortedDictionary<int, string>();
            foreach (var prop in map.EnumerateObject())
                entries[prop.Value.GetInt32()] = prop.Name;
            if (entries.Count == 0 || entries.Keys.First() != 0) return null;
            var vocab = new List<string>(entries.Count);
            int expected = 0;
            foreach (var (id, token) in entries)
            {
                if (id != expected) return null; // ids must be contiguous 0..n
                vocab.Add(token);
                expected++;
            }
            return vocab;
        }
        catch (Exception ex) when (ex is JsonException or IOException or FormatException
                                   or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsTokenMap(JsonElement obj)
    {
        bool any = false;
        foreach (var prop in obj.EnumerateObject())
        {
            any = true;
            if (prop.Value.ValueKind != JsonValueKind.Number || prop.Value.TryGetInt32(out _) is false)
                return false;
        }
        return any;
    }

    /// <summary>
    /// Writes a byte-level tokenizer set: <c>tokenizer.json</c> (HF BPE with
    /// the ByteLevel pre-tokenizer, loadable with Hugging Face
    /// <c>tokenizers</c>), <c>vocab.json</c>, <c>special_tokens_map.json</c>
    /// and the native <c>cognify_tokenizer.json</c> the model itself loads its
    /// merges back from. Returns the number of pieces (specials + bytes + merges).
    /// </summary>
    public static int WriteByteLevel(string directory, Cognify.Learning.ByteLevelTokenizer tokenizer, string mindName)
    {
        Directory.CreateDirectory(directory);
        var jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        // Native tokenizer file — the authoritative one (byte merges, byte ids).
        string nativePath = Path.Combine(directory, "cognify_tokenizer.json");
        tokenizer.Save(nativePath);

        // HF-compatible view: token strings in the byte↔unicode map, ids in
        // piece order (0..3 specials, 4..259 bytes, 260+ merges).
        int pieces = tokenizer.PieceCount;
        var vocab = new Dictionary<string, int>();
        for (int i = 0; i < pieces; i++) vocab[tokenizer.PieceText(i)] = i;

        var added = new List<object>();
        for (int i = 0; i < Cognify.Learning.ByteLevelTokenizer.SpecialTokens.Length; i++)
            added.Add(new Dictionary<string, object?>
            {
                ["id"] = i,
                ["content"] = Cognify.Learning.ByteLevelTokenizer.SpecialTokens[i],
                ["single_word"] = false,
                ["lstrip"] = false,
                ["rstrip"] = false,
                ["normalized"] = false,
                ["special"] = true
            });

        var merges = tokenizer.Merges
            .Select(pair => new List<string> { tokenizer.PieceText(pair.Left), tokenizer.PieceText(pair.Right) })
            .ToList<object>();

        var model = new Dictionary<string, object?>
        {
            ["type"] = "BPE",
            ["dropout"] = null,
            ["unk_token"] = "<unk>",
            ["continuing_subword_prefix"] = null,
            ["end_of_word_suffix"] = null,
            ["fuse_unk"] = false,
            ["byte_fallback"] = false,
            ["vocab"] = vocab,
            ["merges"] = merges,
        };
        var tokenizerJson = new Dictionary<string, object?>
        {
            ["version"] = "1.0",
            ["truncation"] = null,
            ["padding"] = null,
            ["added_tokens"] = added,
            ["normalizer"] = null,
            ["pre_tokenizer"] = new Dictionary<string, object?>
                { ["type"] = "ByteLevel", ["add_prefix_space"] = false, ["trim_offsets"] = true, ["use_regex"] = false },
            ["post_processor"] = null,
            ["decoder"] = new Dictionary<string, object?> { ["type"] = "ByteLevel" },
            ["model"] = model,
        };
        File.WriteAllText(Path.Combine(directory, "tokenizer.json"),
            JsonSerializer.Serialize(tokenizerJson, jsonOptions), new UTF8Encoding(false));

        File.WriteAllText(Path.Combine(directory, "vocab.json"),
            JsonSerializer.Serialize(vocab, jsonOptions), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(directory, "special_tokens_map.json"),
            JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["pad_token"] = "<pad>", ["unk_token"] = "<unk>",
                ["bos_token"] = "<bos>", ["eos_token"] = "<eos>",
            }, jsonOptions), new UTF8Encoding(false));

        return pieces;
    }

    /// <summary>
    /// Writes <c>tokenizer.json</c> (HF tokenizers schema, WordPiece),
    /// <c>vocab.json</c> and <c>special_tokens_map.json</c>.
    /// Returns the number of vocabulary entries.
    /// </summary>
    public static int Write(string directory, IReadOnlyList<string> vocab, string mindName)
    {
        Directory.CreateDirectory(directory);
        var jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        // ---- tokenizer.json -----------------------------------------------
        var added = new List<object>();
        for (int i = 0; i < SpecialTokens.Length; i++)
            added.Add(new Dictionary<string, object?>
            {
                ["id"] = i,
                ["content"] = SpecialTokens[i],
                ["single_word"] = false,
                ["lstrip"] = false,
                ["rstrip"] = false,
                ["normalized"] = false,
                ["special"] = true
            });

        var model = new Dictionary<string, object?>
        {
            ["type"] = "WordPiece",
            ["unk_token"] = "[UNK]",
            ["continuing_subword_prefix"] = "##",
            ["max_input_chars_per_word"] = 100,
            ["vocab"] = vocab.Select((token, id) => (token, id)).ToDictionary(p => p.token, p => p.id)
        };

        var tokenizer = new Dictionary<string, object?>
        {
            ["version"] = "1.0",
            ["truncation"] = null,
            ["padding"] = null,
            ["added_tokens"] = added,
            ["normalizer"] = new Dictionary<string, object?> { ["type"] = "Lowercase" },
            ["pre_tokenizer"] = new Dictionary<string, object?> { ["type"] = "Whitespace" },
            ["post_processor"] = null,
            ["decoder"] = null,
            ["model"] = model
        };

        File.WriteAllText(Path.Combine(directory, "tokenizer.json"),
            JsonSerializer.Serialize(tokenizer, jsonOptions), new UTF8Encoding(false));

        // ---- vocab.json (plain word -> id map) ----------------------------
        File.WriteAllText(Path.Combine(directory, "vocab.json"),
            JsonSerializer.Serialize(model["vocab"], jsonOptions), new UTF8Encoding(false));

        // ---- special_tokens_map.json --------------------------------------
        File.WriteAllText(Path.Combine(directory, "special_tokens_map.json"),
            JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["pad_token"] = "[PAD]", ["unk_token"] = "[UNK]",
                ["bos_token"] = "[BOS]", ["eos_token"] = "[EOS]", ["mask_token"] = "[MASK]"
            }, jsonOptions), new UTF8Encoding(false));

        return vocab.Count;
    }
}
