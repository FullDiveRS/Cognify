using System.Diagnostics;
using System.Text.Json;

namespace Cognify.Learning;

/// <summary>Normalization sub-layer kind. <see cref="LayerNorm"/> is the classic
/// GPT-2 choice (mean-centering, gain + bias); <see cref="RmsNorm"/> is the
/// Llama-family choice (no mean centering, gain only — fewer parameters, one
/// less reduction, same stability at tiny sizes).</summary>
public enum NormKind { LayerNorm, RmsNorm }

/// <summary>Positional-information kind. <see cref="Learned"/> adds a trainable
/// position-embedding table (GPT-2 — positions are baked into the weights, the
/// table IS the context limit); <see cref="Rope"/> rotates every attention
/// head's Q/K pairs by a position-dependent angle (Llama-family — no position
/// parameters at all, and relative offsets extrapolate past the trained window
/// instead of needing the interpolation the learned table once required).</summary>
public enum PositionKind { Learned, Rope }

/// <summary>Feed-forward sub-layer kind. <see cref="Gelu"/> is the classic GPT-2
/// MLP (one hidden projection, tanh-GELU); <see cref="SwiGlu"/> is the gated
/// Llama-family MLP (silu(gate(x)) ⊙ up(x)) — consistently better loss per
/// parameter, at the cost of a third projection matrix.</summary>
public enum FfnKind { Gelu, SwiGlu }

/// <summary>
/// Architecture + training knobs for <see cref="TransformerLM"/>. Defaults
/// describe a deliberately tiny GPT-style model (a few thousand parameters)
/// that trains on a CPU inside a cognitive cycle — deep enough to show real
/// attention behavior, small enough to never get in the user's way.
///
/// The four <c>Norm/Position/Ffn/KvHeads</c> + <c>Biases</c> knobs re-shape the
/// block from the 2019 GPT-2 recipe into the modern Llama-family recipe
/// (RMSNorm + RoPE + SwiGLU + grouped-query attention, no biases) WITHOUT a
/// separate model class: the same hand-written forward/backward, the same
/// training loop (dialogue-arc boundaries, validation early stopping), the
/// same inference surface — only the math of each sub-layer changes, selected
/// per config. <see cref="WeightDecay"/> turns Adam into AdamW (decoupled,
/// applied to weight matrices only — never norms, biases or embeddings).
/// </summary>
public sealed record TransformerConfig
{
    /// <summary>Embedding / residual width (must be divisible by <see cref="Heads"/>).</summary>
    public int Dim { get; init; } = 16;

    /// <summary>Attention heads per block.</summary>
    public int Heads { get; init; } = 2;

    /// <summary>Transformer blocks stacked vertically (the model's depth).</summary>
    public int Layers { get; init; } = 1;

    /// <summary>
    /// Loop Transformer: how many times the block stack is applied per
    /// forward pass (weight-tied recurrent depth — Universal Transformer /
    /// ALBERT style). Loop = 2 with Layers = 1 runs ONE block's weights
    /// twice: the same parameter count, twice the effective depth — the
    /// model "thinks longer" per token without growing. Gradients sum over
    /// every application, so looping trains exactly like a deeper stack
    /// with tied weights. 1 (default) is the classic one-pass architecture.
    /// </summary>
    public int Loop { get; init; } = 1;

    /// <summary>Maximum context window in tokens (also the positional table size).</summary>
    public int ContextLen { get; init; } = 12;

    /// <summary>FFN hidden width = Dim × FfnMult (the classic 4).</summary>
    public int FfnMult { get; init; } = 2;

    /// <summary>Inverted dropout on attention probabilities and FFN activations.</summary>
    public double Dropout { get; init; } = 0.1;

    /// <summary>Adam learning rate.</summary>
    public double LearningRate { get; init; } = 3e-3;

    /// <summary>Random seed — the whole model is deterministic under a fixed seed.</summary>
    public int Seed { get; init; } = 42;

    /// <summary>Hard cap on vocabulary size (most words a mind meets in a niche
    /// conversation stay far below this; extra words fall back to &lt;unk&gt;).</summary>
    public int MaxVocab { get; init; } = 2048;

    /// <summary>How text becomes tokens. Word (default) normalizes and looks every
    /// word up in the dictionary; ByteLevel tokenizes raw UTF-8 bytes — a
    /// straight byte-to-id map, faster to tokenize, and no text is ever out
    /// of vocabulary.</summary>
    public ModelTokenizer Tokenizer { get; init; } = ModelTokenizer.Word;

    /// <summary>Byte-level tokenizer (optionally with trained merges) used when
    /// <see cref="Tokenizer"/> is <see cref="ModelTokenizer.ByteLevel"/>;
    /// null means plain bytes.</summary>
    public ByteLevelTokenizer? ByteTokenizer { get; init; } = null;

    /// <summary>Adam batch size in windows.</summary>
    public int BatchSize { get; init; } = 16;

    /// <summary>Maximum windows sampled per training epoch (bounds CPU time on
    /// large corpora; each epoch sees a fresh random subset).</summary>
    public int MaxWindowsPerEpoch { get; init; } = 512;

    /// <summary>Gradient clipping (global L2 norm) — keeps tiny-model training stable.</summary>
    public double GradClip { get; init; } = 1.0;

    /// <summary>Normalization sub-layer (LayerNorm classic / RMSNorm llama-style).</summary>
    public NormKind Norm { get; init; } = NormKind.LayerNorm;

    /// <summary>Positional information (learned table classic / RoPE llama-style).</summary>
    public PositionKind Position { get; init; } = PositionKind.Learned;

    /// <summary>Feed-forward sub-layer (GELU MLP classic / SwiGLU llama-style).</summary>
    public FfnKind Ffn { get; init; } = FfnKind.Gelu;

    /// <summary>
    /// Key/value attention heads for grouped-query attention (0 = all heads,
    /// the classic multi-head layout). A value between 1 and Heads shares each
    /// key/value head across <c>Heads / KvHeads</c> query heads — fewer KV
    /// projection parameters and a smaller served KV cache for the same model
    /// quality. Must divide <see cref="Heads"/> evenly when non-zero.
    /// </summary>
    public int KvHeads { get; init; } = 0;

    /// <summary>Projection biases everywhere (GPT-2 carries them; the Llama
    /// family drops every bias in the model). false allocates none, trains
    /// none and exports none.</summary>
    public bool Biases { get; init; } = true;

    /// <summary>AdamW decoupled weight decay, applied to weight MATRICES only
    /// (never norms, biases or embeddings — the standard Llama-family recipe).
    /// 0 keeps plain Adam.</summary>
    public double WeightDecay { get; init; } = 0.0;

    /// <summary>RoPE frequency base (the maximal wavelength; 10000 is the
    /// llama.cpp / Llama default and right for small models).</summary>
    public double RopeFreqBase { get; init; } = 10000.0;

    /// <summary>Effective key/value head count (KvHeads when set, else Heads).</summary>
    public int EffectiveKvHeads => KvHeads > 0 ? KvHeads : Heads;
}

/// <summary>Everything one <see cref="TransformerLM.Train"/> pass produced.</summary>
public sealed record TransformerTrainingReport
{
    /// <summary>Epochs actually run.</summary>
    public int Epochs { get; init; }

    /// <summary>Training windows consumed in the final epoch.</summary>
    public int Windows { get; init; }

    /// <summary>Mean cross-entropy (nats/token) before the first update.</summary>
    public double InitialLoss { get; init; }

    /// <summary>Mean cross-entropy after the last update.</summary>
    public double FinalLoss { get; init; }

    /// <summary>Total trainable parameters in the model.</summary>
    public int Parameters { get; init; }

    /// <summary>Vocabulary size the model was trained with.</summary>
    public int Vocabulary { get; init; }

    /// <summary>Wall-clock duration of the whole pass.</summary>
    public TimeSpan Duration { get; init; }

    /// <summary>Mean loss of each epoch, in order (empty when no epoch ran).</summary>
    public List<double>? PerEpochLosses { get; init; }

    /// <summary>The learning rate used at each epoch, in order — visible decay.</summary>
    public List<double>? LearningRates { get; init; }

    /// <summary>True when Patience stopped the run before all planned epochs.</summary>
    public bool StoppedEarly { get; init; }

    /// <summary>Held-out loss after each epoch, in order — the metric early
    /// stopping watches (null when nothing was held out for this run).</summary>
    public List<double>? ValidationLosses { get; init; }

    /// <summary>The best held-out loss seen during the run (null when nothing
    /// was held out). With <c>RestoreBest</c> on, the returned model's
    /// weights are exactly the ones that produced this number.</summary>
    public double? BestValidationLoss { get; init; }

    /// <summary>True when the weights were rolled back to the best monitored
    /// epoch (restore-best early stopping) instead of ending on the last one.</summary>
    public bool RestoredBest { get; init; }

    /// <summary>One-line human-readable digest of the pass — epochs, windows,
    /// loss trajectory, parameter count and duration.</summary>
    public override string ToString()
    {
        var s = $"{Epochs} epoch(s) on {Windows} window(s): loss {InitialLoss:F3} -> {FinalLoss:F3} " +
                $"({Parameters:N0} parameters, {Vocabulary} words, {Duration.TotalMilliseconds:F0} ms)";
        if (BestValidationLoss is { } bv) s += $", held-out best {bv:F3}{(RestoredBest ? " (restored)" : "")}";
        if (StoppedEarly) s += ", stopped early";
        return s;
    }
}

/// <summary>The honest validation report for a word-level model: the plain
/// loss (all targets), the known-token loss (targets the model could name),
/// the <c>&lt;unk&gt;</c> target count and the uniform baseline over the same
/// pairs. A tiny corpus's held-out lines inevitably contain unseen words —
/// 23% of the old Fino validation was <c>&lt;unk&gt;</c> targets clamped at
/// 27.6 nats each, which is how a "worse than uniform" 8.16 nats/token was
/// mostly a coverage number, not a learning number. Perplexity
/// (<c>e^Loss</c>) and coverage (<c>1 − unk share</c>) are derived.</summary>
public sealed record EvaluationResult(
    double Loss, double KnownTokenLoss, int Tokens, int UnkTokens,
    double UniformLoss, int Vocabulary)
{
    /// <summary>Per-token perplexity of the headline loss (NaN when empty).</summary>
    public double Perplexity => double.IsNaN(Loss) || Loss > 500 ? double.NaN : Math.Exp(Loss);

    /// <summary>Share of scored targets the model could actually name (1 = none unseen).</summary>
    public double Coverage => Tokens > 0 ? 1.0 - (double)UnkTokens / Tokens : double.NaN;

    public override string ToString() =>
        $"{Loss:F3} nats/token over {Tokens} pairs" +
        (UnkTokens > 0 ? $" (unk {UnkTokens}/{Tokens} = {Coverage:P0}, known-only {KnownTokenLoss:F3})" : "") +
        (double.IsNaN(UniformLoss) ? "" : $", uniform {UniformLoss:F3}");
}

/// <summary>
/// A decoder-only Transformer language model — the same architecture family
/// as GPT (token + learned positional embeddings, pre-LayerNorm blocks of
/// multi-head causal self-attention and GELU feed-forwards, residual stream,
/// weight-tied output head), implemented from scratch in pure C# with full
/// backpropagation and the <see cref="AdamOptimizer"/>. No external ML
/// runtime: the mind's "deep learning" runs anywhere .NET does.
///
/// Word-level vocabulary (same normalization as <see cref="NextTokenModel"/>)
/// so both models see the same language. The mind feeds it everything she
/// reads and says via <see cref="Observe"/>; training is lazy — either
/// automatic once enough new text has accumulated (<see cref="ShouldAutoTrain"/>)
/// or explicit (<see cref="Train"/>).
///
/// Inside the cognitive cycle the transformer blends with the n-gram model
/// (see <see cref="HybridNextToken"/>): the n-gram contributes exact local
/// statistics, the transformer contributes generalization — it can predict a
/// word it saw in a similar context even when the exact trigram is unseen.
/// </summary>
public sealed class TransformerLM
{
    private TransformerConfig _cfg;
    private readonly object _gate = new();
    private readonly Random _rng;
    private readonly AdamOptimizer _adam = new();

    // Special tokens. Ids 0..3 exist in both tokenizer modes; the two think
    // markers exist in WORD mode only (ids 4..5) — they carry the llama.cpp
    // reasoning protocol (<think> opens a thought the chat template emits
    // after the assistant cue, </think> closes it and the answer follows),
    // which ObserveDialogue trains and the exported template renders. Byte
    // mode keeps the historical 4-token specials (its pieces are raw text).
    private const string PadTok = "<pad>";
    private const string UnkTok = "<unk>";
    private const string BosTok = "<bos>";
    private const string EosTok = "<eos>";
    private const string ThinkTok = "<think>";
    private const string ThinkEndTok = "</think>";
    private const int PadId = 0, UnkId = 1, BosId = 2, EosId = 3;
    /// <summary>Vocabulary id of the thinking-open marker (word mode).</summary>
    public const int ThinkTokenId = 4;
    /// <summary>Vocabulary id of the thinking-close marker (word mode).</summary>
    public const int ThinkEndTokenId = 5;
    /// <summary>Vocabulary id of the sequence-opening special (both modes).</summary>
    public const int BosTokenId = 2;
    /// <summary>Vocabulary id of the turn/sequence boundary special (both modes).</summary>
    public const int EosTokenId = 3;
    private int SpecialCount => _cfg.Tokenizer == ModelTokenizer.Word ? 6 : 4;
    private bool HasThinkTokens => _cfg.Tokenizer == ModelTokenizer.Word;

    // Vocabulary ---------------------------------------------------------
    private readonly List<string> _vocab = [PadTok, UnkTok, BosTok, EosTok];
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal)
    {
        [PadTok] = PadId, [UnkTok] = UnkId, [BosTok] = BosId, [EosTok] = EosId,
    };

    // Parameters ----------------------------------------------------------
    private double[][] _wte = [];   // [V][D]  token embeddings (also the output head, tied)
    private double[][] _wpe = [];   // [T][D]  learned positional embeddings
    private BlockParams[] _blocks = [];

    private sealed class BlockParams
    {
        /// <summary>Attention sub-layer's pre-norm affine parameters (gain, and bias when the norm kind carries one).</summary>
        public double[] Ln1G = [], Ln1B = [];
        /// <summary>Query / output projection weights, each [Dim][Dim]; key / value projections [KvDim][Dim] (GQA shares heads).</summary>
        public double[][] Wq = [], Wk = [], Wv = [], Wo = [];
        /// <summary>Biases of the query / key / value / output projections (length Dim / KvDim each; empty when the config drops biases).</summary>
        public double[] Bq = [], Bk = [], Bv = [], Bo = [];
        /// <summary>Feed-forward sub-layer's pre-norm affine parameters.</summary>
        public double[] Ln2G = [], Ln2B = [];
        /// <summary>FFN projections — Gelu: F1 up [F][Dim], F2 down [Dim][F]; SwiGlu: F1 gate [F][Dim], F3 up [F][Dim], F2 down [Dim][F].</summary>
        public double[][] F1 = [], F2 = [], F3 = [];
        /// <summary>Biases of the FFN projections (F1/F3 hidden-side, F2 output-side; empty when the config drops biases).</summary>
        public double[] Bf1 = [], Bf2 = [], Bf3 = [];
    }

    private double[] _lnFG = [], _lnFB = [];   // final norm
    /// <summary>RoPE tables — [ContextLen][HeadDim/2] cosines and sines (null when positions are learned).</summary>
    private double[][]? _ropeCos, _ropeSin;

    // Arch shorthands -----------------------------------------------------
    private bool UsesRms => _cfg.Norm == NormKind.RmsNorm;
    private bool UsesRope => _cfg.Position == PositionKind.Rope;
    private bool UsesSwiGlu => _cfg.Ffn == FfnKind.SwiGlu;
    private bool NoBias => !_cfg.Biases;
    private int KvDim => _cfg.EffectiveKvHeads * (_cfg.Dim / _cfg.Heads);

    // Rolling training corpus. Items are either plain sentences (encoded at
    // stream-build time like always) or dialogue blocks — pre-encoded token
    // fragments from ObserveDialogue that carry the llama.cpp reasoning
    // protocol's think markers, which no text encoding can produce.
    private readonly record struct BufferItem(string? Sentence, int[]? Fragment);
    private readonly Queue<BufferItem> _buffer = new();
    private long _tokensObserved;
    private long _tokensSinceTrain;
    private int _epochsTrained;
    private double _lastLoss;

    // Word ids added since the last deep training run — the "focus" set.
    // A tiny corpus teaches a word ONCE; without focus copies the windows
    // containing it are a rounding error of the epoch's sample and the word
    // never learns its context. TrainLocked over-weights these windows and
    // clears the set afterwards.
    private readonly HashSet<int> _recentWordIds = [];

    /// <summary>Creates an untrained model with the given configuration.</summary>
    public TransformerLM(TransformerConfig? config = null)
    {
        _cfg = config ?? new TransformerConfig();
        if (_cfg.Dim <= 0 || _cfg.Heads <= 0 || _cfg.Layers <= 0 || _cfg.ContextLen <= 2)
            throw new ArgumentException("TransformerConfig dimensions must be positive (ContextLen > 2).");
        if (_cfg.Dim % _cfg.Heads != 0)
            throw new ArgumentException($"Dim ({_cfg.Dim}) must be divisible by Heads ({_cfg.Heads}).");
        int kvh = _cfg.EffectiveKvHeads;
        if (kvh < 1 || kvh > _cfg.Heads || _cfg.Heads % kvh != 0)
            throw new ArgumentException(
                $"KvHeads ({_cfg.KvHeads}) must divide Heads ({_cfg.Heads}) evenly (1..Heads).");
        if (_cfg.Loop < 1 || _cfg.Loop > 8)
            throw new ArgumentException($"Loop ({_cfg.Loop}) must be between 1 and 8 (1 = classic architecture).");
        if (_cfg.Tokenizer == ModelTokenizer.ByteLevel) InitByteVocab();
        else { AddVocabSlot(ThinkTok); AddVocabSlot(ThinkEndTok); }   // ids 4, 5 (word mode)
        _rng = new Random(_cfg.Seed);
        Allocate();
    }

    private ByteLevelTokenizer _bpe = new();

    /// <summary>
    /// Optional per-byte inference bias (a ByteWeightTable flattened to the
    /// vocabulary, installed via <see cref="SetByteWeights"/>): nudges single
    /// bytes more or less likely at prediction time WITHOUT touching the
    /// trained weights — the "one weight per byte, assignable or added" knob.
    /// </summary>
    private double[]? _byteBias;

    /// <summary>
    /// Byte-level mode: the vocabulary is FIXED — specials, all 256 bytes and
    /// the trained merges — so observation never grows it and encoding never
    /// touches a dictionary. Token strings use the byte↔unicode map so they
    /// stay printable in exports and snapshots. Must run before Allocate.
    /// </summary>
    private void InitByteVocab()
    {
        _bpe = _cfg.ByteTokenizer ?? new ByteLevelTokenizer();
        _vocab.Clear();
        _index.Clear();
        foreach (var tok in ByteLevelTokenizer.SpecialTokens) AddVocabSlot(tok);
        for (int b = 0; b < 256; b++) AddVocabSlot(ByteMapper.TextForByte((byte)b));
        for (int i = 0; i < _bpe.MergeCount; i++)
            AddVocabSlot(_bpe.PieceText(ByteLevelTokenizer.MergeBase + i));
    }

    private void AddVocabSlot(string token)
    {
        _vocab.Add(token);
        _index[token] = _vocab.Count - 1;
    }

    private void Allocate()
    {
        int d = _cfg.Dim, t = _cfg.ContextLen, f = d * _cfg.FfnMult;
        int kvDim = KvDim;
        bool normBias = !UsesRms && !NoBias;   // RMSNorm never carries a bias
        _wte = Empty(_vocab.Count, d);
        _wpe = UsesRope ? [] : Empty(t, d);
        if (UsesRope) BuildRopeTables();
        _blocks = new BlockParams[_cfg.Layers];
        for (int l = 0; l < _cfg.Layers; l++)
        {
            _blocks[l] = new BlockParams
            {
                Ln1G = Ones(d), Ln1B = normBias ? Zeros(d) : [],
                Wq = Empty(d, d), Bq = NoBias ? [] : Zeros(d),
                Wk = Empty(kvDim, d), Bk = NoBias ? [] : Zeros(kvDim),
                Wv = Empty(kvDim, d), Bv = NoBias ? [] : Zeros(kvDim),
                Wo = Empty(d, d), Bo = NoBias ? [] : Zeros(d),
                Ln2G = Ones(d), Ln2B = normBias ? Zeros(d) : [],
                F1 = Empty(f, d), Bf1 = NoBias ? [] : Zeros(f),
                F2 = Empty(d, f), Bf2 = NoBias ? [] : Zeros(d),
                F3 = UsesSwiGlu ? Empty(f, d) : [],
                Bf3 = UsesSwiGlu && !NoBias ? Zeros(f) : [],
            };
        }
        _lnFG = Ones(d);
        _lnFB = normBias ? Zeros(d) : [];
        InitGaussianAll(std: 0.02);
    }

    // RoPE pair tables: position p rotates head-dim pair i by angle
    // p * freqBase^(-2i/headDim) — the llama.cpp / Llama convention (NeoX
    // half-split: pair (c, c+dh/2) rotates as one unit).
    private void BuildRopeTables()
    {
        int t = _cfg.ContextLen, dh = _cfg.Dim / _cfg.Heads, half = dh / 2;
        _ropeCos = new double[t][];
        _ropeSin = new double[t][];
        for (int p = 0; p < t; p++)
        {
            var cos = new double[half];
            var sin = new double[half];
            for (int i = 0; i < half; i++)
            {
                double angle = p * Math.Pow(_cfg.RopeFreqBase, -2.0 * i / dh);
                cos[i] = Math.Cos(angle);
                sin[i] = Math.Sin(angle);
            }
            _ropeCos[p] = cos;
            _ropeSin[p] = sin;
        }
    }

    // GPT-style init: N(0, 0.02) on learned matrices, ones/zeros on norms.
    private void InitGaussianAll(double std)
    {
        Fill(_wte, std);
        Fill(_wpe, std);
        foreach (var b in _blocks)
        {
            Fill(b.Wq, std); Fill(b.Wk, std); Fill(b.Wv, std); Fill(b.Wo, std);
            Fill(b.F1, std); Fill(b.F2, std); Fill(b.F3, std);
        }
    }

    private void Fill(double[][] m, double std)
    {
        for (int r = 0; r < m.Length; r++)
            for (int c = 0; c < m[r].Length; c++)
                m[r][c] = Gaussian(std);
    }

    private double Gaussian(double std)
    {
        double u1 = 1.0 - _rng.NextDouble();
        double u2 = 1.0 - _rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2) * std;
    }

    private static double[][] Empty(int rows, int cols) =>
        Enumerable.Range(0, rows).Select(_ => new double[cols]).ToArray();

    private static double[] Zeros(int n) => new double[n];
    private static double[] Ones(int n) => Enumerable.Repeat(1.0, n).ToArray();

    // ------------------------------------------------------------------
    // Public surface
    // ------------------------------------------------------------------

    /// <summary>The model's architecture configuration.</summary>
    public TransformerConfig Config { get { lock (_gate) return _cfg; } }

    /// <summary>Replaces the architecture configuration (MindModifier's
    /// retune path). Applies to the NEXT training pass; architecture
    /// changes need retraining to take full effect.</summary>
    public void SetConfig(TransformerConfig config)
    {
        lock (_gate)
        {
            _cfg = config ?? new TransformerConfig();
        }
    }

    /// <summary>Vocabulary strings in id order (specials first: &lt;pad&gt;, &lt;unk&gt;,
    /// &lt;bos&gt;, &lt;eos&gt;) — used by the export pipeline to write tokenizer metadata.</summary>
    public IReadOnlyList<string> ExportVocab()
    {
        lock (_gate) return _vocab.ToArray();
    }

    /// <summary>True once the model has completed at least one training pass.</summary>
    public bool IsTrained { get { lock (_gate) return _epochsTrained > 0; } }

    /// <summary>Distinct words the model knows (including 4 special tokens).</summary>
    public int VocabularySize { get { lock (_gate) return _vocab.Count; } }

    /// <summary>Total tokens the mind has fed the model so far.</summary>
    public long TokensObserved { get { lock (_gate) return _tokensObserved; } }

    /// <summary>How many sentences are waiting in the training buffer.</summary>
    public int BufferedSentences { get { lock (_gate) return _buffer.Count; } }

    /// <summary>Replaces the observation buffer (round 31 depth distillation:
    /// the distiller trains on the teacher's sentences alone, then restores
    /// the model's own corpus).</summary>
    public void ReplaceBuffer(IEnumerable<string> sentences)
    {
        lock (_gate)
        {
            _buffer.Clear();
            foreach (var s in sentences ?? Array.Empty<string>())
                _buffer.Enqueue(new BufferItem(s, null));
        }
    }

    /// <summary>Training epochs completed.</summary>
    public int EpochsTrained { get { lock (_gate) return _epochsTrained; } }

    /// <summary>Mean cross-entropy of the most recent training pass (nats/token).</summary>
    public double LastLoss { get { lock (_gate) return _lastLoss; } }

    /// <summary>Total trainable parameters (embeddings + blocks + head) —
    /// counted from the live tensors, so dropped biases, the absent RoPE
    /// position table and GQA-shaped K/V projections all report exactly.</summary>
    public int ParameterCount
    {
        get
        {
            lock (_gate)
            {
                int Mat(double[][] m) { int s = 0; foreach (var r in m) s += r.Length; return s; }
                int total = Mat(_wte) + Mat(_wpe) + _lnFG.Length + _lnFB.Length;
                foreach (var b in _blocks)
                {
                    total += b.Ln1G.Length + b.Ln1B.Length + b.Ln2G.Length + b.Ln2B.Length;
                    total += Mat(b.Wq) + Mat(b.Wk) + Mat(b.Wv) + Mat(b.Wo);
                    total += b.Bq.Length + b.Bk.Length + b.Bv.Length + b.Bo.Length;
                    total += Mat(b.F1) + Mat(b.F2) + Mat(b.F3);
                    total += b.Bf1.Length + b.Bf2.Length + b.Bf3.Length;
                }
                return total;
            }
        }
    }

    /// <summary>
    /// True when enough NEW language has accumulated since the last training
    /// pass to justify an automatic refresh (>= <c>AutoTrainTokens</c> new
    /// tokens and at least a handful of buffered sentences).
    /// </summary>
    public bool ShouldAutoTrain => _tokensSinceTrain >= AutoTrainTokens && _buffer.Count >= 8;

    /// <summary>New tokens that trigger a lazy automatic training pass.</summary>
    public const int AutoTrainTokens = 800;

    /// <summary>Epochs used by the automatic (lazy) training pass.</summary>
    public const int AutoTrainEpochs = 3;

    // ------------------------------------------------------------------
    // Observation — the buffer that training draws from
    // ------------------------------------------------------------------

    /// <summary>
    /// Feeds a piece of text to the model: sentences go into the rolling
    /// training buffer and their words join the vocabulary (new words get
    /// fresh embedding rows). Call for anything the mind reads or says.
    /// </summary>
    public void Observe(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        lock (_gate)
        {
            int added = 0;
            foreach (var sentence in SplitSentences(text))
            {
                _buffer.Enqueue(new BufferItem(sentence, null));
                added++;
                if (_cfg.Tokenizer == ModelTokenizer.Word)
                {
                    var words = Tokenize(sentence);
                    _tokensObserved += words.Length;
                    _tokensSinceTrain += words.Length;
                    foreach (var w in words) EnsureWord(w);
                }
                else
                {
                    int count = _bpe.Encode(sentence).Length;
                    _tokensObserved += count;
                    _tokensSinceTrain += count;
                }
            }
            while (_buffer.Count > MaxBufferedSentences) _buffer.Dequeue();
        }
    }

    /// <summary>
    /// Observes one structured dialogue turn — the chat shape the exported
    /// chat template and llama.cpp's reasoning protocol actually produce:
    /// <c>user …</c> &lt;eos&gt; [<c>effort …</c> &lt;eos&gt;]
    /// <c>assistant thought</c> &lt;think&gt; thought &lt;/think&gt; answer
    /// &lt;eos&gt;. Unlike <see cref="Observe"/>, the turn lands in the
    /// training buffer as ONE contiguous block (the think markers are
    /// inserted as tokens — no text encoding can produce them in word mode),
    /// so sampled windows see the full arc and generation learns to close
    /// the thought with <c>&lt;/think&gt;</c> before speaking the answer.
    /// A null <paramref name="thought"/> trains the direct-answer arc the
    /// <c>enable_thinking=false</c> cue needs (cue <c>assistant</c>, no think
    /// markers). An EMPTY (but non-null) <paramref name="thought"/> trains
    /// the INSTANT-CLOSE arc — markers present, no thought words — which
    /// teaches the model the other half of the thinking DECISION: an easy
    /// turn opens <c>&lt;think&gt;</c> (the template forces it) and closes it
    /// IMMEDIATELY instead of padding the block with pool phrases. Word mode
    /// only — byte-mode pieces cannot carry the markers.
    /// </summary>
    public void ObserveDialogue(string user, string? thought, string answer,
        string? effort = null)
    {
        if (!HasThinkTokens)
            throw new NotSupportedException(
                "ObserveDialogue requires the word tokenizer (the think markers are word-mode specials).");
        if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(answer))
            throw new ArgumentException("user and answer turns must be non-empty.");
        bool instantClose = thought is not null && !HasContent(thought);
        lock (_gate)
        {
            var fragment = new List<int>();
            void Add(string text)
            {
                if (text.Length == 0) return;
                foreach (var w in Tokenize(text)) EnsureWord(w);
                fragment.AddRange(EncodeText(text));
            }
            // The role prefix is part of the trained surface: the exported
            // chat template renders "{{ role }}{{ sep }}{{ content }}" —
            // "user hello<eos>…" — so the arc must carry the same prefix, or
            // every deployed prompt starts with a token the model has never
            // seen in position.
            Add("user " + user);
            fragment.Add(EosId);
            if (!string.IsNullOrWhiteSpace(effort)) { Add("effort " + effort); fragment.Add(EosId); }
            if (thought is null)
            {
                Add("assistant");
            }
            else
            {
                Add("assistant thought");
                fragment.Add(ThinkTokenId);
                Add(thought ?? "");
                fragment.Add(ThinkEndTokenId);
            }
            Add(answer);
            var block = fragment.ToArray();
            _buffer.Enqueue(new BufferItem(null, block));
            _tokensObserved += block.Length;
            _tokensSinceTrain += block.Length;
            while (_buffer.Count > MaxBufferedSentences) _buffer.Dequeue();
        }
    }

    /// <summary>How many structured dialogue turns are waiting in the
    /// training buffer (alongside the plain sentences).</summary>
    public int BufferedDialogues { get { lock (_gate) return _buffer.Count(b => b.Fragment is not null); } }

    /// <summary>Maximum sentences kept in the rolling training buffer.</summary>
    public const int MaxBufferedSentences = 1000;

    /// <summary>
    /// Grows the vocabulary by one word when it is not already known (word
    /// tokenizer only; the byte vocabulary is fixed): a fresh row in the
    /// token-embedding table, Adam moments reset for the new shape. This is
    /// how <c>mind.Train(word, meaning)</c> teaches a brand-new word to BOTH
    /// language models — the n-gram learns it through its observation line,
    /// the transformer through this table growth plus its training lines.
    /// </summary>
    public void EnsureWord(string word)
    {
        if (_cfg.Tokenizer == ModelTokenizer.ByteLevel) return; // fixed byte vocabulary
        if (_index.ContainsKey(word)) return;
        if (_vocab.Count >= _cfg.MaxVocab) return; // beyond the cap: <unk> covers it

        // Grow the token embedding table and reset Adam moments (shapes changed).
        int id = _vocab.Count;
        _vocab.Add(word);
        _index[word] = id;
        var row = new double[_cfg.Dim];
        for (int c = 0; c < _cfg.Dim; c++) row[c] = Gaussian(0.02);
        _wte = [.. _wte, row];
        _adam.Reset();
        _recentWordIds.Add(id);   // newly known words get focus copies
    }

    /// <summary>
    /// HOT-START for a freshly taught word: replaces the random row
    /// <see cref="EnsureWord"/> left with the (rescaled) mean of the seed
    /// words' rows — its synonym, or the words of its meaning phrase. The
    /// word now sits in embedding space NEXT TO what it means before any
    /// training runs, which is the single biggest fast-learning lever a
    /// tiny model has: even one training line then pulls the right
    /// neighbors, because the geometry is already pointing the right way.
    /// (The mean of n independent 0.02-std rows has std 0.02/√n; the result
    /// is rescaled by √n so the seeded row keeps the trained distribution's
    /// spread.) Words with no known seeds keep their random row.
    /// </summary>
    public void SeedWordEmbedding(string word, IReadOnlyList<string> seeds)
    {
        if (_cfg.Tokenizer == ModelTokenizer.ByteLevel) return;
        if (seeds is null || seeds.Count == 0) return;
        lock (_gate)
        {
            if (!_index.TryGetValue(word, out int id)) return;
            double[] acc = null!;
            int n = 0;
            foreach (var s in seeds)
            {
                if (!_index.TryGetValue(s, out int sid) || sid == id) continue;
                acc ??= new double[_cfg.Dim];
                for (int c = 0; c < _cfg.Dim; c++) acc[c] += _wte[sid][c];
                n++;
            }
            if (n == 0) return;
            double scale = Math.Sqrt(n);
            for (int c = 0; c < _cfg.Dim; c++)
                _wte[id][c] = acc[c] / n * scale;
            _recentWordIds.Add(id);
        }
    }

    /// <summary>
    /// Euclidean distance between two known words' embedding rows — the
    /// diagnostic behind hot-start seeding (a taught word should sit close
    /// to its synonym/meaning words BEFORE any training). Throws for
    /// unknown words; byte-level models have one row per byte, so the
    /// word-level table is required.
    /// </summary>
    public double EmbeddingDistance(string a, string b)
    {
        if (_cfg.Tokenizer == ModelTokenizer.ByteLevel)
            throw new NotSupportedException("Embedding distances need the word-level vocabulary.");
        lock (_gate)
        {
            int ia = _index.GetValueOrDefault(a, -1), ib = _index.GetValueOrDefault(b, -1);
            if (ia < 0 || ib < 0)
                throw new KeyNotFoundException($"unknown word: {(ia < 0 ? a : b)}");
            double sum = 0;
            for (int c = 0; c < _cfg.Dim; c++)
            {
                var d = _wte[ia][c] - _wte[ib][c];
                sum += d * d;
            }
            return Math.Sqrt(sum);
        }
    }

    // ------------------------------------------------------------------
    // Tokenization — identical normalization to NextTokenModel
    // ------------------------------------------------------------------

    private static IEnumerable<string> SplitSentences(string text)
    {
        foreach (var part in text.Split(new[] { '.', '!', '?', ';', '\n', '\r' },
                     StringSplitOptions.RemoveEmptyEntries))
        {
            var t = part.Trim();
            if (t.Length > 0) yield return t;
        }
    }

    private static string[] Tokenize(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var clean = new string(text.ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : ' ')
            .ToArray());
        return clean.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    private int EncodeWord(string word) => _index.TryGetValue(word, out var id) ? id : UnkId;

    /// <summary>
    /// Text → token ids for the configured tokenizer: word mode walks the
    /// normalized words through the dictionary; byte mode maps UTF-8 bytes
    /// (collapsing trained merges) straight to ids.
    /// </summary>
    private int[] EncodeText(string text)
    {
        if (_cfg.Tokenizer == ModelTokenizer.ByteLevel) return _bpe.Encode(text);
        var words = Tokenize(text ?? "");
        var ids = new int[words.Length];
        for (int i = 0; i < words.Length; i++) ids[i] = EncodeWord(words[i]);
        return ids;
    }

    /// <summary>Printable text of a token id in either mode (byte pieces in the
    /// byte↔unicode map form, e.g. a leading space shows as Ġ).</summary>
    private string TokenText(int id) =>
        _cfg.Tokenizer == ModelTokenizer.ByteLevel ? _bpe.PieceText(id) : _vocab[id];

    private int[] EncodeContext(string context)
    {
        var ids = EncodeText(context ?? "").ToList();
        if (ids.Count == 0) ids.Add(BosId);
        if (ids.Count > _cfg.ContextLen) ids = ids.TakeLast(_cfg.ContextLen).ToList();
        return [.. ids];
    }

    // ------------------------------------------------------------------
    // Training
    // ------------------------------------------------------------------

    /// <summary>
    /// Runs an automatic (lazy) training pass when <see cref="ShouldAutoTrain"/>
    /// allows it; otherwise a no-op returning null. Called by the mind after
    /// observation bursts.
    /// </summary>
    public TransformerTrainingReport? AutoTrain()
    {
        lock (_gate)
            return ShouldAutoTrain ? TrainLocked(TransformerTrainOptions.For(AutoTrainEpochs)) : null;
    }

    /// <summary>
    /// Trains the transformer on everything in the observation buffer for
    /// <paramref name="epochs"/> epochs. Returns the training report.
    /// </summary>
    public TransformerTrainingReport Train(int epochs = 12)
    {
        lock (_gate)
            return TrainLocked(new TransformerTrainOptions { Epochs = Math.Max(1, epochs) });
    }

    /// <summary>
    /// Trains with full loop control — epochs, a per-run learning rate with
    /// per-epoch decay, early stopping on stalled loss, and a progress
    /// callback fired after every epoch. See <see cref="TransformerTrainOptions"/>.
    /// </summary>
    public TransformerTrainingReport Train(TransformerTrainOptions options)
    {
        lock (_gate)
            return TrainLocked(options);
    }

    private TransformerTrainingReport TrainLocked(TransformerTrainOptions options)
    {
        var clock = Stopwatch.StartNew();

        // Build the token stream: buffer items separated by <eos>. No
        // <bos> — the exported GGUF sets add_bos_token=false, so llama.cpp
        // prompts begin at position 0 with the user turn, and the learned
        // positional embeddings must match that layout exactly. Plain sentences are encoded here; dialogue
        // blocks from ObserveDialogue append their pre-encoded fragment
        // (which already carries the user/effort/think/answer arc's own
        // <eos> boundaries) so the arc stays contiguous. llama.cpp (and
        // Mind's own runtime) feed prompts as LEFT-ALIGNED token sequences
        // whose turns are joined with <eos>, so training windows must cross
        // sentence boundaries and sit at positions 0..k-1.
        //
        // VALIDATION SPLIT: explicit ValidationLines, or — when none are
        // given — the tail of the buffer (ValidationFraction, minimum 8
        // items) is held OUT of the training stream and scored every epoch.
        // Early stopping then watches the HELD-OUT loss instead of the
        // training loss: training loss keeps falling while the model
        // memorizes its windows, which is exactly how the old loop ran all
        // 30 epochs into a state worse than uniform on anything it had not
        // memorized. With RestoreBest the weights roll back to the best
        // monitored epoch before returning.
        var stream = new List<int>();
        List<int[]>? valSeqs = null;
        List<BufferItem> trainItems;
        if (options.ValidationLines is { Count: > 0 } explicitVal)
        {
            trainItems = [.. _buffer];
            valSeqs = explicitVal.Select(FrameSequence).Where(s => s.Length > 1).ToList();
        }
        else if (options.ValidationFraction > 0 && _buffer.Count >= 8)
        {
            var items = _buffer.ToArray();
            int holdOut = Math.Max(1, (int)Math.Round(items.Length * Math.Min(0.5, options.ValidationFraction)));
            trainItems = [.. items[..^holdOut]];
            valSeqs = items[^holdOut..]
                .Select(item => item.Fragment is not null
                    ? item.Fragment.Append(EosId).ToArray()
                    : FrameSequence(item.Sentence!))
                .Where(s => s.Length > 1).ToList();
            if (valSeqs.Count == 0) valSeqs = null;
        }
        else
        {
            trainItems = [.. _buffer];
        }
        var boundaryX = new List<int[]>();
        var boundaryY = new List<int[]>();
        var boundaryK = new List<int>();
        foreach (var item in trainItems)
        {
            int start = stream.Count;
            AppendItem(item, stream);
            // Data augmentation: augmented variants of PLAIN sentences join
            // the stream after the clean copy (dialogue fragments are never
            // augmented — their token layout is deployment-exact).
            if (item.Fragment is null && options.AugmentationCopies > 0)
            {
                for (int copy = 0; copy < options.AugmentationCopies; copy++)
                {
                    var variant = CorpusAugmenter.Variant(
                        item.Sentence!, copy, options.Synonyms, _cfg.Seed);
                    if (variant is null) continue;
                    stream.AddRange(EncodeText(variant));
                    stream.Add(EosId);
                }
            }
            if (item.Fragment is null) continue;
            foreach (var rel in ComputeArcBoundaries(item.Fragment))
            {
                // A think-close boundary whose window cannot hold the user
                // turn (arc longer than the context) teaches the answer
                // MARGINALLY — an unconditioned average over every prompt —
                // and those windows outnumber the discriminating short ones,
                // drowning the answer bridge in noise. Skip them: the
                // answer-last boundary needs no user context, and the
                // think-close transition transfers from the short arcs.
                if (item.Fragment[rel] == ThinkEndTokenId && rel >= _cfg.ContextLen)
                    continue;
                // Deployment-exact window: THE ARC ALONE, truncated to the
                // last ContextLen tokens ending at the boundary — the layout
                // llama.cpp renders for a conversation's FIRST message
                // (add_bos_token=false, no history before the user turn).
                int s = Math.Max(0, rel - _cfg.ContextLen + 1);
                int k = rel - s + 1;
                var x = new int[_cfg.ContextLen];
                for (int j = 0; j < k; j++) x[j] = item.Fragment[s + j];
                var y = new int[_cfg.ContextLen];
                for (int j = 0; j + 1 < k; j++) y[j] = x[j + 1];
                y[k - 1] = rel + 1 < item.Fragment.Length ? item.Fragment[rel + 1] : EosId;
                // Per-transition weight: think-close (</think> → answer) and
                // answer-close (→ <eos>) get EXTRA copies — these are the two
                // decisions the rambling failure mode gets wrong (thought-pool
                // words in the answer position; never stopping after the
                // answer). Think-open and direct-cue boundaries keep the base.
                int boundaryCopies = Math.Max(1, options.BoundaryWindowCopies)
                    + (item.Fragment[rel] == ThinkEndTokenId ? options.ThinkCloseCopies : 0)
                    + (y[k - 1] == EosId ? options.AnswerCloseCopies : 0);
                for (int copy = 0; copy < boundaryCopies; copy++)
                { boundaryX.Add(x); boundaryY.Add(y); boundaryK.Add(k); }

                // Mid-conversation window: the same boundary with the stream's
                // own history before it — the layout llama.cpp renders once
                // earlier turns exist.
                int b = start + rel;
                if (b + 1 < stream.Count)
                {
                    int hs = Math.Max(0, b - _cfg.ContextLen + 1);
                    int hk = b - hs + 1;
                    var hx = new int[_cfg.ContextLen];
                    for (int j = 0; j < hk; j++) hx[j] = stream[hs + j];
                    var hy = new int[_cfg.ContextLen];
                    for (int j = 0; j + 1 < hk; j++) hy[j] = hx[j + 1];
                    hy[hk - 1] = stream[b + 1];
                    int midCopies = Math.Max(1, options.BoundaryWindowCopies)
                        + (item.Fragment[rel] == ThinkEndTokenId ? options.ThinkCloseCopies : 0)
                        + (hy[hk - 1] == EosId ? options.AnswerCloseCopies : 0);
                    for (int copy = 0; copy < midCopies; copy++)
                    { boundaryX.Add(hx); boundaryY.Add(hy); boundaryK.Add(hk); }
                }
            }
        }
        _tokensSinceTrain = 0;

        if (stream.Count < 3)
        {
            // Not enough language yet — do not perturb the weights on 2 tokens.
            return new TransformerTrainingReport
            {
                Epochs = 0, Windows = 0, InitialLoss = _lastLoss, FinalLoss = _lastLoss,
                Parameters = ParameterCount, Vocabulary = _vocab.Count, Duration = clock.Elapsed,
                PerEpochLosses = new List<double>(), LearningRates = new List<double>(),
            };
        }

        int planned = Math.Max(1, options.Epochs);
        double lr = options.LearningRate ?? _cfg.LearningRate;
        // LR schedule: cosine to CosineMinFraction (with linear warmup) or the
        // classic multiplicative decay. The per-epoch rate is computed at the
        // top of each iteration.
        bool cosine = options.CosineMinFraction < 1.0 && planned > 1;
        int warm = Math.Max(0, Math.Min(options.WarmupEpochs, planned - 1));
        var perEpoch = new List<double>();
        var valEpoch = new List<double>();
        var rates = new List<double>();
        double best = double.PositiveInfinity;
        double bestVal = double.NaN;
        WeightSnapshot? bestWeights = null;
        int stagnant = 0, ran = 0;
        bool stoppedEarly = false, restoredBest = false;

        // The training loop: the window set is SAMPLED ONCE — contiguous
        // LEFT-ALIGNED slices stream[i..i+k) at positions 0..k-1 (k ≤
        // ContextLen), targets shifted left with the true next stream token
        // at position k-1, positions ≥ k masked out of the loss. Every
        // window length occurs at every stream position, exactly the layouts
        // llama.cpp's left-aligned prompts (and PadTokens' truncation)
        // produce. A fixed set keeps the per-epoch losses comparable (each
        // epoch sees the same windows in a fresh order); a fresh set every
        // epoch would make the loss fluctuate with the sample, not the
        // learning. WindowLengthBias forces that share of windows to the
        // FULL available length (k = min(ContextLen, remaining)): uniform k
        // left 92% of windows shorter than the context, so the user →
        // thought → answer arc of a dialogue (10–13 tokens) was almost never
        // trained and the exported model could not bridge cue to answer.
        var rng = new Random(_cfg.Seed + _epochsTrained * 7919);
        int sLen = stream.Count;
        int epochWindowCount = Math.Min(_cfg.MaxWindowsPerEpoch, sLen - 1);
        var windowsX = new List<int[]>(epochWindowCount);
        var windowsY = new List<int[]>(epochWindowCount);
        var windowsK = new List<int>(epochWindowCount);
        for (int w = 0; w < epochWindowCount; w++)
        {
            int i = rng.Next(sLen - 1);
            int maxK = Math.Min(_cfg.ContextLen, sLen - i - 1);
            int k = rng.NextDouble() < options.WindowLengthBias
                ? maxK
                : 1 + rng.Next(maxK);
            var x = new int[_cfg.ContextLen];
            for (int j = 0; j < k; j++) x[j] = stream[i + j];
            var y = new int[_cfg.ContextLen];
            for (int j = 0; j + 1 < k; j++) y[j] = x[j + 1];
            y[k - 1] = stream[i + k];   // true next token; i + k < sLen
            windowsX.Add(x);
            windowsY.Add(y);
            windowsK.Add(k);
        }

        // Boundary windows (both layouts above): the structural transitions
        // of dialogue arcs — the direct-answer cue (assistant → answer), the
        // think-close marker (</think> → answer) and the answer's last token
        // (→ <eos>) — are the whole point of chat training, yet a uniform
        // window sample ends on one only ~5% of the time, so the exported
        // model could open a thought but never reliably reach the answer.
        windowsX.AddRange(boundaryX);
        windowsY.AddRange(boundaryY);
        windowsK.AddRange(boundaryK);

        // Focus copies for RECENTLY-TAUGHT words: every window whose input
        // contains one joins the set again N extra times. A tiny corpus
        // teaches a word once — this is what turns that one teaching into
        // real gradient signal on the word's embedding (which hot-start
        // seeding placed next to its semantic neighbors).
        if (options.FocusNewWordCopies > 0 && _recentWordIds.Count > 0)
        {
            var focusX = new List<int[]>();
            var focusY = new List<int[]>();
            var focusK = new List<int>();
            for (int w = 0; w < windowsX.Count; w++)
            {
                bool hasRecent = false;
                var xw = windowsX[w];
                for (int j = 0; j < xw.Length && !hasRecent; j++)
                    hasRecent = _recentWordIds.Contains(xw[j]);
                if (!hasRecent) continue;
                for (int copy = 0; copy < options.FocusNewWordCopies; copy++)
                { focusX.Add(xw); focusY.Add(windowsY[w]); focusK.Add(windowsK[w]); }
            }
            windowsX.AddRange(focusX);
            windowsY.AddRange(focusY);
            windowsK.AddRange(focusK);
        }

        epochWindowCount = windowsX.Count;
        var order = Enumerable.Range(0, epochWindowCount).ToArray();
        double initialLoss = double.NaN, finalLoss = double.NaN;

        for (int e = 0; e < planned; e++)
        {
            // This epoch's rate: warmup ramp, then cosine decay to the floor
            // fraction — or the untouched base rate when a multiplicative
            // Decay schedule drives the run instead.
            double rate;
            if (cosine)
            {
                if (warm > 0 && e < warm)
                    rate = lr * (e + 1.0) / warm;
                else
                {
                    int span = planned - 1 - warm;
                    double frac = span > 0 ? (double)(e - warm) / span : 1.0;
                    double minFrac = options.CosineMinFraction;
                    rate = lr * (minFrac + (1.0 - minFrac) * 0.5 * (1.0 + Math.Cos(Math.PI * frac)));
                }
            }
            else
            {
                rate = lr;
            }

            // Fisher-Yates with the epoch rng, then take the whole set.
            for (int i = order.Length - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }

            double lossSum = 0;
            int lossN = 0;

            for (int start = 0; start < epochWindowCount; start += _cfg.BatchSize)
            {
                int end = Math.Min(epochWindowCount, start + _cfg.BatchSize);
                double loss = TrainBatch(windowsX, windowsY, windowsK, order, start, end, rate,
                    options.LabelSmoothing);
                if (double.IsNaN(initialLoss)) initialLoss = loss;
                lossSum += loss * (end - start);
                lossN += end - start;
            }
            finalLoss = lossN > 0 ? lossSum / lossN : finalLoss;
            _lastLoss = finalLoss;
            perEpoch.Add(finalLoss);
            rates.Add(rate);
            ran = e + 1;

            // Held-out loss after this epoch's updates — the metric early
            // stopping watches (training loss only when nothing is held out).
            double monitored = finalLoss;
            if (valSeqs is not null)
            {
                double valSum = 0; int valN = 0;
                foreach (var seq in valSeqs)
                {
                    var (sum, _, count, _) = ScoreSequence(seq);
                    valSum += sum; valN += count;
                }
                double valLoss = valN > 0 ? valSum / valN : double.NaN;
                valEpoch.Add(valLoss);
                if (!double.IsNaN(valLoss)) monitored = valLoss;
            }
            options.Progress?.Invoke(ran, planned, finalLoss);

            if (monitored < best - options.MinDelta)
            {
                best = monitored;
                bestVal = valSeqs is not null && valEpoch.Count > 0 ? valEpoch[^1] : double.NaN;
                if (options.RestoreBest) bestWeights = TakeSnapshot();
                stagnant = 0;
            }
            else if (options.Patience > 0 && ++stagnant >= options.Patience && ran < planned)
            {
                stoppedEarly = true;
                break;
            }
            if (!cosine) lr *= options.Decay;
        }

        // Roll the weights back to the best monitored epoch (default on):
        // the caller trains for a MODEL, not a training-loss number. The
        // snapshot also restores the lastLoss it was taken with (NaN here
        // would break the JSON snapshot serialization downstream).
        if (options.RestoreBest && bestWeights is not null && ran > 0)
        {
            RestoreSnapshot(bestWeights);
            restoredBest = true;
        }

        _epochsTrained += ran;
        // The taught words have now trained — they are no longer "new".
        _recentWordIds.Clear();
        clock.Stop();
        return new TransformerTrainingReport
        {
            Epochs = ran,
            Windows = ran > 0 ? epochWindowCount : 0,
            InitialLoss = double.IsNaN(initialLoss) ? finalLoss : initialLoss,
            FinalLoss = finalLoss,
            Parameters = ParameterCount,
            Vocabulary = _vocab.Count,
            Duration = clock.Elapsed,
            PerEpochLosses = perEpoch,
            LearningRates = rates,
            StoppedEarly = stoppedEarly,
            ValidationLosses = valEpoch.Count > 0 ? valEpoch : null,
            BestValidationLoss = valSeqs is not null && !double.IsNaN(bestVal) ? bestVal : null,
            RestoredBest = restoredBest,
        };
    }

    // Appends one buffer item to the training stream, closing it with <eos>
    // (dialogue fragments keep their internal turn boundaries; the <eos>
    // here closes the answer exactly like the exported chat format does).
    private void AppendItem(BufferItem item, List<int> stream)
    {
        if (item.Fragment is not null) stream.AddRange(item.Fragment);
        else stream.AddRange(EncodeText(item.Sentence!));
        stream.Add(EosId);
    }

    // Structural positions inside a dialogue fragment whose NEXT token is a
    // transition the model must learn exactly: the bare assistant cue of a
    // direct-answer arc (→ the answer's first word), the think-open marker
    // (→ the thought's first word — the template puts <think> IN the prompt,
    // so generation starts here), the think-close marker (→ the answer's
    // first word), and the fragment's last token (→ the closing <eos>).
    // Random window sampling rarely ends on one of these; TrainLocked
    // guarantees each one a full-length window every epoch.
    private List<int> ComputeArcBoundaries(int[] fragment)
    {
        var result = new List<int>();
        int assistantId = _index.GetValueOrDefault("assistant", -1);
        int thoughtId = _index.GetValueOrDefault("thought", -1);
        for (int j = 0; j + 1 < fragment.Length; j++)
            if (fragment[j] == ThinkEndTokenId
                || fragment[j] == ThinkTokenId
                // The close DECISION: the thought's last token must PREDICT
                // </think>. Without this boundary the emission of the close
                // marker is trained only through randomly sampled windows
                // (~a 10% shot per epoch), while every phrase→phrase
                // transition is trained in full-arc windows — so a trained
                // model chains pool phrases forever and never closes the
                // thought. The close decision is context-free by design
                // (the thought pool is fixed), so these windows are added
                // at every arc length, no user-turn skip.
                || fragment[j + 1] == ThinkEndTokenId
                || (assistantId >= 0 && fragment[j] == assistantId && fragment[j + 1] != thoughtId))
                result.Add(j);
        result.Add(fragment.Length - 1);
        return result.Distinct().ToList();
    }

    // Sentence/text → token sequence + closing <eos> for held-out scoring —
    // the framing a line has inside the training stream and an observed line
    // has inside a llama.cpp prompt (add_bos_token=false: no <bos>).
    private int[] FrameSequence(string text)
    {
        var ids = EncodeText(text).ToList();
        ids.Add(EosId);
        return [.. ids];
    }

    // Trains one Adam batch of sampled windows at the given rate; returns the
    // batch's mean loss over the UNMASKED positions (a window of content
    // length k trains positions 0..k-1 only — the tail positions hold no
    // meaningful targets).
    private static bool HasContent(string? s) =>
        !string.IsNullOrWhiteSpace(s);

    private double TrainBatch(List<int[]> xs, List<int[]> ys, List<int> ks,
        int[] order, int start, int end, double lr, double labelSmoothing)
    {
        int t = _cfg.ContextLen, v = _vocab.Count;
        var grads = NewGrads();
        double lossSum = 0;
        double eps = Math.Clamp(labelSmoothing, 0.0, 0.9);

        for (int s = start; s < end; s++)
        {
            var cache = ForwardWindow(xs[order[s]], training: true);
            var targets = ys[order[s]];
            int k = Math.Min(ks[order[s]], t);

            // Cross-entropy + softmax over the whole vocabulary, at the
            // unmasked positions (0..k-1); masked positions get zero gradient.
            // With label smoothing ε the one-hot target becomes
            // (1−ε)·one-hot + ε/vocab — gradient P − target, loss
            // −[(1−ε)·logP_t + ε/V·Σ logP_i] — which stops a tiny model
            // driving confidence to 1 on few-shot tokens and calibrates the
            // eos/answer decisions the chat protocol depends on.
            var dLogits = new double[t][];
            double windowLoss = 0;
            for (int p = 0; p < t; p++)
            {
                var row = new double[v];
                if (p >= k)
                {
                    dLogits[p] = row;
                    continue;
                }
                double lossRow = 0;
                double uniform = eps / v;
                for (int i = 0; i < v; i++)
                {
                    row[i] = cache.Probs[p][i];
                    double lp = Math.Log(Math.Max(cache.Probs[p][i], 1e-12));
                    if (i == targets[p])
                    {
                        lossRow -= (1.0 - eps) * lp;
                        row[i] -= 1.0 - eps;
                    }
                    lossRow -= uniform * lp;
                    row[i] -= uniform;
                }
                for (int i = 0; i < v; i++) row[i] /= k;   // mean over trained positions
                dLogits[p] = row;
                windowLoss += lossRow;
            }
            BackwardWindow(cache, targets, dLogits, grads);
            // This window's per-position mean. (The old code divided the
            // RUNNING batch total here, folding every earlier window's loss
            // into the reported number — the "loss" the report and the early
            // stopping watched was not the mean cross-entropy at all.)
            lossSum += windowLoss / k;
        }

        int batch = end - start;
        ApplyGrads(grads, batch, lr);
        return lossSum / batch;
    }

    // ------------------------------------------------------------------
    // Forward pass (one window)
    // ------------------------------------------------------------------

    private sealed class WindowCache
    {
        /// <summary>Input token ids, already padded to exactly ContextLen.</summary>
        public int[] Tokens = [];
        /// <summary>Token + positional embeddings entering the block stack — [ContextLen][Dim].</summary>
        public double[][] X0 = [];
        /// <summary>One cache per block application (stack × loop), in forward order.</summary>
        public List<LayerCache> Layers = [];
        /// <summary>Final norm's per-row statistics (LayerNorm: mean + 1/std; RMSNorm: 1/rms only) and normalized inputs/outputs.</summary>
        public double[] LnFMean = [], LnFInvStd = [], LnFRmsInv = [];
        /// <summary>Final LayerNorm's normalized inputs and outputs — [ContextLen][Dim].</summary>
        public double[][] LnFHat = [], LnFOut = [];
        /// <summary>Raw logits and softmax probabilities over the vocabulary — [ContextLen][Vocab].</summary>
        public double[][] Logits = [], Probs = [];
    }

    private sealed class LayerCache
    {
        /// <summary>Residual stream entering this block application — [ContextLen][Dim].</summary>
        public double[][] XIn = [];
        /// <summary>Attention norm's per-row statistics (LayerNorm: mean + 1/std; RMSNorm: 1/rms only).</summary>
        public double[] Mean1 = [], InvStd1 = [], Rms1Inv = [];
        /// <summary>Attention norm's normalized inputs and outputs.</summary>
        public double[][] Ln1Hat = [], Ln1Out = [];
        /// <summary>Per-position query / key / value projections — [ContextLen][Dim] / [ContextLen][KvDim].</summary>
        public double[][] Q = [], K = [], V = [];
        /// <summary>Pre-RoPE query / key projections (null when positions are learned — Q/K then already are).</summary>
        public double[][]? QPre, KPre;
        /// <summary>Attention probabilities after dropout — what the forward pass actually weighted the values with.</summary>
        public double[][][] Attn = [];        // [H][T][T] post-dropout probabilities (what the forward used)
        /// <summary>Pre-dropout softmax output, same shape — the softmax backward differentiates through these.</summary>
        public double[][][] AttnRaw = [];     // [H][T][T] pre-dropout softmax output (for backward)
        /// <summary>Inverted dropout mask (0 or 1/keep) on the attention probabilities; null when dropout is off or not training.</summary>
        public double[][][]? AttnMask;        // dropout mask (scaled), null when dropout is off
        /// <summary>Per-head value mixes concatenated across heads, and the attention output projection — [ContextLen][Dim].</summary>
        public double[][] AttnConcat = [], AttnProj = [];
        /// <summary>Residual stream after the attention sub-layer (block input + projected attention).</summary>
        public double[][] X2 = [];
        /// <summary>Feed-forward norm's per-row statistics (LayerNorm: mean + 1/std; RMSNorm: 1/rms only).</summary>
        public double[] Mean2 = [], InvStd2 = [], Rms2Inv = [];
        /// <summary>Feed-forward norm's normalized inputs and outputs.</summary>
        public double[][] Ln2Hat = [], Ln2Out = [];
        /// <summary>FFN pre-activations (Gelu: the single hidden projection; SwiGlu: the GATE projection) and hidden activations — [ContextLen][FfnDim].</summary>
        public double[][] FPre = [], FGel = [];
        /// <summary>SwiGLU up-projection pre-activations — [ContextLen][FfnDim] (empty for Gelu).</summary>
        public double[][] UPre = [];
        /// <summary>Inverted dropout mask on the hidden activations; null when dropout is off or not training.</summary>
        public double[][]? FMask;
        /// <summary>FFN output projection and the block's outgoing residual stream — [ContextLen][Dim].</summary>
        public double[][] FOut = [], XOut = [];
    }

    private WindowCache ForwardWindow(int[] tokens, bool training)
    {
        int d = _cfg.Dim, t = _cfg.ContextLen;
        var cache = new WindowCache { Tokens = tokens };

        // Embeddings: token (+ learned position; RoPE rotates inside the
        // attention sub-layer instead — no position table exists).
        var x0 = new double[t][];
        for (int p = 0; p < t; p++)
        {
            var row = new double[d];
            int tok = tokens[p];
            if (UsesRope)
            {
                for (int c = 0; c < d; c++) row[c] = _wte[tok][c];
            }
            else
            {
                for (int c = 0; c < d; c++) row[c] = _wte[tok][c] + _wpe[p][c];
            }
            x0[p] = row;
        }
        cache.X0 = x0;

        double[][] a = x0;
        // Loop Transformer: the block stack runs <see cref="TransformerConfig.Loop"/>
        // times per pass — one LayerCache per APPLICATION (the backward pass
        // needs every application's activations), while the weights stay the
        // shared stack's (gradients accumulate into each block's slot).
        for (int loop = 0; loop < _cfg.Loop; loop++)
        {
            foreach (var block in _blocks)
            {
                var lc = new LayerCache { XIn = a };
                ForwardBlock(block, lc, training);
                a = lc.XOut;
                cache.Layers.Add(lc);
            }
        }

        // Final norm.
        double[][] lnOut, lnHat; double[] lnMean, lnInvStd;
        if (UsesRms)
        {
            (lnOut, lnInvStd) = RmsNormForward(a, _lnFG);
            lnHat = []; lnMean = [];
            cache.LnFRmsInv = lnInvStd;
        }
        else
        {
            (lnOut, lnHat, lnMean, lnInvStd) = LayerNormForward(a, _lnFG, _lnFB);
            cache.LnFMean = lnMean; cache.LnFInvStd = lnInvStd;
        }
        cache.LnFOut = lnOut; cache.LnFHat = lnHat;

        // Weight-tied head: logits = hf @ Wte^T  →  [T][V]
        var logits = new double[t][];
        for (int p = 0; p < t; p++)
        {
            var row = new double[_vocab.Count];
            for (int i = 0; i < _vocab.Count; i++)
            {
                double sum = 0;
                var emb = _wte[i];
                for (int c = 0; c < d; c++) sum += lnOut[p][c] * emb[c];
                row[i] = sum;
            }
            logits[p] = row;
        }
        cache.Logits = logits;

        // Softmax (for scoring/sampling and as the cached training probability).
        var probs = new double[t][];
        for (int p = 0; p < t; p++) probs[p] = Softmax(logits[p]);
        cache.Probs = probs;

        return cache;
    }

    private void ForwardBlock(BlockParams b, LayerCache lc, bool training)
    {
        int d = _cfg.Dim, t = _cfg.ContextLen, h = _cfg.Heads, dh = d / h, f = d * _cfg.FfnMult;
        int kvH = _cfg.EffectiveKvHeads, kvDim = kvH * dh, headsPerKv = h / kvH;

        // ---- sub-layer 1: attention over norm(residual) ----
        double[][] ln1Out;
        if (UsesRms)
        {
            (ln1Out, var inv1) = RmsNormForward(lc.XIn, b.Ln1G);
            lc.Rms1Inv = inv1;
        }
        else
        {
            var (o1, hat1, m1, iv1) = LayerNormForward(lc.XIn, b.Ln1G, b.Ln1B);
            lc.Ln1Hat = hat1; lc.Mean1 = m1; lc.InvStd1 = iv1;
            ln1Out = o1;
        }
        lc.Ln1Out = ln1Out;

        var q = MatMulAdd(ln1Out, b.Wq, b.Bq);   // [T][D]
        var k = MatMulAdd(ln1Out, b.Wk, b.Bk);   // [T][KvDim]
        var v = MatMulAdd(ln1Out, b.Wv, b.Bv);
        if (UsesRope)
        {
            lc.QPre = q; lc.KPre = k;
            q = RopeRotate(q, 0);                // Q: all heads share the position angle
            k = RopeRotate(k, 0);                // K: same angle, kv-head slices only
        }
        lc.Q = q; lc.K = k; lc.V = v;

        // Causal multi-head attention (GQA: each query head reads the shared
        // key/value head kvHead = head / headsPerKv).
        var attnRaw = new double[h][][];
        var attnUsed = new double[h][][];
        double[][][]? attnMask = null;
        if (training && _cfg.Dropout > 0) attnMask = new double[h][][];
        double scale = 1.0 / Math.Sqrt(dh);

        for (int head = 0; head < h; head++)
        {
            int kvHead = head / headsPerKv;
            int kOff = kvHead * dh;
            var scores = new double[t][];
            for (int i = 0; i < t; i++)
            {
                var row = new double[t];
                for (int j = 0; j <= i; j++)          // causal: only j <= i
                {
                    double sum = 0;
                    for (int c = 0; c < dh; c++)
                        sum += q[i][head * dh + c] * k[j][kOff + c];
                    row[j] = sum * scale;
                }
                for (int j = i + 1; j < t; j++) row[j] = -1e9;  // masked future
                scores[i] = row;
            }
            var rawRows = new double[t][];
            for (int i = 0; i < t; i++) rawRows[i] = Softmax(scores[i]);
            attnRaw[head] = rawRows;

            if (attnMask is not null)
            {
                var maskRows = new double[t][];
                var usedRows = new double[t][];
                double keep = 1.0 - _cfg.Dropout;
                for (int i = 0; i < t; i++)
                {
                    var mrow = new double[t];
                    var urow = new double[t];
                    for (int j = 0; j < t; j++)
                    {
                        mrow[j] = _rng.NextDouble() < _cfg.Dropout ? 0.0 : 1.0 / keep;
                        urow[j] = rawRows[i][j] * mrow[j];
                    }
                    maskRows[i] = mrow;
                    usedRows[i] = urow;
                }
                attnMask[head] = maskRows;
                attnUsed[head] = usedRows;
            }
            else
            {
                attnUsed[head] = rawRows;
            }
        }
        lc.Attn = attnUsed; lc.AttnRaw = attnRaw; lc.AttnMask = attnMask;

        // Weighted sum of values → concat heads → [T][D].
        var concat = new double[t][];
        for (int i = 0; i < t; i++)
        {
            var row = new double[d];
            for (int head = 0; head < h; head++)
            {
                int kOff = (head / headsPerKv) * dh;
                for (int c = 0; c < dh; c++)
                {
                    double sum = 0;
                    for (int j = 0; j < t; j++) sum += attnUsed[head][i][j] * v[j][kOff + c];
                    row[head * dh + c] = sum;
                }
            }
            concat[i] = row;
        }
        lc.AttnConcat = concat;

        var proj = MatMulAdd(concat, b.Wo, b.Bo);
        lc.AttnProj = proj;

        // Residual 1.
        var x2 = new double[t][];
        for (int i = 0; i < t; i++)
        {
            var row = new double[d];
            for (int c = 0; c < d; c++) row[c] = lc.XIn[i][c] + proj[i][c];
            x2[i] = row;
        }
        lc.X2 = x2;

        // ---- sub-layer 2: feed-forward over norm(residual) ----
        double[][] ln2Out;
        if (UsesRms)
        {
            (ln2Out, var inv2) = RmsNormForward(x2, b.Ln2G);
            lc.Rms2Inv = inv2;
        }
        else
        {
            var (o2, hat2, m2, iv2) = LayerNormForward(x2, b.Ln2G, b.Ln2B);
            lc.Ln2Hat = hat2; lc.Mean2 = m2; lc.InvStd2 = iv2;
            ln2Out = o2;
        }
        lc.Ln2Out = ln2Out;

        var fPre = MatMulAdd(ln2Out, b.F1, b.Bf1);   // Gelu: hidden; SwiGlu: gate — [T][F]
        lc.FPre = fPre;
        var fHid = new double[t][];
        double[][]? fMask = null;
        if (UsesSwiGlu)
        {
            var uPre = MatMulAdd(ln2Out, b.F3, b.Bf3);
            lc.UPre = uPre;
            if (training && _cfg.Dropout > 0)
            {
                fMask = new double[t][];
                double keep = 1.0 - _cfg.Dropout;
                for (int i = 0; i < t; i++)
                {
                    var grow = new double[f];
                    var mrow = new double[f];
                    for (int c = 0; c < f; c++)
                    {
                        mrow[c] = _rng.NextDouble() < _cfg.Dropout ? 0.0 : 1.0 / keep;
                        grow[c] = Silu(fPre[i][c]) * uPre[i][c] * mrow[c];
                    }
                    fHid[i] = grow;
                    fMask[i] = mrow;
                }
            }
            else
            {
                for (int i = 0; i < t; i++)
                {
                    var grow = new double[f];
                    for (int c = 0; c < f; c++) grow[c] = Silu(fPre[i][c]) * uPre[i][c];
                    fHid[i] = grow;
                }
            }
        }
        else if (training && _cfg.Dropout > 0)
        {
            fMask = new double[t][];
            double keep = 1.0 - _cfg.Dropout;
            for (int i = 0; i < t; i++)
            {
                var grow = new double[f];
                var mrow = new double[f];
                for (int c = 0; c < f; c++)
                {
                    mrow[c] = _rng.NextDouble() < _cfg.Dropout ? 0.0 : 1.0 / keep;
                    grow[c] = DeepNet.Gelu(fPre[i][c]) * mrow[c];
                }
                fHid[i] = grow;
                fMask[i] = mrow;
            }
        }
        else
        {
            for (int i = 0; i < t; i++)
            {
                var grow = new double[f];
                for (int c = 0; c < f; c++) grow[c] = DeepNet.Gelu(fPre[i][c]);
                fHid[i] = grow;
            }
        }
        lc.FGel = fHid; lc.FMask = fMask;

        var fOut = MatMulAdd(fHid, b.F2, b.Bf2);
        lc.FOut = fOut;

        // Residual 2.
        var xOut = new double[t][];
        for (int i = 0; i < t; i++)
        {
            var row = new double[d];
            for (int c = 0; c < d; c++) row[c] = x2[i][c] + fOut[i][c];
            xOut[i] = row;
        }
        lc.XOut = xOut;
    }

    // Applies RoPE to every position row of a projected tensor: pair
    // (c, c+half) of each head rotates by the position's angle. Returns the
    // rotated copy (the input cache keeps the pre-rotation values). The head
    // count follows the tensor's width — full heads for Q, kv heads for K.
    private double[][] RopeRotate(double[][] x, int kvOffsetHeads)
    {
        int d = _cfg.Dim, t = _cfg.ContextLen;
        int dh = d / _cfg.Heads, half = dh / 2;
        var outY = new double[t][];
        for (int p = 0; p < t; p++)
        {
            var cos = _ropeCos![p];
            var sin = _ropeSin![p];
            var row = new double[x[p].Length];
            for (int c = 0; c < d && c < row.Length; c++) row[c] = x[p][c];
            int heads = x[p].Length / dh;
            for (int head = 0; head < heads; head++)
            {
                int off = head * dh;
                for (int i = 0; i < half; i++)
                {
                    double a = row[off + i], b2 = row[off + half + i];
                    row[off + i] = a * cos[i] - b2 * sin[i];
                    row[off + half + i] = b2 * cos[i] + a * sin[i];
                }
            }
            outY[p] = row;
        }
        return outY;
    }

    // RoPE backward — the rotation is orthogonal, so the input gradient is the
    // same rotation with the NEGATED angle (transpose of the Jacobian). Head
    // count follows the tensor's width (Q gradients are full-width, K
    // gradients are kv-width).
    private double[][] RopeUnrotate(double[][] dx)
    {
        int d = _cfg.Dim, t = _cfg.ContextLen;
        int dh = d / _cfg.Heads, half = dh / 2;
        var outY = new double[t][];
        for (int p = 0; p < t; p++)
        {
            var cos = _ropeCos![p];
            var sin = _ropeSin![p];
            var row = new double[dx[p].Length];
            for (int c = 0; c < d && c < row.Length; c++) row[c] = dx[p][c];
            int heads = dx[p].Length / dh;
            for (int head = 0; head < heads; head++)
            {
                int off = head * dh;
                for (int i = 0; i < half; i++)
                {
                    double a = row[off + i], b2 = row[off + half + i];
                    row[off + i] = a * cos[i] + b2 * sin[i];
                    row[off + half + i] = b2 * cos[i] - a * sin[i];
                }
            }
            outY[p] = row;
        }
        return outY;
    }

    // ------------------------------------------------------------------
    // Backward pass (one window)
    // ------------------------------------------------------------------

    private sealed class GradSet
    {
        /// <summary>Gradient accumulators for the token and positional embedding tables.</summary>
        public double[][] GWte = [], GWpe = [];
        /// <summary>Gradient accumulators for the final LayerNorm's gain and bias.</summary>
        public double[] GLnFG = [], GLnFB = [];
        /// <summary>One gradient set per block, in stack order (loop applications accumulate into their block's slot).</summary>
        public BlockGrads[] Blocks = [];
    }

    private sealed class BlockGrads
    {
        /// <summary>Gradients of the attention sub-layer's LayerNorm gain and bias.</summary>
        public double[] GLn1G = [], GLn1B = [];
        /// <summary>Gradients of the query / key / value / output projection weights, each [Dim][Dim].</summary>
        public double[][] GWq = [], GWk = [], GWv = [], GWo = [];
        /// <summary>Gradients of the query / key / value / output projection biases.</summary>
        public double[] GBq = [], GBk = [], GBv = [], GBo = [];
        /// <summary>Gradients of the feed-forward sub-layer's LayerNorm gain and bias.</summary>
        public double[] GLn2G = [], GLn2B = [];
        /// <summary>Gradients of the FFN projection weights (F3 = SwiGLU's up projection; empty for Gelu).</summary>
        public double[][] GF1 = [], GF2 = [], GF3 = [];
        /// <summary>Gradients of the FFN projection biases (empty when the config drops biases).</summary>
        public double[] GBf1 = [], GBf2 = [], GBf3 = [];
    }

    private GradSet NewGrads()
    {
        int d = _cfg.Dim, t = _cfg.ContextLen, f = d * _cfg.FfnMult;
        int kvDim = KvDim;
        var gs = new GradSet
        {
            GWte = Empty(_wte.Length, d),
            GWpe = Empty(_wpe.Length, d),
            GLnFG = Zeros(_lnFG.Length),
            GLnFB = Zeros(_lnFB.Length),
            Blocks = new BlockGrads[_blocks.Length],
        };
        for (int l = 0; l < _blocks.Length; l++)
        {
            var b = _blocks[l];
            gs.Blocks[l] = new BlockGrads
            {
                GLn1G = Zeros(d), GLn1B = Zeros(b.Ln1B.Length),
                GWq = Empty(d, d), GWk = Empty(kvDim, d), GWv = Empty(kvDim, d), GWo = Empty(d, d),
                GBq = Zeros(b.Bq.Length), GBk = Zeros(b.Bk.Length),
                GBv = Zeros(b.Bv.Length), GBo = Zeros(b.Bo.Length),
                GLn2G = Zeros(d), GLn2B = Zeros(b.Ln2B.Length),
                GF1 = Empty(f, d), GF2 = Empty(d, f), GF3 = Empty(b.F3.Length, d),
                GBf1 = Zeros(b.Bf1.Length), GBf2 = Zeros(b.Bf2.Length), GBf3 = Zeros(b.Bf3.Length),
            };
        }
        return gs;
    }

    private void BackwardWindow(WindowCache cache, int[] targets, double[][] dLogits, GradSet g)
    {
        int d = _cfg.Dim, t = _cfg.ContextLen;

        // Weight-tied head: logits = LnFOut @ Wte^T.
        var dLnF = new double[t][];
        for (int p = 0; p < t; p++)
        {
            var row = new double[d];
            var drow = dLogits[p];
            for (int i = 0; i < _vocab.Count; i++)
            {
                if (drow[i] == 0) continue;
                var emb = _wte[i];
                for (int c = 0; c < d; c++)
                {
                    row[c] += drow[i] * emb[c];
                    g.GWte[i][c] += drow[i] * cache.LnFOut[p][c];
                }
            }
            dLnF[p] = row;
        }

        // Final norm backward (RMS or LayerNorm). RMS backward needs the
        // norm's INPUT — the last block application's output, which the cache
        // holds in Layers[^1].XOut.
        double[][] dFinal;
        if (UsesRms)
            dFinal = RmsNormBackward(dLnF, cache.Layers[^1].XOut, _lnFG, cache.LnFRmsInv, g.GLnFG);
        else
            dFinal = LayerNormBackward(dLnF, cache.LnFHat, _lnFG, cache.LnFInvStd, g.GLnFG, g.GLnFB);

        // Blocks, top-down; the gradient entering one application is the
        // previous application's output grad. cache.Layers holds one entry
        // per APPLICATION (stack × loop); application l used block
        // (l % blockCount), and every application's gradients accumulate
        // into that block's shared slot — weight-tied depth, exactly.
        var dUp = dFinal;
        for (int l = cache.Layers.Count - 1; l >= 0; l--)
            dUp = BackwardBlock(_blocks[l % _blocks.Length], cache.Layers[l], dUp, g.Blocks[l % _blocks.Length], g);

        // Embedding gradients: X0[p] = Wte[tok] (+ Wpe[p] when positions are learned).
        for (int p = 0; p < t; p++)
        {
            int tok = cache.Tokens[p];
            var dRow = dUp[p];
            if (UsesRope)
            {
                for (int c = 0; c < d; c++) g.GWte[tok][c] += dRow[c];
            }
            else
            {
                for (int c = 0; c < d; c++)
                {
                    g.GWte[tok][c] += dRow[c];
                    g.GWpe[p][c] += dRow[c];
                }
            }
        }
    }

    private double[][] BackwardBlock(BlockParams b, LayerCache lc, double[][] dOut, BlockGrads gb, GradSet g)
    {
        int d = _cfg.Dim, t = _cfg.ContextLen, h = _cfg.Heads, dh = d / h, f = d * _cfg.FfnMult;
        int kvH = _cfg.EffectiveKvHeads, kvDim = kvH * dh, headsPerKv = h / kvH;

        // Residual 2: XOut = X2 + FOut.
        var dX2 = new double[t][];
        var dFOut = new double[t][];
        for (int i = 0; i < t; i++)
        {
            var r1 = new double[d];
            var r2 = new double[d];
            for (int c = 0; c < d; c++) { r1[c] = dOut[i][c]; r2[c] = dOut[i][c]; }
            dX2[i] = r1; dFOut[i] = r2;
        }

        // FFN backward: FOut = Hid @ F2^T (+ bias).
        var dHid = new double[t][];
        for (int i = 0; i < t; i++)
        {
            var row = new double[f];
            for (int r = 0; r < f; r++)
            {
                double sum = 0;
                for (int c = 0; c < d; c++)
                {
                    sum += dFOut[i][c] * b.F2[c][r];
                    gb.GF2[c][r] += dFOut[i][c] * lc.FGel[i][r];
                }
                row[r] = sum;
            }
            dHid[i] = row;
        }
        if (b.Bf2.Length > 0)
            for (int i = 0; i < t; i++)
                for (int c = 0; c < d; c++)
                    gb.GBf2[c] += dFOut[i][c];

        if (UsesSwiGlu)
        {
            // SwiGlu backward: Hid = silu(Gate) ⊙ Up — the dropout mask (kept
            // on the product) applies first, then the two branch gradients:
            // dUp = dHid ⊙ silu(Gate);  dGate = dHid ⊙ Up ⊙ silu'(Gate).
            var dUp = new double[t][];
            var dGate = dHid;   // dHid's buffer becomes dGate in place
            for (int i = 0; i < t; i++)
            {
                var up = lc.UPre[i];
                var gate = lc.FPre[i];
                if (lc.FMask is not null)
                    for (int r = 0; r < f; r++) dHid[i][r] *= lc.FMask[i][r];
                var dUpRow = new double[f];
                for (int r = 0; r < f; r++)
                {
                    double sg = Silu(gate[r]);
                    dUpRow[r] = dHid[i][r] * sg;
                    dHid[i][r] = dHid[i][r] * up[r] * SiluGrad(gate[r]);
                }
                dUp[i] = dUpRow;
            }

            // F3 (up) backward: UpPre = Ln2Out @ F3^T.
            var dLn2FromUp = new double[t][];
            for (int i = 0; i < t; i++)
            {
                var row = new double[d];
                for (int c = 0; c < d; c++)
                {
                    double sum = 0;
                    for (int r = 0; r < f; r++)
                    {
                        sum += dUp[i][r] * b.F3[r][c];
                        gb.GF3[r][c] += dUp[i][r] * lc.Ln2Out[i][c];
                    }
                    row[c] = sum;
                }
                dLn2FromUp[i] = row;
            }
            if (b.Bf3.Length > 0)
                for (int i = 0; i < t; i++)
                    for (int r = 0; r < f; r++)
                        gb.GBf3[r] += dUp[i][r];

            // F1 (gate) backward: GatePre = Ln2Out @ F1^T — accumulate into the
            // same dLn2 (both branches read the same normed input).
            for (int i = 0; i < t; i++)
                for (int c = 0; c < d; c++)
                {
                    double sum = 0;
                    for (int r = 0; r < f; r++)
                    {
                        sum += dGate[i][r] * b.F1[r][c];
                        gb.GF1[r][c] += dGate[i][r] * lc.Ln2Out[i][c];
                    }
                    dLn2FromUp[i][c] += sum;
                }
            if (b.Bf1.Length > 0)
                for (int i = 0; i < t; i++)
                    for (int r = 0; r < f; r++)
                        gb.GBf1[r] += dGate[i][r];

            var dX2FromLn2 = Norm2Backward(b, lc, dLn2FromUp, gb);
            for (int i = 0; i < t; i++)
                for (int c = 0; c < d; c++)
                    dX2[i][c] += dX2FromLn2[i][c];
        }
        else
        {
            // Gelu backward: dropout mask, then the tanh-GELU derivative.
            for (int i = 0; i < t; i++)
                for (int r = 0; r < f; r++)
                {
                    if (lc.FMask is not null) dHid[i][r] *= lc.FMask[i][r];
                    dHid[i][r] *= GeluGrad(lc.FPre[i][r]);
                }

            // F1 backward: FPre = Ln2Out @ F1^T.
            var dLn2 = new double[t][];
            for (int i = 0; i < t; i++)
            {
                var row = new double[d];
                for (int c = 0; c < d; c++)
                {
                    double sum = 0;
                    for (int r = 0; r < f; r++)
                    {
                        sum += dHid[i][r] * b.F1[r][c];
                        gb.GF1[r][c] += dHid[i][r] * lc.Ln2Out[i][c];
                    }
                    row[c] = sum;
                }
                dLn2[i] = row;
            }
            if (b.Bf1.Length > 0)
                for (int i = 0; i < t; i++)
                    for (int r = 0; r < f; r++)
                        gb.GBf1[r] += dHid[i][r];

            var dX2FromLn2 = Norm2Backward(b, lc, dLn2, gb);
            for (int i = 0; i < t; i++)
                for (int c = 0; c < d; c++)
                    dX2[i][c] += dX2FromLn2[i][c];
        }

        // Residual 1: X2 = XIn + AttnProj.
        var dXIn = dX2;              // gradient into the block input (plus attention path below)
        var dProj = dX2;             // gradient into Wo output — same array, adds are separable

        // Wo backward: AttnProj = Concat @ Wo^T (+ bias).
        var dConcat = new double[t][];
        for (int i = 0; i < t; i++)
        {
            var row = new double[d];
            for (int c = 0; c < d; c++)
            {
                double sum = 0;
                for (int r = 0; r < d; r++)
                {
                    sum += dProj[i][r] * b.Wo[r][c];
                    gb.GWo[r][c] += dProj[i][r] * lc.AttnConcat[i][c];
                }
                row[c] = sum;
            }
            dConcat[i] = row;
        }
        if (b.Bo.Length > 0)
            for (int i = 0; i < t; i++)
                for (int c = 0; c < d; c++)
                    gb.GBo[c] += dProj[i][c];

        // Attention backward, per head (GQA: dK/dV accumulate into the SHARED
        // kv-head slice from every query head that reads it).
        var dQ = new double[t][];
        var dK = new double[t][];
        var dV = new double[t][];
        for (int i = 0; i < t; i++) { dQ[i] = new double[d]; dK[i] = new double[kvDim]; dV[i] = new double[kvDim]; }

        for (int head = 0; head < h; head++)
        {
            int kOff = (head / headsPerKv) * dh;
            var probsUsed = lc.Attn[head];   // what the forward weighted V with
            var probsRaw = lc.AttnRaw[head]; // what softmax actually produced
            var mask = lc.AttnMask?[head];
            var dOh = new double[t][];   // gradient into this head's output slice
            for (int i = 0; i < t; i++)
            {
                var row = new double[dh];
                for (int c = 0; c < dh; c++) row[c] = dConcat[i][head * dh + c];
                dOh[i] = row;
            }

            // dVh = Aused^T dOh ; dAh = dOh Vh^T
            var dAh = new double[t][];
            for (int i = 0; i < t; i++) dAh[i] = new double[t];

            for (int i = 0; i < t; i++)
                for (int j = 0; j < t; j++)
                    for (int c = 0; c < dh; c++)
                        dAh[i][j] += dOh[j][c] * lc.V[j][kOff + c];

            for (int j = 0; j < t; j++)
                for (int c = 0; c < dh; c++)
                {
                    double s = 0;
                    for (int i = 0; i < t; i++) s += probsUsed[i][j] * dOh[i][c];
                    dV[j][kOff + c] += s;
                }

            // Backward through attention dropout (identity scaled by the mask),
            // THEN through softmax: dS = Araw ⊙ (dAraw − rowsum(dAraw ⊙ Araw)).
            if (mask is not null)
                for (int i = 0; i < t; i++)
                    for (int j = 0; j < t; j++)
                        dAh[i][j] *= mask[i][j];

            for (int i = 0; i < t; i++)
            {
                double dot = 0;
                for (int j = 0; j < t; j++) dot += dAh[i][j] * probsRaw[i][j];
                for (int j = 0; j < t; j++)
                    dAh[i][j] = probsRaw[i][j] * (dAh[i][j] - dot);
            }

            // dQh = dS Kh / sqrt(dh); dKh = dS^T Qh / sqrt(dh) — dKh lands in
            // this head's SHARED kv slice.
            double scale = 1.0 / Math.Sqrt(dh);
            for (int i = 0; i < t; i++)
                for (int j = 0; j < t; j++)
                {
                    double s = dAh[i][j] * scale;
                    if (s == 0) continue;
                    for (int c = 0; c < dh; c++)
                    {
                        dQ[i][head * dh + c] += s * lc.K[j][kOff + c];
                        dK[j][kOff + c] += s * lc.Q[i][head * dh + c];
                    }
                }
        }

        // RoPE backward: unrotate the Q/K gradients back to projection space
        // (the rotation is orthogonal — the transpose is the negated angle).
        var dQProj = UsesRope ? RopeUnrotate(dQ) : dQ;
        var dKProj = UsesRope ? RopeUnrotate(dK) : dK;

        // QKV projection backward: Q = Ln1Out @ Wq^T (+ bias); K/V read the
        // GQA-shaped [KvDim][Dim] weights.
        var dLn1 = new double[t][];
        for (int i = 0; i < t; i++)
        {
            var row = new double[d];
            var dq = dQProj[i];
            var dk = dKProj[i];
            var dv = dV[i];
            for (int c = 0; c < d; c++)
            {
                double sum = 0;
                for (int r = 0; r < d; r++)
                {
                    double gq = dq[r];
                    if (gq != 0) { sum += gq * b.Wq[r][c]; gb.GWq[r][c] += gq * lc.Ln1Out[i][c]; }
                }
                for (int r = 0; r < kvDim; r++)
                {
                    double gk = dk[r], gv = dv[r];
                    if (gk != 0) { sum += gk * b.Wk[r][c]; gb.GWk[r][c] += gk * lc.Ln1Out[i][c]; }
                    if (gv != 0) { sum += gv * b.Wv[r][c]; gb.GWv[r][c] += gv * lc.Ln1Out[i][c]; }
                }
                row[c] = sum;
            }
            dLn1[i] = row;
        }
        if (b.Bq.Length > 0 || b.Bk.Length > 0)
            for (int i = 0; i < t; i++)
            {
                for (int c = 0; c < d; c++) gb.GBq[c] += dQProj[i][c];
                for (int c = 0; c < kvDim; c++)
                {
                    gb.GBk[c] += dKProj[i][c];
                    gb.GBv[c] += dV[i][c];
                }
            }

        // Norm 1 backward adds into the block-input gradient.
        var dXInFromLn = Norm1Backward(b, lc, dLn1, gb);
        for (int i = 0; i < t; i++)
            for (int c = 0; c < d; c++)
                dXIn[i][c] += dXInFromLn[i][c];

        return dXIn;
    }

    // Norm-2 backward through the block's configured norm kind (RMS reads the
    // residual X2 out of the cache; LayerNorm uses its hat/invStd caches).
    private double[][] Norm2Backward(BlockParams b, LayerCache lc, double[][] dy, BlockGrads gb)
    {
        if (UsesRms)
            return RmsNormBackward(dy, lc.X2, b.Ln2G, lc.Rms2Inv, gb.GLn2G);
        return LayerNormBackward(dy, lc.Ln2Hat, b.Ln2G, lc.InvStd2, gb.GLn2G, gb.GLn2B);
    }

    // Norm-1 backward through the block's configured norm kind.
    private double[][] Norm1Backward(BlockParams b, LayerCache lc, double[][] dy, BlockGrads gb)
    {
        if (UsesRms)
            return RmsNormBackward(dy, lc.XIn, b.Ln1G, lc.Rms1Inv, gb.GLn1G);
        return LayerNormBackward(dy, lc.Ln1Hat, b.Ln1G, lc.InvStd1, gb.GLn1G, gb.GLn1B);
    }


    // Adam step on every tensor: divide accumulated grads by batch size,
    // clip the global norm, then let the optimizer do its thing.
    private void ApplyGrads(GradSet g, int batch, double lr)
    {
        double inv = 1.0 / batch;

        void Scale(double[][] m) { for (int r = 0; r < m.Length; r++) for (int c = 0; c < m[r].Length; c++) m[r][c] *= inv; }
        void ScaleV(double[] v) { for (int i = 0; i < v.Length; i++) v[i] *= inv; }

        Scale(g.GWte); Scale(g.GWpe); ScaleV(g.GLnFG); ScaleV(g.GLnFB);
        foreach (var gb in g.Blocks)
        {
            Scale(gb.GWq); Scale(gb.GWk); Scale(gb.GWv); Scale(gb.GWo);
            Scale(gb.GF1); Scale(gb.GF2); Scale(gb.GF3);
            ScaleV(gb.GLn1G); ScaleV(gb.GLn1B); ScaleV(gb.GBq); ScaleV(gb.GBk);
            ScaleV(gb.GBv); ScaleV(gb.GBo); ScaleV(gb.GLn2G); ScaleV(gb.GLn2B);
            ScaleV(gb.GBf1); ScaleV(gb.GBf2); ScaleV(gb.GBf3);
        }

        // Global gradient clipping.
        double sq = 0;
        void Accum(double[][] m) { foreach (var row in m) foreach (var x in row) sq += x * x; }
        void AccumV(double[] v) { foreach (var x in v) sq += x * x; }
        Accum(g.GWte); Accum(g.GWpe); AccumV(g.GLnFG); AccumV(g.GLnFB);
        foreach (var gb in g.Blocks)
        {
            Accum(gb.GWq); Accum(gb.GWk); Accum(gb.GWv); Accum(gb.GWo);
            Accum(gb.GF1); Accum(gb.GF2); Accum(gb.GF3);
            AccumV(gb.GLn1G); AccumV(gb.GLn1B); AccumV(gb.GBq); AccumV(gb.GBk);
            AccumV(gb.GBv); AccumV(gb.GBo); AccumV(gb.GLn2G); AccumV(gb.GLn2B);
            AccumV(gb.GBf1); AccumV(gb.GBf2); AccumV(gb.GBf3);
        }
        double norm = Math.Sqrt(sq);
        double clip = _cfg.GradClip;
        if (norm > clip && norm > 0)
        {
            double s = clip / norm;
            void Mul(double[][] m) { for (int r = 0; r < m.Length; r++) for (int c = 0; c < m[r].Length; c++) m[r][c] *= s; }
            void MulV(double[] v) { for (int i = 0; i < v.Length; i++) v[i] *= s; }
            Mul(g.GWte); Mul(g.GWpe); MulV(g.GLnFG); MulV(g.GLnFB);
            foreach (var gb in g.Blocks)
            {
                Mul(gb.GWq); Mul(gb.GWk); Mul(gb.GWv); Mul(gb.GWo);
                Mul(gb.GF1); Mul(gb.GF2); Mul(gb.GF3);
                MulV(gb.GLn1G); MulV(gb.GLn1B); MulV(gb.GBq); MulV(gb.GBk);
                MulV(gb.GBv); MulV(gb.GBo); MulV(gb.GLn2G); MulV(gb.GLn2B);
                MulV(gb.GBf1); MulV(gb.GBf2); MulV(gb.GBf3);
            }
        }

        _adam.Step("wte", _wte, g.GWte, lr);
        // AdamW: decoupled decay on weight MATRICES only — never embeddings,
        // norms or biases (embeddings are tied to the output head; decaying
        // them would fight the head gradients). Empty tensors (dropped biases,
        // absent position table) skip the step inside the optimizer.
        double wd = _cfg.WeightDecay;
        if (!UsesRope) _adam.Step("wpe", _wpe, g.GWpe, lr);
        _adam.StepVec("lnf.g", _lnFG, g.GLnFG, lr);
        _adam.StepVec("lnf.b", _lnFB, g.GLnFB, lr);
        for (int l = 0; l < _blocks.Length; l++)
        {
            var b = _blocks[l];
            var gb = g.Blocks[l];
            string p = $"l{l}.";
            _adam.StepVec(p + "ln1.g", b.Ln1G, gb.GLn1G, lr);
            _adam.StepVec(p + "ln1.b", b.Ln1B, gb.GLn1B, lr);
            _adam.Step(p + "wq", b.Wq, gb.GWq, lr, wd);
            _adam.StepVec(p + "bq", b.Bq, gb.GBq, lr);
            _adam.Step(p + "wk", b.Wk, gb.GWk, lr, wd);
            _adam.StepVec(p + "bk", b.Bk, gb.GBk, lr);
            _adam.Step(p + "wv", b.Wv, gb.GWv, lr, wd);
            _adam.StepVec(p + "bv", b.Bv, gb.GBv, lr);
            _adam.Step(p + "wo", b.Wo, gb.GWo, lr, wd);
            _adam.StepVec(p + "bo", b.Bo, gb.GBo, lr);
            _adam.StepVec(p + "ln2.g", b.Ln2G, gb.GLn2G, lr);
            _adam.StepVec(p + "ln2.b", b.Ln2B, gb.GLn2B, lr);
            _adam.Step(p + "f1", b.F1, gb.GF1, lr, wd);
            _adam.StepVec(p + "bf1", b.Bf1, gb.GBf1, lr);
            _adam.Step(p + "f2", b.F2, gb.GF2, lr, wd);
            _adam.StepVec(p + "bf2", b.Bf2, gb.GBf2, lr);
            _adam.Step(p + "f3", b.F3, gb.GF3, lr, wd);
            _adam.StepVec(p + "bf3", b.Bf3, gb.GBf3, lr);
        }
    }

    // ------------------------------------------------------------------
    // Small numeric helpers
    // ------------------------------------------------------------------

    private static double[] Softmax(double[] x)
    {
        double max = x.Length > 0 ? x.Max() : 0;
        double sum = 0;
        var outP = new double[x.Length];
        for (int i = 0; i < x.Length; i++) { outP[i] = Math.Exp(x[i] - max); sum += outP[i]; }
        if (sum <= 0) sum = 1;
        for (int i = 0; i < x.Length; i++) outP[i] /= sum;
        return outP;
    }

    private static (double[][] Out, double[][] Hat, double[] Mean, double[] InvStd) LayerNormForward(
        double[][] x, double[] g, double[] bta)
    {
        int t = x.Length, d = x[0].Length;
        var outY = new double[t][];
        var hat = new double[t][];
        var mean = new double[t];
        var invStd = new double[t];
        for (int i = 0; i < t; i++)
        {
            double m = 0;
            for (int c = 0; c < d; c++) m += x[i][c];
            m /= d;
            double var = 0;
            for (int c = 0; c < d; c++) var += (x[i][c] - m) * (x[i][c] - m);
            var /= d;
            double inv = 1.0 / Math.Sqrt(var + 1e-5);
            mean[i] = m; invStd[i] = inv;
            var yrow = new double[d];
            var hrow = new double[d];
            for (int c = 0; c < d; c++)
            {
                hrow[c] = (x[i][c] - m) * inv;
                yrow[c] = hrow[c] * g[c] + bta[c];
            }
            hat[i] = hrow; outY[i] = yrow;
        }
        return (outY, hat, mean, invStd);
    }

    // LayerNorm backward: accumulates dG/dB and returns the input gradient.
    private static double[][] LayerNormBackward(double[][] dy, double[][] hat, double[] g,
        double[] invStd, double[] dG, double[] dB)
    {
        int t = dy.Length, d = dy[0].Length;
        var dx = new double[t][];
        for (int i = 0; i < t; i++)
        {
            double meanDxhat = 0, meanDxhatHat = 0;
            var dxhat = new double[d];
            for (int c = 0; c < d; c++)
            {
                dxhat[c] = dy[i][c] * g[c];
                dG[c] += dy[i][c] * hat[i][c];
                dB[c] += dy[i][c];
                meanDxhat += dxhat[c];
                meanDxhatHat += dxhat[c] * hat[i][c];
            }
            meanDxhat /= d;
            meanDxhatHat /= d;
            var row = new double[d];
            for (int c = 0; c < d; c++)
                row[c] = invStd[i] * (dxhat[c] - meanDxhat - hat[i][c] * meanDxhatHat);
            dx[i] = row;
        }
        return dx;
    }

    // RMSNorm forward (llama.cpp / Llama convention): y = x / rms(x) ⊙ g with
    // rms(x) = sqrt(mean(x²) + eps) — no mean centering, no bias. Returns the
    // output and the per-row 1/rms (the backward pass needs both, plus x which
    // the cache already holds).
    private static (double[][] Out, double[] InvRms) RmsNormForward(double[][] x, double[] g)
    {
        int t = x.Length, d = x[0].Length;
        var outY = new double[t][];
        var inv = new double[t];
        for (int i = 0; i < t; i++)
        {
            double sq = 0;
            for (int c = 0; c < d; c++) sq += x[i][c] * x[i][c];
            double invRms = 1.0 / Math.Sqrt(sq / d + 1e-5);
            inv[i] = invRms;
            var yrow = new double[d];
            for (int c = 0; c < d; c++) yrow[c] = x[i][c] * invRms * g[c];
            outY[i] = yrow;
        }
        return (outY, inv);
    }

    // RMSNorm backward: with xhat = x·invRms, dxhat = dy⊙g —
    // dG += dy⊙xhat, dx = invRms · (dxhat − xhat · mean(dxhat⊙xhat)).
    private static double[][] RmsNormBackward(double[][] dy, double[][] x, double[] g,
        double[] invRms, double[] dG)
    {
        int t = dy.Length, d = dy[0].Length;
        var dx = new double[t][];
        for (int i = 0; i < t; i++)
        {
            double dot = 0;
            var drow = new double[d];
            for (int c = 0; c < d; c++)
            {
                double xhat = x[i][c] * invRms[i];
                double dxhat = dy[i][c] * g[c];
                dG[c] += dy[i][c] * xhat;
                dot += dxhat * xhat;
                drow[c] = dxhat;   // reuse as dxhat until the dot is known
            }
            dot /= d;
            for (int c = 0; c < d; c++)
                drow[c] = invRms[i] * (drow[c] - x[i][c] * invRms[i] * dot);
            dx[i] = drow;
        }
        return dx;
    }

    private static double Silu(double x)
    {
        return x / (1.0 + Math.Exp(-x));
    }

    private static double SiluGrad(double x)
    {
        double s = 1.0 / (1.0 + Math.Exp(-x));
        return s * (1.0 + x * (1.0 - s));
    }

    private static double[][] MatMulAdd(double[][] a, double[][] w, double[]? bias)
    {
        // out[i][r] = bias[r] + sum_c a[i][c] * w[r][c]  (bias empty/null → none)
        int t = a.Length, outDim = w.Length, inDim = a[0].Length;
        bool hasBias = bias is { Length: > 0 };
        var outM = new double[t][];
        for (int i = 0; i < t; i++)
        {
            var row = new double[outDim];
            var arow = a[i];
            for (int r = 0; r < outDim; r++)
            {
                double sum = hasBias ? bias![r] : 0.0;
                var wrow = w[r];
                for (int c = 0; c < inDim; c++) sum += arow[c] * wrow[c];
                row[r] = sum;
            }
            outM[i] = row;
        }
        return outM;
    }

    private static double GeluGrad(double x)
    {
        const double c = 0.7978845608028654;
        double inner = c * (x + 0.044715 * x * x * x);
        double tanh = Math.Tanh(inner);
        double dt = (1 - tanh * tanh) * c * (1 + 3 * 0.044715 * x * x);
        return 0.5 * (1 + tanh) + 0.5 * x * dt;
    }

    // ------------------------------------------------------------------
    // Inference
    // ------------------------------------------------------------------

    /// <summary>
    /// Next-token predictions after the given context, best first — the
    /// neural half of the mind's next-token prediction. Untrained models
    /// return an empty list (the n-gram model still has an answer).
    /// </summary>
    public IReadOnlyList<TokenPrediction> PredictNext(string context, int count = 5)
    {
        if (count < 1) count = 1;
        lock (_gate)
        {
            if (_epochsTrained == 0) return [];

            var tokens = EncodeContext(context);
            var window = PadTokens(tokens);
            // The next-token logits live at the LAST CONTENT position (the
            // window is left-aligned; positions beyond the prompt hold <pad>
            // and are hidden by causal attention) — the same position
            // llama.cpp reads after a prompt of n tokens.
            var cache = ForwardWindow(window, training: false);
            var last = Math.Min(tokens.Length, t) - 1;
            var probs = Softmax(_byteBias is null
                ? cache.Logits[last]
                : BiasedLogits(cache.Logits[last]));

            var candidates = new List<TokenPrediction>();
            for (int i = SpecialCount; i < _vocab.Count; i++)
                if (probs[i] > 1e-9)
                    candidates.Add(new TokenPrediction(TokenText(i), probs[i]));

            var top = candidates.OrderByDescending(p => p.Probability).Take(count).ToList();
            double raw = top.Sum(p => p.Probability);
            if (raw > 0)
                top = top.Select(p => new TokenPrediction(p.Token, p.Probability / raw)).ToList();
            return top;
        }
    }

    /// <summary>
    /// Token-id-level twin of <see cref="PredictNext"/>: predictions after an
    /// ALREADY-ENCODED context, best first. Exists because the runtime chat
    /// prompt is token-structured — turn cues and dialogue markers
    /// (<c>&lt;think&gt;</c>) are vocabulary ids no text encoding can
    /// produce — so callers building llama.cpp-shaped prompts need the id
    /// path, and tests need to probe the trained arcs directly.
    /// Untrained models return an empty list.
    /// </summary>
    public IReadOnlyList<TokenPrediction> PredictNextIds(IReadOnlyList<int> ids, int count = 5,
        bool includeSpecials = false)
    {
        if (count < 1) count = 1;
        lock (_gate)
        {
            if (_epochsTrained == 0 || ids is null || ids.Count == 0) return [];

            var window = PadTokens([.. ids]);
            var cache = ForwardWindow(window, training: false);
            var last = Math.Min(ids.Count, t) - 1;
            var probs = Softmax(_byteBias is null
                ? cache.Logits[last]
                : BiasedLogits(cache.Logits[last]));

            // By default the specials (<eos>, <think>, </think>) are excluded
            // from the ranking — the natural view for text generation. The
            // think-protocol lives EXACTLY on those tokens, so callers that
            // reason about the close decision pass includeSpecials: true;
            // llama.cpp never filters them when serving.
            int first = includeSpecials ? 0 : SpecialCount;
            var candidates = new List<TokenPrediction>();
            for (int i = first; i < _vocab.Count; i++)
                if (probs[i] > 1e-9)
                    candidates.Add(new TokenPrediction(TokenText(i), probs[i], i));

            var top = candidates.OrderByDescending(p => p.Probability).Take(count).ToList();
            double raw = top.Sum(p => p.Probability);
            if (raw > 0)
                top = top.Select(p => new TokenPrediction(p.Token, p.Probability / raw, p.TokenId)).ToList();
            return top;
        }
    }

    // True when the token run holds a <think> whose </think> never came —
    // the "thinking is open" state in which generation must not stop (the
    // same rule llama-server applies when a chat template forces the tag
    // open). Word mode only; other modes never contain the markers.
    private bool ContainsOpenThink(List<int> ids)
    {
        if (!HasThinkTokens) return false;
        bool open = false;
        foreach (var id in ids)
        {
            if (id == ThinkTokenId) open = true;
            else if (id == ThinkEndTokenId) open = false;
        }
        return open;
    }

    /// <summary>
    /// Mean per-token log-probability of a text under the model — the neural
    /// fluency score (same convention as <see cref="NextTokenModel.Score"/>:
    /// 0 means "no opinion", closer to 0 from below means more natural).
    /// </summary>
    public double Score(string text)
    {
        lock (_gate)
        {
            if (_epochsTrained == 0) return 0;
            var encoded = EncodeText(text ?? "");
            if (encoded.Length == 0) return 0;

            // Stream framing (no <bos>: prompts run without one —
            // add_bos_token=false): the scored text plus its closing <eos>.
            var ids = new List<int>(encoded) { EosId };

            double sum = 0;
            int n = 0;
            // pos = 0 is the text's first token — no left context exists to
            // predict it from (prompts run without <bos>), so scoring starts
            // at the second token, exactly like Evaluate's pair loop.
            for (int pos = 1; pos < ids.Count; pos++)
            {
                int start = Math.Max(0, pos - _cfg.ContextLen);
                var window = ids.GetRange(start, pos - start);
                var cache = ForwardWindow(PadTokens([.. window]), training: false);
                // left-aligned window: the prediction lives at the last content position
                var probs = Softmax(cache.Logits[window.Count - 1]);
                sum += Math.Log(Math.Max(probs[ids[pos]], 1e-12));
                n++;
            }
            return n == 0 ? 0 : sum / n;
        }
    }

    /// <summary>
    /// Free-running generation: continues the prompt token by token
    /// (temperature sampling) until <paramref name="maxTokens"/> or the end
    /// of a sentence. This is the model speaking in its own learned voice.
    /// </summary>
    public string Generate(string prompt, int maxTokens = 12, double temperature = 0.8)
    {
        lock (_gate)
        {
            if (_epochsTrained == 0) return "";
            var ids = EncodeContext(prompt).ToList();
            var produced = new List<int>();

            for (int step = 0; step < Math.Max(1, maxTokens); step++)
            {
                var window = ids.Count > _cfg.ContextLen ? ids.TakeLast(_cfg.ContextLen).ToArray() : [.. ids];
                var cache = ForwardWindow(PadTokens([.. window]), training: false);
                // left-aligned: next-token logits sit at the last content position
                var read = window.Length - 1;
                var logits = _byteBias is null ? cache.Logits[read] : BiasedLogits(cache.Logits[read]);

                // Temperature sampling over the real word tokens PLUS the
                // end token — the stop behavior llama.cpp has (EOS is part
                // of the distribution the model was trained to predict at
                // sentence ends), so a finished sentence can end itself
                // instead of always running to maxTokens. Pad/unk/bos and
                // the think markers stay excluded (a thought marker in
                // free-running text is ObserveDialogue's business).
                int firstContent = Math.Max(EosId + 1, SpecialCount);
                double max = double.NegativeInfinity;
                for (int i = EosId; i < _vocab.Count; i++)
                {
                    if (i != EosId && i < firstContent) continue;
                    max = Math.Max(max, logits[i]);
                }
                var probs = new double[_vocab.Count];
                double sum = 0;
                for (int i = EosId; i < _vocab.Count; i++)
                {
                    if (i != EosId && i < firstContent) continue;
                    probs[i] = Math.Exp((logits[i] - max) / Math.Max(0.05, temperature));
                    sum += probs[i];
                }
                // Thinking guard: while a <think> is open (opened in the
                // prompt tail or by generation, not yet closed), EOS stays
                // out of the pool — the same rule llama-server applies when
                // a template forces the thinking tag open, so the thought
                // can't silently truncate before </think>.
                bool thinkingOpen = ContainsOpenThink(ids);
                if (thinkingOpen)
                {
                    sum -= probs[EosId];
                    probs[EosId] = 0;
                }
                // No-triple guard: never let a token land three times in a
                // row — the one degenerate loop a tiny word-level model
                // falls into ("what you is what you is …"). Doubles stay
                // legal ("very very"); triples get re-sampled away.
                if (ids.Count >= 2 && ids[^1] == ids[^2])
                {
                    sum -= probs[ids[^1]];
                    probs[ids[^1]] = 0;
                }
                double r = _rng.NextDouble() * sum;
                int chosen = EosId;
                double acc = 0;
                for (int i = EosId; i < _vocab.Count; i++)
                {
                    acc += probs[i];
                    if (r <= acc) { chosen = i; break; }
                }
                if (chosen == EosId) break;
                produced.Add(chosen);
                ids.Add(chosen);
            }
            if (_cfg.Tokenizer == ModelTokenizer.ByteLevel)
                return _bpe.Decode(produced); // pieces are bytes: join them, not with spaces
            return string.Join(" ", produced.Select(id => id < _vocab.Count ? _vocab[id] : UnkTok));
        }
    }

    /// <summary>
    /// Scores lines WITHOUT touching the weights or the observation buffer —
    /// the validation half of a train/validation split. Each line is framed
    /// like a training-stream item (<c>&lt;bos&gt;</c> opens, tokens,
    /// <c>&lt;eos&gt;</c> closes) and scored with sliding left-aligned
    /// windows: every ADJACENT next-token pair is scored exactly once, with
    /// the longest context the window allows (causal attention makes shorter
    /// windows' predictions for the same pair identical). Returns the mean
    /// cross-entropy in nats/token and the number of scored pairs — directly
    /// comparable to <see cref="EvaluateDetailed"/>, whose
    /// <see cref="EvaluationResult"/> also separates <c>&lt;unk&gt;</c>
    /// targets (unseen words the model cannot name) from the honest
    /// known-token loss. Returns (NaN, 0) when untrained or nothing was
    /// scoreable. (Semantics note: this used to re-score every pair once per
    //  containing window, weighting short contexts heavily; one pass per
    /// pair is the standard language-model evaluation.)
    /// </summary>
    public (double Loss, int Tokens) Evaluate(IEnumerable<string> lines)
    {
        var r = EvaluateDetailed(lines);
        return (r.Loss, r.Tokens);
    }

    /// <summary>
    /// The detailed form of <see cref="Evaluate"/>: the headline loss (all
    /// targets, with <c>&lt;unk&gt;</c> clamped at 27.63 nats like training
    /// sees it), the loss over KNOWN targets only, the <c>&lt;unk&gt;</c>
    /// target count and the uniform baseline <c>ln(vocabulary)</c> over the
    /// same pairs — the four numbers that make a tiny word-level model's
    /// validation report honest. The old single number could look terrible
    /// (8.2 nats against a 6.3-nat uniform floor) purely because 23% of the
    /// held-out words had never been observed; the coverage split shows
    /// whether the model is actually bad or merely seeing new words.
    /// </summary>
    public EvaluationResult EvaluateDetailed(IEnumerable<string> lines)
    {
        lock (_gate)
        {
            if (lines is null || _epochsTrained == 0)
                return new EvaluationResult(double.NaN, double.NaN, 0, 0, double.NaN, _vocab.Count);
            double nllSum = 0, knownSum = 0;
            int positions = 0, unkTargets = 0;
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var (sum, kSum, count, unk) = ScoreSequence(FrameSequence(line));
                nllSum += sum;
                knownSum += kSum;
                positions += count;
                unkTargets += unk;
            }
            return new EvaluationResult(
                positions > 0 ? nllSum / positions : double.NaN,
                positions > unkTargets ? knownSum / (positions - unkTargets) : double.NaN,
                positions, unkTargets,
                positions > 0 ? Math.Log(_vocab.Count) : double.NaN,
                _vocab.Count);
        }
    }

    // Sliding-window scoring of one <bos>/<eos>-framed sequence: forward-only,
    // every adjacent pair EXACTLY ONCE, with the pair's longest available
    // left context (≤ ContextLen) — the layout training's left-aligned
    // windows produce. Returns the summed clamped cross-entropy, the same
    // sum over KNOWN targets only, the pair count and the <unk> target count.
    private (double Sum, double KnownSum, int Count, int Unk) ScoreSequence(int[] seq)
    {
        double sum = 0, knownSum = 0;
        int count = 0, unk = 0;
        int len = seq.Length;
        for (int m = 0; m + 1 < len; m++)
        {
            // Pair (seq[m] → seq[m+1]): window content seq[st..m+1) with
            // st = max(0, m-ctx+1), left-aligned at position 0; the prediction
            // lives at the window's LAST content position — exactly where a
            // full-length training window carries it.
            int st = Math.Max(0, m - _cfg.ContextLen + 1);
            int winLen = m + 1 - st;
            var x = new int[_cfg.ContextLen];
            for (int j = 0; j < winLen; j++) x[j] = seq[st + j];
            var cache = ForwardWindow(x, training: false);
            int y = seq[m + 1];
            double loss = -Math.Log(Math.Max(cache.Probs[winLen - 1][y], 1e-12));
            sum += loss;
            count++;
            if (y == UnkId) unk++;
            else knownSum += loss;
        }
        return (sum, knownSum, count, unk);
    }

    // ------------------------------------------------------------------
    // Weight snapshots — restore-best for validation early stopping
    // ------------------------------------------------------------------

    private sealed class WeightSnapshot
    {
        public double[][] Wte = [], Wpe = [];
        public List<BlockParams> Blocks = [];
        public double[] LnFG = [], LnFB = [], ByteBias = [];
        public bool HasByteBias;
        public double LastLoss;
    }

    private WeightSnapshot TakeSnapshot()
    {
        var snap = new WeightSnapshot
        {
            Wte = Clone(_wte), Wpe = Clone(_wpe),
            LnFG = [.. _lnFG], LnFB = [.. _lnFB],
            HasByteBias = _byteBias is not null,
            ByteBias = _byteBias is null ? [] : [.. _byteBias],
            LastLoss = _lastLoss,
        };
        foreach (var b in _blocks) snap.Blocks.Add(CloneBlock(b));
        return snap;
    }

    private void RestoreSnapshot(WeightSnapshot snap)
    {
        Copy(snap.Wte, _wte);
        Copy(snap.Wpe, _wpe);
        for (int i = 0; i < _blocks.Length && i < snap.Blocks.Count; i++) CopyBlock(snap.Blocks[i], _blocks[i]);
        Array.Copy(snap.LnFG, _lnFG, _lnFG.Length);
        Array.Copy(snap.LnFB, _lnFB, _lnFB.Length);
        if (snap.HasByteBias && _byteBias is not null) Array.Copy(snap.ByteBias, _byteBias, _byteBias.Length);
        _lastLoss = snap.LastLoss;
    }

    private static double[][] Clone(double[][] m)
    {
        var c = new double[m.Length][];
        for (int r = 0; r < m.Length; r++) c[r] = [.. m[r]];
        return c;
    }

    private static void Copy(double[][] src, double[][] dst)
    {
        for (int r = 0; r < dst.Length && r < src.Length; r++)
            Array.Copy(src[r], dst[r], dst[r].Length);
    }

    private static BlockParams CloneBlock(BlockParams b) => new()
    {
        Ln1G = [.. b.Ln1G], Ln1B = [.. b.Ln1B],
        Wq = Clone(b.Wq), Wk = Clone(b.Wk), Wv = Clone(b.Wv), Wo = Clone(b.Wo),
        Bq = [.. b.Bq], Bk = [.. b.Bk], Bv = [.. b.Bv], Bo = [.. b.Bo],
        Ln2G = [.. b.Ln2G], Ln2B = [.. b.Ln2B],
        F1 = Clone(b.F1), F2 = Clone(b.F2), F3 = Clone(b.F3),
        Bf1 = [.. b.Bf1], Bf2 = [.. b.Bf2], Bf3 = [.. b.Bf3],
    };

    private static void CopyBlock(BlockParams src, BlockParams dst)
    {
        Array.Copy(src.Ln1G, dst.Ln1G, dst.Ln1G.Length);
        Array.Copy(src.Ln1B, dst.Ln1B, dst.Ln1B.Length);
        Copy(src.Wq, dst.Wq); Copy(src.Wk, dst.Wk); Copy(src.Wv, dst.Wv); Copy(src.Wo, dst.Wo);
        Array.Copy(src.Bq, dst.Bq, dst.Bq.Length);
        Array.Copy(src.Bk, dst.Bk, dst.Bk.Length);
        Array.Copy(src.Bv, dst.Bv, dst.Bv.Length);
        Array.Copy(src.Bo, dst.Bo, dst.Bo.Length);
        Array.Copy(src.Ln2G, dst.Ln2G, dst.Ln2G.Length);
        Array.Copy(src.Ln2B, dst.Ln2B, dst.Ln2B.Length);
        Copy(src.F1, dst.F1); Copy(src.F2, dst.F2); Copy(src.F3, dst.F3);
        Array.Copy(src.Bf1, dst.Bf1, dst.Bf1.Length);
        Array.Copy(src.Bf2, dst.Bf2, dst.Bf2.Length);
        Array.Copy(src.Bf3, dst.Bf3, dst.Bf3.Length);
    }

    private int t => _cfg.ContextLen;

    // Aligns the context LEFT (content at positions 0..n-1) and fills the
    // tail with <pad> — the exact layout the training windows carry (short
    // slices of the stream zero-padded to ContextLen). Left-aligned content
    // matches how llama.cpp feeds prompts; the tail is hidden by causal
    // attention, so only the positions a real prompt occupies are ever read.
    // Truncates to the last ContextLen tokens when the context is longer.
    // (Keeps its historical name; it no longer pads with <bos>.)
    private int[] PadTokens(int[] tokens)
    {
        int tlen = _cfg.ContextLen;
        if (tokens.Length >= tlen) return tokens[^tlen..];
        var window = new int[tlen];
        Array.Fill(window, PadId);
        tokens.CopyTo(window, 0);
        return window;
    }

    // ------------------------------------------------------------------
    // Persistence + tensor export
    // ------------------------------------------------------------------

    private sealed class LmDto
    {
        /// <summary>Residual width of the serialized model.</summary>
        public int Dim { get; set; }
        /// <summary>Attention heads per block.</summary>
        public int Heads { get; set; }
        /// <summary>Transformer blocks in the stack.</summary>
        public int Layers { get; set; }
        /// <summary>Block-stack applications per forward pass (Loop Transformer depth); 0 appears in pre-loop payloads and is read back as 1.</summary>
        public int Loop { get; set; } = 1;   // 0 in pre-loop payloads → classic architecture
        /// <summary>Maximum context window in tokens.</summary>
        public int ContextLen { get; set; }
        /// <summary>FFN hidden width multiplier (hidden width = Dim × FfnMult).</summary>
        public int FfnMult { get; set; }
        /// <summary>Dropout rate the model was configured with.</summary>
        public double Dropout { get; set; }
        /// <summary>Adam learning rate from the model's config.</summary>
        public double LearningRate { get; set; }
        /// <summary>Random seed the model was created with.</summary>
        public int Seed { get; set; }
        /// <summary>Normalization kind (LayerNorm classic / RMSNorm llama-style).</summary>
        public int Norm { get; set; }
        /// <summary>Position kind (learned table classic / RoPE llama-style).</summary>
        public int Position { get; set; }
        /// <summary>FFN kind (GELU classic / SwiGLU llama-style).</summary>
        public int Ffn { get; set; }
        /// <summary>Key/value attention heads for GQA (0 = all heads).</summary>
        public int KvHeads { get; set; }
        /// <summary>Whether projection biases exist (false = llama-style).</summary>
        public bool Biases { get; set; } = true;
        /// <summary>AdamW decoupled weight decay from the model's config.</summary>
        public double WeightDecay { get; set; }
        /// <summary>RoPE frequency base.</summary>
        public double RopeFreqBase { get; set; } = 10000.0;
        /// <summary>Hard cap on vocabulary size.</summary>
        public int MaxVocab { get; set; }
        /// <summary>Tokenizer mode as an int (word or byte-level).</summary>
        public int Tokenizer { get; set; }
        /// <summary>Trained byte-tokenizer merges as piece-text pairs; null in word mode.</summary>
        public List<List<string>>? ByteMerges { get; set; }
        /// <summary>Vocabulary strings in id order (specials first).</summary>
        public List<string>? Vocab { get; set; }
        /// <summary>Token embedding table, [Vocab][Dim] — also the tied output head.</summary>
        public List<double[]>? Wte { get; set; }
        /// <summary>Positional embedding table, [ContextLen][Dim].</summary>
        public List<double[]>? Wpe { get; set; }
        /// <summary>Per-block weights, in stack order.</summary>
        public List<BlockDto>? Blocks { get; set; }
        /// <summary>Final LayerNorm gain.</summary>
        public double[]? LnFG { get; set; }
        /// <summary>Final LayerNorm bias.</summary>
        public double[]? LnFB { get; set; }
        /// <summary>Rolling training corpus (sentences) carried across saves.</summary>
        public List<string>? Buffer { get; set; }
        /// <summary>Rolling training corpus (pre-encoded dialogue blocks from
        /// ObserveDialogue) carried across saves. Order between sentences and
        /// dialogues is not preserved (dialogues re-enter after sentences) —
        /// each dialogue is self-contained, so only the stream's local
        /// neighborhood changes.</summary>
        public List<List<int>>? Dialogues { get; set; }
        /// <summary>Total tokens the mind has fed the model.</summary>
        public long TokensObserved { get; set; }
        /// <summary>Training epochs completed before this snapshot.</summary>
        public int EpochsTrained { get; set; }
        /// <summary>Mean cross-entropy of the most recent training pass (nats/token).</summary>
        public double LastLoss { get; set; }
        /// <summary>Installed per-byte inference bias, expanded to the full vocabulary; null when unset.</summary>
        public double[]? ByteWeights { get; set; }
    }

    private sealed class BlockDto
    {
        /// <summary>Attention sub-layer's LayerNorm gain.</summary>
        public double[] Ln1G { get; set; } = [];
        /// <summary>Attention sub-layer's LayerNorm bias.</summary>
        public double[] Ln1B { get; set; } = [];
        /// <summary>Query projection weights, [Dim][Dim].</summary>
        public List<double[]> Wq { get; set; } = [];
        /// <summary>Key projection weights, [Dim][Dim].</summary>
        public List<double[]> Wk { get; set; } = [];
        /// <summary>Value projection weights, [Dim][Dim].</summary>
        public List<double[]> Wv { get; set; } = [];
        /// <summary>Attention output projection weights, [Dim][Dim].</summary>
        public List<double[]> Wo { get; set; } = [];
        /// <summary>Query projection bias.</summary>
        public double[] Bq { get; set; } = [];
        /// <summary>Key projection bias.</summary>
        public double[] Bk { get; set; } = [];
        /// <summary>Value projection bias.</summary>
        public double[] Bv { get; set; } = [];
        /// <summary>Attention output projection bias.</summary>
        public double[] Bo { get; set; } = [];
        /// <summary>Feed-forward sub-layer's LayerNorm gain.</summary>
        public double[] Ln2G { get; set; } = [];
        /// <summary>Feed-forward sub-layer's LayerNorm bias.</summary>
        public double[] Ln2B { get; set; } = [];
        /// <summary>FFN up-projection weights, [FfnDim][Dim].</summary>
        public List<double[]> F1 { get; set; } = [];
        /// <summary>FFN down-projection weights, [Dim][FfnDim].</summary>
        public List<double[]> F2 { get; set; } = [];
        /// <summary>SwiGlu up-projection weights, [FfnDim][Dim] (absent for Gelu models).</summary>
        public List<double[]>? F3 { get; set; }
        /// <summary>FFN up-projection bias.</summary>
        public double[] Bf1 { get; set; } = [];
        /// <summary>FFN down-projection bias.</summary>
        public double[] Bf2 { get; set; } = [];
        /// <summary>SwiGlu up-projection bias (absent for Gelu models or dropped biases).</summary>
        public double[]? Bf3 { get; set; }
    }

    private static double Round6(double x) => Math.Round(x, 6);

    private static double[][] R(double[][] m) => m.Select(r => r.Select(Round6).ToArray()).ToArray();
    private static double[] RV(double[] v) => v.Select(Round6).ToArray();
    private static double[][] U(double[][] m) => m.Select(r => r.ToArray()).ToArray();
    private static double[] UV(double[] v) => (double[])v.Clone();

    /// <summary>Rebuilds a byte tokenizer from its snapshot's merge texts (null on any mismatch).</summary>
    internal static ByteLevelTokenizer? ByteTokenizerFromMerges(List<List<string>>? merges)
    {
        if (merges is null) return null;
        var pairs = ByteLevelTokenizer.MergesFromTexts(merges);
        return pairs is null ? null : ByteLevelTokenizer.FromMerges(pairs);
    }

    /// <summary>
    /// Reads just the architecture configuration from a serialized model —
    /// used by persistence so a restored mind gets back the exact
    /// architecture she trained (not the current defaults).
    /// Returns null when the payload is not a valid model JSON.
    /// </summary>
    /// <param name="json">A model snapshot as written by <c>Serialize</c>, or any JSON payload carrying the same fields.</param>
    public static TransformerConfig? ConfigFromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var dto = JsonSerializer.Deserialize<LmDto>(json);
            if (dto is null || dto.Vocab is null) return null;
            return new TransformerConfig
            {
                Dim = dto.Dim, Heads = dto.Heads, Layers = dto.Layers,
                Loop = dto.Loop == 0 ? 1 : dto.Loop,
                ContextLen = dto.ContextLen, FfnMult = dto.FfnMult,
                Dropout = dto.Dropout, LearningRate = dto.LearningRate,
                Seed = dto.Seed, MaxVocab = dto.MaxVocab,
                Tokenizer = (ModelTokenizer)Math.Max(0, dto.Tokenizer),
                ByteTokenizer = ByteTokenizerFromMerges(dto.ByteMerges),
                Norm = (NormKind)Math.Max(0, dto.Norm),
                Position = (PositionKind)Math.Max(0, dto.Position),
                Ffn = (FfnKind)Math.Max(0, dto.Ffn),
                KvHeads = dto.KvHeads, Biases = dto.Biases,
                WeightDecay = dto.WeightDecay,
                RopeFreqBase = dto.RopeFreqBase > 0 ? dto.RopeFreqBase : 10000.0,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Installs a per-byte weight table as an inference-time logit bias.
    /// Accepts a full bias vector matching the vocabulary (byte tables are
    /// pre-expanded by the caller — specials at 0, merges at 0), or null to
    /// clear. Byte-level models only: word-mode vocabularies have no byte
    /// addressing. This biases single bytes at prediction WITHOUT touching
    /// trained weights.
    /// </summary>
    public void SetByteWeights(double[]? bias)
    {
        lock (_gate)
        {
            if (bias is null) { _byteBias = null; return; }
            if (_cfg.Tokenizer != ModelTokenizer.ByteLevel)
                throw new InvalidOperationException(
                    "Byte weights apply to ByteLevel tokenizer models only.");
            if (bias.Length != _vocab.Count)
                throw new ArgumentException(
                    $"Byte weight vector must match the vocabulary ({_vocab.Count} tokens), got {bias.Length}.");
            _byteBias = (double[])bias.Clone();
        }
    }

    /// <summary>The installed per-byte bias (null when unset).</summary>
    public double[]? ByteWeights { get { lock (_gate) return _byteBias is null ? null : (double[])_byteBias.Clone(); } }

    private double[] BiasedLogits(double[] logits)
    {
        var outp = new double[logits.Length];
        for (int i = 0; i < logits.Length; i++)
            outp[i] = logits[i] + (_byteBias is not null && i < _byteBias.Length ? _byteBias[i] : 0);
        return outp;
    }

    /// <summary>
    /// Writes external (already canonicalized) tensors into the live model —
    /// the write half of the weight-translation pipeline. Names follow
    /// <see cref="ExportTensors"/> ("cognify.transformer.wte",
    /// "cognify.transformer.l0.attn.wq", …). Shape-compatible tensors are
    /// applied in place; the token embedding table is reconciled to the
    /// vocabulary (missing rows padded with small noise, surplus rows
    /// truncated); everything else is skipped on mismatch. Returns the
    /// applied count and resets the Adam state (the old momenta are stale).
    /// </summary>
    public int ApplyTensors(IReadOnlyList<(string Name, double[][]? Matrix, double[]? Vector)> tensors,
                            int padSeed = 42)
    {
        int d = _cfg.Dim, ctxLen = _cfg.ContextLen, f = d * _cfg.FfnMult;
        int applied = 0;
        lock (_gate)
        {
            var rng = new Random(padSeed);
            foreach (var (name, matrix, vector) in tensors)
            {
                if (matrix is null && vector is null) continue;
                if (name == "cognify.transformer.wte" && matrix is not null)
                {
                    // Vocabulary reconciliation: the checkpoint's rows become
                    // the table — pad unseen rows, truncate surplus.
                    var rows = new List<double[]>();
                    foreach (var row in matrix)
                    {
                        if (row.Length < d) continue;            // degenerate row
                        var copy = new double[d];
                        Array.Copy(row, copy, d);
                        rows.Add(copy);
                    }
                    while (rows.Count < _vocab.Count)
                    {
                        var fresh = new double[d];
                        for (int i = 0; i < d; i++) fresh[i] = NextGaussian(rng) * 0.02;
                        rows.Add(fresh);
                    }
                    if (rows.Count > _vocab.Count) rows.RemoveRange(_vocab.Count, rows.Count - _vocab.Count);
                    _wte = rows.ToArray();
                    applied++;
                    continue;
                }
                if (name == "cognify.transformer.wpe" && matrix is not null && !UsesRope)
                {
                    if (matrix.Length != ctxLen) continue;
                    bool ok = matrix.All(r => r.Length == d);
                    if (!ok) continue;
                    _wpe = matrix.Select(r => (double[])r.Clone()).ToArray();
                    applied++;
                    continue;
                }
                if (name == "cognify.transformer.lnf.g" && vector is not null && vector.Length == d)
                { _lnFG = (double[])vector.Clone(); applied++; continue; }
                if (name == "cognify.transformer.lnf.b" && vector is not null && vector.Length == d)
                { _lnFB = (double[])vector.Clone(); applied++; continue; }

                // Per-block slots: cognify.transformer.l{L}.<slot>
                const string prefix = "cognify.transformer.l";
                if (!name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                int dotAfterL = name.IndexOf('.', prefix.Length);
                if (dotAfterL < 0 || !int.TryParse(name.Substring(prefix.Length, dotAfterL - prefix.Length), out int layer))
                    continue;
                if (layer < 0 || layer >= _blocks.Length) continue;
                var b = _blocks[layer];
                string slot = name[(dotAfterL + 1)..];
                switch (slot)
                {
                    case "attn.wq": if (Ok(b.Wq, matrix)) { Copy(matrix!, b.Wq); applied++; } break;
                    case "attn.wk": if (Ok(b.Wk, matrix)) { Copy(matrix!, b.Wk); applied++; } break;
                    case "attn.wv": if (Ok(b.Wv, matrix)) { Copy(matrix!, b.Wv); applied++; } break;
                    case "attn.wo": if (Ok(b.Wo, matrix)) { Copy(matrix!, b.Wo); applied++; } break;
                    case "ffn.w1": if (Ok(b.F1, matrix)) { Copy(matrix!, b.F1); applied++; } break;
                    case "ffn.w2": if (Ok(b.F2, matrix)) { Copy(matrix!, b.F2); applied++; } break;
                    case "ffn.w3": if (Ok(b.F3, matrix)) { Copy(matrix!, b.F3); applied++; } break;
                    case "attn.bq": if (VecOk(b.Bq, vector)) { Array.Copy(vector!, b.Bq, d); applied++; } break;
                    case "attn.bk": if (VecOk(b.Bk, vector)) { Array.Copy(vector!, b.Bk, d); applied++; } break;
                    case "attn.bv": if (VecOk(b.Bv, vector)) { Array.Copy(vector!, b.Bv, d); applied++; } break;
                    case "attn.bo": if (VecOk(b.Bo, vector)) { Array.Copy(vector!, b.Bo, d); applied++; } break;
                    case "ffn.b1": if (VecOk(b.Bf1, vector)) { Array.Copy(vector!, b.Bf1, f); applied++; } break;
                    case "ffn.b2": if (VecOk(b.Bf2, vector)) { Array.Copy(vector!, b.Bf2, d); applied++; } break;
                    case "ffn.b3": if (VecOk(b.Bf3, vector)) { Array.Copy(vector!, b.Bf3, b.Bf3.Length); applied++; } break;
                    case "ln1.g": if (VecOk(b.Ln1G, vector)) { Array.Copy(vector!, b.Ln1G, d); applied++; } break;
                    case "ln1.b": if (VecOk(b.Ln1B, vector)) { Array.Copy(vector!, b.Ln1B, d); applied++; } break;
                    case "ln2.g": if (VecOk(b.Ln2G, vector)) { Array.Copy(vector!, b.Ln2G, d); applied++; } break;
                    case "ln2.b": if (VecOk(b.Ln2B, vector)) { Array.Copy(vector!, b.Ln2B, d); applied++; } break;
                }
            }
            if (applied > 0) _adam.Reset();
        }
        return applied;

        static bool Ok(double[][] target, double[][]? source) =>
            source is not null && source.Length == target.Length &&
            source.All(r => r.Length == target[0].Length);
        static bool VecOk(double[] target, double[]? source) =>
            source is not null && source.Length == target.Length;
        static void Copy(double[][] source, double[][] target)
        {
            for (int r = 0; r < target.Length; r++) Array.Copy(source[r], target[r], target[r].Length);
        }
    }

    private static double NextGaussian(Random rng)
    {
        // Box-Muller — the padding noise for unseen vocabulary rows.
        double u1 = 1.0 - rng.NextDouble();
        double u2 = rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }

    /// <summary>Text → token ids for the configured tokenizer (public for the
    /// model lab's feature heads, which embed texts to build their inputs).</summary>
    public int[] EncodeTextPublic(string text)
    {
        lock (_gate) return EncodeText(text ?? "");
    }

    /// <summary>One token's embedding row (null when the id is out of range) —
    /// read access for feature heads that average embeddings.</summary>
    public double[]? EmbeddingRow(int tokenId)
    {
        lock (_gate)
            return tokenId >= 0 && tokenId < _wte.Length ? (double[])_wte[tokenId].Clone() : null;
    }

    /// <summary>
    /// Builds a model FROM a serialized snapshot (used by the model lab's
    /// checkpoints, which restore their own architecture): parses the DTO's
    /// config, creates a fresh model with it, and restores the payload.
    /// Returns null when the payload is not a valid model snapshot.
    /// </summary>
    public static TransformerLM? FromSnapshot(string json)
    {
        var config = ConfigFromSnapshot(json);
        return config is null ? null : new TransformerLM(config);
    }

    private static TransformerConfig? ConfigFromSnapshot(string json)
    {
        try
        {
            var dto = JsonSerializer.Deserialize<LmDto>(json);
            if (dto is null || dto.Vocab is null || dto.Wte is null) return null;
            var cfg = new TransformerConfig
            {
                Dim = dto.Dim, Heads = dto.Heads, Layers = dto.Layers,
                Loop = dto.Loop == 0 ? 1 : dto.Loop,
                ContextLen = dto.ContextLen, FfnMult = dto.FfnMult,
                Dropout = dto.Dropout, LearningRate = dto.LearningRate,
                Seed = dto.Seed, MaxVocab = dto.MaxVocab,
                Tokenizer = (ModelTokenizer)Math.Max(0, dto.Tokenizer),
                ByteTokenizer = ByteTokenizerFromMerges(dto.ByteMerges),
            };
            return cfg;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Serializes the full model (config, vocabulary, weights, buffer) to JSON.</summary>
    public string Serialize()
    {
        lock (_gate)
        {
            var dto = new LmDto
            {
                Dim = _cfg.Dim, Heads = _cfg.Heads, Layers = _cfg.Layers, Loop = _cfg.Loop,
                ContextLen = _cfg.ContextLen, FfnMult = _cfg.FfnMult,
                Dropout = _cfg.Dropout, LearningRate = _cfg.LearningRate,
                Seed = _cfg.Seed, MaxVocab = _cfg.MaxVocab,
                Tokenizer = (int)_cfg.Tokenizer,
                Norm = (int)_cfg.Norm, Position = (int)_cfg.Position, Ffn = (int)_cfg.Ffn,
                KvHeads = _cfg.KvHeads, Biases = _cfg.Biases,
                WeightDecay = _cfg.WeightDecay, RopeFreqBase = _cfg.RopeFreqBase,
                ByteMerges = _cfg.Tokenizer == ModelTokenizer.ByteLevel
                    ? [.. _bpe.Merges.Select(pair => new List<string>
                        { _bpe.PieceText(pair.Left), _bpe.PieceText(pair.Right) })]
                    : null,
                Vocab = [.. _vocab],
                Wte = R(_wte).ToList(),
                Wpe = R(_wpe).ToList(),
                Blocks = _blocks.Select(b => new BlockDto
                {
                    Ln1G = RV(b.Ln1G), Ln1B = RV(b.Ln1B),
                    Wq = R(b.Wq).ToList(), Wk = R(b.Wk).ToList(),
                    Wv = R(b.Wv).ToList(), Wo = R(b.Wo).ToList(),
                    Bq = RV(b.Bq), Bk = RV(b.Bk), Bv = RV(b.Bv), Bo = RV(b.Bo),
                    Ln2G = RV(b.Ln2G), Ln2B = RV(b.Ln2B),
                    F1 = R(b.F1).ToList(), F2 = R(b.F2).ToList(),
                    F3 = b.F3.Length > 0 ? R(b.F3).ToList() : null,
                    Bf1 = RV(b.Bf1), Bf2 = RV(b.Bf2),
                    Bf3 = b.Bf3.Length > 0 ? RV(b.Bf3) : null,
                }).ToList(),
                LnFG = RV(_lnFG),
                LnFB = RV(_lnFB),
                Buffer = [.. _buffer.Select(b => b.Sentence).Where(s => s is not null).Select(s => s!)],
                Dialogues = [.. _buffer.Select(b => b.Fragment).Where(f => f is not null).Select(f => f!.ToList())],
                TokensObserved = _tokensObserved,
                EpochsTrained = _epochsTrained,
                LastLoss = _lastLoss,
                ByteWeights = _byteBias is null ? null : [.. _byteBias],
            };
            return JsonSerializer.Serialize(dto);
        }
    }

    /// <summary>
    /// Restores a serialized model into this instance (kept when the payload
    /// is valid and matches the architecture). Returns true on success.
    /// Older snapshots without a neural model simply never call this.
    /// </summary>
    public bool TryRestore(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            var dto = JsonSerializer.Deserialize<LmDto>(json);
            if (dto?.Vocab is null || dto.Wte is null || dto.Wpe is null || dto.Blocks is null)
                return false;
            if (dto.Dim != _cfg.Dim || dto.Heads != _cfg.Heads || dto.Layers != _cfg.Layers ||
                (dto.Loop == 0 ? 1 : dto.Loop) != _cfg.Loop || dto.ContextLen != _cfg.ContextLen ||
                dto.Tokenizer != (int)_cfg.Tokenizer ||
                dto.Norm != (int)_cfg.Norm || dto.Position != (int)_cfg.Position ||
                dto.Ffn != (int)_cfg.Ffn || dto.KvHeads != _cfg.KvHeads ||
                dto.Biases != _cfg.Biases)
                return false;

            lock (_gate)
            {
                _vocab.Clear();
                _vocab.AddRange(dto.Vocab);
                _index.Clear();
                for (int i = 0; i < _vocab.Count; i++) _index[_vocab[i]] = i;

                _wte = dto.Wte.Select(r => r.ToArray()).ToArray();
                _wpe = dto.Wpe.Select(r => r.ToArray()).ToArray();
                _blocks = dto.Blocks.Select(b => new BlockParams
                {
                    Ln1G = UV(b.Ln1G), Ln1B = UV(b.Ln1B),
                    Wq = U(b.Wq.ToArray()), Wk = U(b.Wk.ToArray()),
                    Wv = U(b.Wv.ToArray()), Wo = U(b.Wo.ToArray()),
                    Bq = UV(b.Bq), Bk = UV(b.Bk), Bv = UV(b.Bv), Bo = UV(b.Bo),
                    Ln2G = UV(b.Ln2G), Ln2B = UV(b.Ln2B),
                    F1 = U(b.F1.ToArray()), F2 = U(b.F2.ToArray()),
                    F3 = b.F3 is { Count: > 0 } ? U(b.F3.ToArray()) : [],
                    Bf1 = UV(b.Bf1), Bf2 = UV(b.Bf2),
                    Bf3 = b.Bf3 is { Length: > 0 } ? UV(b.Bf3) : [],
                }).ToArray();
                _lnFG = UV(dto.LnFG ?? Ones(_cfg.Dim));
                _lnFB = UV(dto.LnFB ?? Zeros(_cfg.Dim));

                _buffer.Clear();
                if (dto.Buffer is not null)
                    foreach (var s in dto.Buffer) _buffer.Enqueue(new BufferItem(s, null));
                if (dto.Dialogues is not null && HasThinkTokens)
                    foreach (var d in dto.Dialogues)
                    {
                        var fragment = d.ToArray();
                        // A dialogue saved under an older vocabulary (no think
                        // markers) would index out of range — skip such blocks.
                        if (fragment.All(id => id >= 0 && id < _vocab.Count))
                            _buffer.Enqueue(new BufferItem(null, fragment));
                    }
                _tokensObserved = dto.TokensObserved;
                _epochsTrained = dto.EpochsTrained;
                _lastLoss = dto.LastLoss;
                _byteBias = dto.ByteWeights is { Length: > 0 } && dto.ByteWeights.Length == _vocab.Count
                    ? dto.ByteWeights.ToArray()
                    : null;
                _adam.Reset();
            }
            return true;
        }
        catch (JsonException)
        {
            return false; // corrupt payload: keep the fresh model
        }
    }

    /// <summary>
    /// Named weight tensors for the export pipeline (safetensors/GGUF):
    /// the token/positional embeddings, every block's projections and LayerNorm
    /// parameters, and the final LayerNorm — all F32-ready.
    /// </summary>
    public IReadOnlyList<(string Name, double[][] Matrix, double[] Vector)> ExportTensors()
    {
        lock (_gate)
        {
            var list = new List<(string, double[][], double[])>
            {
                ("cognify.transformer.wte", _wte, []),
                ("cognify.transformer.wpe", _wpe, []),
            };
            for (int l = 0; l < _blocks.Length; l++)
            {
                var b = _blocks[l];
                string p = $"cognify.transformer.l{l}.";
                list.Add((p + "attn.wq", b.Wq, []));
                list.Add((p + "attn.wk", b.Wk, []));
                list.Add((p + "attn.wv", b.Wv, []));
                list.Add((p + "attn.wo", b.Wo, []));
                list.Add((p + "attn.bq", [], b.Bq));
                list.Add((p + "attn.bk", [], b.Bk));
                list.Add((p + "attn.bv", [], b.Bv));
                list.Add((p + "attn.bo", [], b.Bo));
                list.Add((p + "ln1.g", [], b.Ln1G));
                list.Add((p + "ln1.b", [], b.Ln1B));
                list.Add((p + "ln2.g", [], b.Ln2G));
                list.Add((p + "ln2.b", [], b.Ln2B));
                list.Add((p + "ffn.w1", b.F1, []));
                list.Add((p + "ffn.w2", b.F2, []));
                list.Add((p + "ffn.w3", b.F3, []));
                list.Add((p + "ffn.b1", [], b.Bf1));
                list.Add((p + "ffn.b2", [], b.Bf2));
                list.Add((p + "ffn.b3", [], b.Bf3));
            }
            list.Add(("cognify.transformer.lnf.g", [], _lnFG));
            list.Add(("cognify.transformer.lnf.b", [], _lnFB));
            return list;
        }
    }
}
