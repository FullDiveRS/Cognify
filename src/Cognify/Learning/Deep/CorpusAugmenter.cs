namespace Cognify.Learning;

using System.Text.RegularExpressions;

/// <summary>
/// Small-corpus data augmentation — the missing training methods, as
/// deterministic string transforms over one sentence:
///
/// <list type="bullet">
/// <item><description><b>Synonym replacement</b> — words swap with their
/// synonym from the supplied table (fed from the corpus's
/// <c>#synonym a = b</c> directives), applied in both directions, so
/// "hi there" also trains as "hello there" and the model stops treating
/// one wording as the only spelling of a thought.</description></item>
/// <item><description><b>Noise injection</b> — one of: a character swap
/// inside a word, a dropped character, a duplicated character or a dropped
/// word — the robustness a tiny corpus cannot teach by itself, and the
/// reason a typo'd "helo" does not knock the model off its arc.</description></item>
/// <item><description><b>Span masking</b> — one word becomes
/// <c>&lt;unk&gt;</c>, a denoising target: the model must predict around a
/// hole, which sharpens the surrounding context representations.</description></item>
/// <item><description><b>Sentence cropping</b> — the first or last word is
/// dropped, so the model trains to complete a thought from a PARTIAL cue —
/// exactly the situation a chat prompt is in (a short user turn, the
/// answer still ahead).</description></item>
/// <item><description><b>Punctuation variation</b> — the trailing
/// punctuation is stripped or a period added, decoupling meaning from one
/// exact surface ending.</description></item>
/// </list>
///
/// Every transform returns null when the sentence is too short to survive
/// it — callers just skip the null. The transform chosen for copy i of a
/// sentence is DETERMINISTIC (seeded by the sentence + copy index), so a
/// re-run of the same training reproduces the same augmented stream.
/// Back-translation is deliberately NOT here: without a second-language
/// pivot model it would be paraphrase guessing, not back-translation —
/// see the FinoNext roadmap for what it needs.
/// </summary>
public static class CorpusAugmenter
{
    /// <summary>The augmentation methods, applied round-robin per copy.</summary>
    public enum Method { Synonym, Noise, Mask, Crop, Punct }

    /// <summary>Words shorter than this are never touched.</summary>
    public const int MinWordLength = 3;

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>
    /// One augmented variant of <paramref name="sentence"/> for copy index
    /// <paramref name="copy"/> (0-based): the method cycles
    /// Synonym → Noise → Mask → Crop → Punct as copies accumulate. Returns
    /// null when the sentence cannot carry the method (too short, no
    /// synonyms known…).
    /// </summary>
    public static string? Variant(
        string sentence, int copy,
        IReadOnlyDictionary<string, string>? synonyms = null,
        int seed = 0)
    {
        if (string.IsNullOrWhiteSpace(sentence)) return null;
        var words = Whitespace.Replace(sentence.Trim(), " ").Split(' ');
        if (words.Length < 2) return null;

        var rng = new Random(Hash(sentence) * 31 + copy * 7919 + seed);
        var method = (Method)((copy % 5 + 5) % 5);
        return method switch
        {
            Method.Synonym => SynonymSwap(words, synonyms, rng),
            Method.Noise => NoiseInject(words, rng),
            Method.Mask => MaskSpan(words, rng),
            Method.Crop => CropEdge(words, rng),
            _ => PunctVariation(words, rng),
        };
    }

    // Drop the first or last word (the sentence keeps ≥ 1 word) — trains
    // completion from a partial cue, the situation every chat prompt is in.
    private static string? CropEdge(string[] words, Random rng)
    {
        if (words.Length < 2) return null;
        int w = rng.Next(2) == 0 ? 0 : words.Length - 1;
        return string.Join(" ", words.Where((_, idx) => idx != w));
    }

    // Strip a trailing period or add one — meaning decoupled from the exact
    // surface ending. Returns null when nothing changes (already bare).
    private static string? PunctVariation(string[] words, Random rng)
    {
        var last = words[^1];
        if (last.Length > 1 && char.IsPunctuation(last[^1]))
        {
            var stripped = last.TrimEnd('.', '!', '?', ',', ';', ':');
            if (stripped.Length == 0) return null;
            words[^1] = stripped;
            return Join(words);
        }
        words[^1] = last + ".";
        return Join(words);
    }

    // Replace each swappable word with its synonym (either direction) with
    // probability 0.6; at least one replacement must land or the variant is
    // pointless.
    private static string? SynonymSwap(
        string[] words, IReadOnlyDictionary<string, string>? synonyms, Random rng)
    {
        if (synonyms is null || synonyms.Count == 0) return null;
        bool any = false;
        for (int i = 0; i < words.Length; i++)
        {
            var probe = words[i].Trim(',', '.', '!', '?', ':', ';').ToLowerInvariant();
            // Taught pairs apply at ANY length — greetings are exactly the
            // short words a corpus deliberately teaches ("hi" = "hello").
            if (probe.Length == 0 || !synonyms.TryGetValue(probe, out var alt)
                || rng.NextDouble() > 0.6)
                continue;
            words[i] = words[i].ToLowerInvariant().Contains(probe)
                ? alt
                : words[i].Replace(probe, alt, StringComparison.OrdinalIgnoreCase);
            any = true;
        }
        return any ? Join(words) : null;
    }

    // One noise operation per variant: adjacent-character swap, dropped
    // character, duplicated character, or a dropped word (the sentence must
    // keep ≥ 2 words and every touched word ≥ MinWordLength characters).
    private static string? NoiseInject(string[] words, Random rng)
    {
        var candidates = Enumerable.Range(0, words.Length)
            .Where(i => words[i].Length >= MinWordLength).ToList();
        bool canDropWord = words.Length >= 3;
        if (candidates.Count == 0 && !canDropWord) return null;

        switch (rng.Next(4))
        {
            case 0 when candidates.Count > 0:   // adjacent-char swap
            {
                int i = candidates[rng.Next(candidates.Count)];
                var c = words[i].ToCharArray();
                int j = rng.Next(c.Length - 1);
                (c[j], c[j + 1]) = (c[j + 1], c[j]);
                words[i] = new string(c);
                break;
            }
            case 1 when candidates.Count > 0:   // dropped char
            {
                int i = candidates[rng.Next(candidates.Count)];
                int j = rng.Next(words[i].Length);
                words[i] = words[i].Remove(j, 1);
                break;
            }
            case 2 when candidates.Count > 0:   // duplicated char
            {
                int i = candidates[rng.Next(candidates.Count)];
                int j = rng.Next(words[i].Length);
                words[i] = words[i].Insert(j, words[i][j].ToString());
                break;
            }
            default:                             // dropped word
                if (!canDropWord) return null;
                int w = rng.Next(words.Length);
                words = words.Where((_, idx) => idx != w).ToArray();
                break;
        }
        return Join(words);
    }

    // One swappable word becomes <unk> — the denoising target.
    private static string? MaskSpan(string[] words, Random rng)
    {
        var candidates = Enumerable.Range(0, words.Length)
            .Where(i => words[i].Length >= MinWordLength).ToList();
        if (candidates.Count == 0) return null;
        words[candidates[rng.Next(candidates.Count)]] = "<unk>";
        return Join(words);
    }

    private static string Join(string[] words) => string.Join(" ", words);

    private static int Hash(string s)
    {
        unchecked
        {
            int h = 17;
            foreach (var c in s) h = h * 31 + c;
            return h;
        }
    }
}
