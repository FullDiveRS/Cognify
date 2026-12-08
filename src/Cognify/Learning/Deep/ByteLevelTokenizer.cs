using System.Text;
using System.Text.Json;

namespace Cognify.Learning;

/// <summary>How a model turns text into token ids.</summary>
public enum ModelTokenizer
{
    /// <summary>Words: lowercase, punctuation stripped, dictionary lookups per token (the classic mode).</summary>
    Word,

    /// <summary>
    /// Raw UTF-8 bytes: every byte is a token id (plus optional learned merges),
    /// so tokenizing is a byte-to-id array map — no lowercasing, no regex, no
    /// dictionary lookups, and no text can ever be out of vocabulary.
    /// </summary>
    ByteLevel,
}

/// <summary>
/// Byte-level tokenizer with optional trained BPE merges — the "fast mode"
/// tokenizer the model itself uses.
///
/// Token space (the same special ids the word-level vocabulary uses):
/// <list type="number">
/// <item>0..3 — specials &lt;pad&gt;, &lt;unk&gt;, &lt;bos&gt;, &lt;eos&gt;</item>
/// <item>4..259 — the 256 possible bytes, id = byte + 4</item>
/// <item>260.. — learned merges, in the order <see cref="Train"/> learned them</item>
/// </list>
///
/// Without merges, <see cref="Encode"/> is a straight byte-to-id map — as fast
/// as tokenizing can get, and lossless for any language, emoji or binary-ish
/// text. With merges (trained by <see cref="Train"/>), frequent byte sequences
/// collapse into single tokens while the byte fallback stays, so unusual text
/// still encodes losslessly.
///
/// The tokenizer can be saved to and loaded from a JSON file
/// (<see cref="Save"/> / <see cref="Load"/>) so exports and restored minds use
/// the exact tokenizer the model was trained with.
/// </summary>
public sealed class ByteLevelTokenizer
{
    /// <summary>Special ids, shared with the word-level vocabulary.</summary>
    public const int PadId = 0, UnkId = 1, BosId = 2, EosId = 3, SpecialCount = 4;

    /// <summary>Id of byte 0; byte b has id ByteBase + b.</summary>
    public const int ByteBase = SpecialCount;

    /// <summary>Id of the first learned merge piece.</summary>
    public const int MergeBase = ByteBase + 256;

    /// <summary>Special token strings in id order.</summary>
    public static readonly string[] SpecialTokens = ["<pad>", "<unk>", "<bos>", "<eos>"];

    // Piece storage: id → byte sequence. 0..3 are the specials (empty here —
    // they are never decoded as text), 4..259 single bytes, 260+ merges.
    private readonly List<byte[]> _pieces = [];
    // (left id << 32 | right id) → merge rank (index into _merges / piece id offset).
    private readonly Dictionary<long, int> _pairRank = new();
    private List<(int Left, int Right)> _merges = [];

    /// <summary>Creates the plain byte tokenizer (no merges).</summary>
    public ByteLevelTokenizer() => Rebuild(Enumerable.Empty<(int, int)>());

    internal ByteLevelTokenizer(IEnumerable<(int Left, int Right)> merges) => Rebuild(merges);

    /// <summary>Builds a tokenizer from merge pairs in piece-id form — e.g. restored from a snapshot.</summary>
    public static ByteLevelTokenizer FromMerges(IReadOnlyList<(int Left, int Right)> merges) => new(merges);

    /// <summary>
    /// Rebuilds merge pairs from serialized [leftText, rightText] texts in the
    /// byte↔unicode mapped form (as written by <see cref="Save"/> and model
    /// snapshots). Returns null when a pair references an unknown piece —
    /// guessing ids would silently corrupt the vocabulary.
    /// </summary>
    public static List<(int Left, int Right)>? MergesFromTexts(IEnumerable<IEnumerable<string>>? merges)
    {
        if (merges is null) return null;
        var pieceIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var pieceBytes = new List<byte[]>();
        for (int b = 0; b < 256; b++)
        {
            pieceIds[ByteMapper.TextForByte((byte)b)] = ByteBase + b;
            pieceBytes.Add([(byte)b]);
        }
        var result = new List<(int Left, int Right)>();
        foreach (var pair in merges)
        {
            var texts = pair.ToArray();
            if (texts.Length != 2 ||
                !pieceIds.TryGetValue(texts[0], out int left) ||
                !pieceIds.TryGetValue(texts[1], out int right) ||
                left < ByteBase || right < ByteBase)
                return null;
            int newId = MergeBase + result.Count;
            var joined = new byte[pieceBytes[left - ByteBase].Length + pieceBytes[right - ByteBase].Length];
            pieceBytes[left - ByteBase].CopyTo(joined, 0);
            pieceBytes[right - ByteBase].CopyTo(joined, pieceBytes[left - ByteBase].Length);
            result.Add((left, right));
            pieceBytes.Add(joined);
            pieceIds[ByteMapper.BytesToText(joined)] = newId;
        }
        return result;
    }

    private void Rebuild(IEnumerable<(int Left, int Right)> merges)
    {
        _pieces.Clear();
        _pieces.AddRange([[], [], [], []]);            // specials
        for (int b = 0; b < 256; b++) _pieces.Add([(byte)b]);
        _merges = [];
        _pairRank.Clear();
        foreach (var (left, right) in merges) AddMerge(left, right);
    }

    private void AddMerge(int left, int right)
    {
        long key = Pack(left, right);
        if (_pairRank.ContainsKey(key)) return; // duplicate merge: keep the first rank
        int rank = _merges.Count;
        _merges.Add((left, right));
        _pairRank[key] = rank;
        _pieces.Add([.. _pieces[left], .. _pieces[right]]);
    }

    private static long Pack(int left, int right) => ((long)left << 32) | (uint)right;

    /// <summary>Number of pieces including specials, single bytes and merges.</summary>
    public int PieceCount { get { lock (_gate) return _pieces.Count; } }

    /// <summary>Number of learned merges.</summary>
    public int MergeCount { get { lock (_gate) return _merges.Count; } }

    /// <summary>The merge pairs in rank order (piece ids).</summary>
    public IReadOnlyList<(int Left, int Right)> Merges { get { lock (_gate) return _merges.ToList(); } }

    private readonly object _gate = new();

    /// <summary>The byte sequence a token id stands for (empty for specials).</summary>
    public byte[] PieceBytes(int id)
    {
        lock (_gate)
            return id >= 0 && id < _pieces.Count ? (byte[])_pieces[id].Clone() : [];
    }

    /// <summary>The piece's printable form: special ids show their token, the rest use the byte↔unicode map.</summary>
    public string PieceText(int id) =>
        id >= 0 && id < SpecialCount ? SpecialTokens[id] : ByteMapper.BytesToText(PieceBytes(id));

    // ------------------------------------------------------------------
    // Encoding / decoding — the hot path
    // ------------------------------------------------------------------

    /// <summary>
    /// Encodes text to token ids. With no merges this is a single UTF-8 pass
    /// and an array map; with merges, adjacent pairs are collapsed greedily,
    /// lowest merge rank first (the standard BPE encode).
    /// </summary>
    public int[] Encode(string? text)
    {
        if (string.IsNullOrEmpty(text)) return [];
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        var ids = new List<int>(bytes.Length);
        foreach (var b in bytes) ids.Add(ByteBase + b);
        if (_pairRank.Count == 0) return [.. ids];

        lock (_gate)
        {
            // Classic BPE loop: repeatedly merge the best-ranked adjacent pair.
            while (ids.Count >= 2)
            {
                int bestRank = int.MaxValue, bestAt = -1;
                for (int i = 0; i < ids.Count - 1; i++)
                {
                    if (_pairRank.TryGetValue(Pack(ids[i], ids[i + 1]), out int rank) && rank < bestRank)
                    {
                        bestRank = rank;
                        bestAt = i;
                    }
                }
                if (bestAt < 0) break;
                ids[bestAt] = MergeBase + bestRank;
                ids.RemoveAt(bestAt + 1);
            }
        }
        return [.. ids];
    }

    /// <summary>Decodes token ids back to text. Specials are skipped; unknown ids decode as nothing.</summary>
    public string Decode(IEnumerable<int>? ids)
    {
        if (ids is null) return "";
        var bytes = new List<byte>();
        lock (_gate)
        {
            foreach (var id in ids)
                if (id >= ByteBase && id < _pieces.Count)
                    bytes.AddRange(_pieces[id]);
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    // ------------------------------------------------------------------
    // Training: byte-level BPE over a corpus
    // ------------------------------------------------------------------

    /// <summary>
    /// Trains merges on a corpus with byte-level BPE: repeatedly count every
    /// adjacent byte-piece pair and merge the most frequent one (ties broken
    /// deterministically by rank of the pair ids) until
    /// <paramref name="mergeCount"/> merges exist or no pair repeats. The
    /// result stays lossless: any text still encodes, unseen sequences fall
    /// back to single bytes.
    /// </summary>
    /// <param name="corpus">The texts to learn from (the mind's facts, memories, sayings...).</param>
    /// <param name="mergeCount">How many merges to learn at most.</param>
    public static ByteLevelTokenizer Train(IReadOnlyList<string> corpus, int mergeCount = 256)
    {
        var tokenizer = new ByteLevelTokenizer();
        if (corpus is null || corpus.Count == 0 || mergeCount <= 0) return tokenizer;

        // Each document is a sequence of piece ids (proper UTF-8 bytes, so
        // multi-byte characters merge well); adjacent pairs are counted fresh
        // each round (small corpora: simple and deterministic).
        var sequences = corpus
            .Where(line => !string.IsNullOrEmpty(line))
            .Select(line => Encoding.UTF8.GetBytes(line).Select(b => ByteBase + b).ToList())
            .ToList();

        lock (tokenizer._gate)
        {
            for (int m = 0; m < mergeCount; m++)
            {
                var counts = new Dictionary<long, int>();
                foreach (var seq in sequences)
                    for (int i = 0; i < seq.Count - 1; i++)
                    {
                        long key = Pack(seq[i], seq[i + 1]);
                        counts[key] = counts.GetValueOrDefault(key) + 1;
                    }

                long bestKey = -1;
                int bestCount = 1;
                foreach (var (key, count) in counts)
                    if (count > bestCount || (count == bestCount && bestKey >= 0 && key < bestKey))
                    {
                        bestKey = key;
                        bestCount = count;
                    }
                if (bestKey < 0) break; // nothing repeats any more

                int left = (int)(bestKey >> 32), right = unchecked((int)bestKey);
                int newId = MergeBase + tokenizer._merges.Count;
                tokenizer.AddMerge(left, right);

                foreach (var seq in sequences)
                    for (int i = 0; i < seq.Count - 1;)
                    {
                        if (seq[i] == left && seq[i + 1] == right)
                        {
                            seq[i] = newId;
                            seq.RemoveAt(i + 1);
                            // Do not step past the merge: the new piece can pair again.
                        }
                        else i++;
                    }
            }
        }
        return tokenizer;
    }

    // ------------------------------------------------------------------
    // Tokenizer file: save / load
    // ------------------------------------------------------------------

    private sealed class TokenizerFileDto
    {
        /// <summary>Format tag; loaders only accept "cognify.byte-bpe".</summary>
        public string Type { get; set; } = "cognify.byte-bpe";
        /// <summary>File format version.</summary>
        public int Version { get; set; } = 1;
        /// <summary>The special token strings (must be all four, in id order).</summary>
        public List<string>? Specials { get; set; }
        /// <summary>Each merge as [left, right] piece texts (byte↔unicode mapped, so any byte is representable).</summary>
        public List<List<string>>? Merges { get; set; }
    }

    /// <summary>
    /// Writes the tokenizer file (JSON). Merges are stored as byte↔unicode
    /// mapped texts so every byte value round trips through JSON.
    /// </summary>
    public void Save(string path)
    {
        var dto = new TokenizerFileDto
        {
            Specials = [.. SpecialTokens],
            Merges = Merges.Select(pair => new List<string>
            {
                ByteMapper.BytesToText(PieceBytes(pair.Left)),
                ByteMapper.BytesToText(PieceBytes(pair.Right)),
            }).ToList(),
        };
        File.WriteAllText(path, JsonSerializer.Serialize(dto, JsonOptions), new UTF8Encoding(false));
    }

    /// <summary>Loads a tokenizer file written by <see cref="Save"/>. Returns null when it is not one.</summary>
    public static ByteLevelTokenizer? Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var dto = JsonSerializer.Deserialize<TokenizerFileDto>(File.ReadAllText(path));
            if (dto?.Type != "cognify.byte-bpe" || dto.Specials is null || dto.Specials.Count != SpecialCount)
                return null;

            var pieces = new List<byte[]>
            {
                Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>(),
            };
            for (int b = 0; b < 256; b++) pieces.Add([(byte)b]);

            var merges = new List<(int Left, int Right)>();
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < SpecialCount; i++) index[SpecialTokens[i]] = i;
            for (int b = 0; b < 256; b++) index[ByteMapper.TextForByte((byte)b)] = ByteBase + b;

            foreach (var merge in dto.Merges ?? [])
            {
                if (merge.Count != 2) return null;
                if (!index.TryGetValue(merge[0], out int left) || !index.TryGetValue(merge[1], out int right))
                    return null; // a merge referencing an unknown piece: refuse rather than corrupt ids
                int newId = MergeBase + merges.Count;
                merges.Add((left, right));
                pieces.Add([.. pieces[left], .. pieces[right]]);
                index[ByteMapper.BytesToText(pieces[newId])] = newId;
            }

            var tokenizer = new ByteLevelTokenizer();
            lock (tokenizer._gate)
            {
                tokenizer._pieces.Clear();
                tokenizer._pieces.AddRange(pieces);
                tokenizer._merges = merges;
                foreach (var (left, right) in merges)
                    tokenizer._pairRank[Pack(left, right)] =
                        tokenizer._pairRank.Count; // rank = insertion order
            }
            return tokenizer;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

/// <summary>
/// Bijective byte ↔ printable-character map (the same mapping GPT-2 uses):
/// printable ASCII and most Latin-1 bytes map to themselves, the rest to
/// U+0100 and up. Lets any byte value live inside a JSON string and back.
/// </summary>
public static class ByteMapper
{
    private static readonly char[] Map = Build();
    private static readonly Dictionary<char, byte> Inverse = BuildInverse();

    private static char[] Build()
    {
        var map = new char[256];
        int n = 0;
        for (int b = 0; b < 256; b++)
            if (b is >= 33 and <= 126 or >= 161 and <= 172 or >= 174 and <= 255)
                map[b] = (char)b;
        for (int b = 0; b < 256; b++)
            if (map[b] == 0) map[b] = (char)(256 + n++);
        return map;
    }

    private static Dictionary<char, byte> BuildInverse()
    {
        var inverse = new Dictionary<char, byte>();
        for (int b = 0; b < 256; b++) inverse[Map[b]] = (byte)b;
        return inverse;
    }

    /// <summary>The printable character standing for a byte.</summary>
    public static char CharForByte(byte b) => Map[b];

    /// <summary>The byte a printable character stands for (0 when unmapped).</summary>
    public static byte ByteForChar(char c) => Inverse.TryGetValue(c, out var b) ? b : (byte)0;

    /// <summary>Bytes → mapped printable text.</summary>
    public static string BytesToText(IReadOnlyList<byte> bytes)
    {
        var chars = new char[bytes.Count];
        for (int i = 0; i < bytes.Count; i++) chars[i] = Map[bytes[i]];
        return new string(chars);
    }

    /// <summary>Mapped printable text → bytes (null when a character is unmapped).</summary>
    public static byte[]? TextToBytes(string text)
    {
        var bytes = new byte[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            if (!Inverse.TryGetValue(text[i], out bytes[i])) return null;
        }
        return bytes;
    }

    /// <summary>The mapped text standing for a single byte.</summary>
    public static string TextForByte(byte b) => Map[b].ToString();
}
