using Cognify.Core;
using System.Text;
using System.Text.Json;

namespace Cognify.Export;

/// <summary>Result of a llama.cpp-runnable GGUF export.</summary>
public sealed class LlamaCppGgufResult
{
    /// <summary>Creates the result.</summary>
    public LlamaCppGgufResult(string path, int tensorCount, int vocabSize,
        int dim, int heads, int layers, int contextLength, int feedForwardLength, long fileLength)
    {
        Path = path; TensorCount = tensorCount; VocabSize = vocabSize;
        Dim = dim; Heads = heads; Layers = layers;
        ContextLength = contextLength; FeedForwardLength = feedForwardLength;
        FileLength = fileLength;
    }

    /// <summary>GGUF file that was written.</summary>
    public string Path { get; }

    /// <summary>Number of tensors written.</summary>
    public int TensorCount { get; }

    /// <summary>Vocabulary size (== token embedding rows).</summary>
    public int VocabSize { get; }

    /// <summary>Embedding dimension.</summary>
    public int Dim { get; }

    /// <summary>Attention head count.</summary>
    public int Heads { get; }

    /// <summary>Transformer block count.</summary>
    public int Layers { get; }

    /// <summary>Context length written to the GGUF (the trained window, or
    /// the position-interpolated extension from ExportOptions).</summary>
    public int ContextLength { get; }

    /// <summary>FFN hidden dimension.</summary>
    public int FeedForwardLength { get; }

    /// <summary>File size in bytes.</summary>
    public long FileLength { get; }
}

/// <summary>
/// Exports the mind's neural language model (a GPT-style transformer: token +
/// learned positional embeddings, pre-LayerNorm blocks with GELU FFN, weight-tied
/// output head) as a GGUF file that <b>llama.cpp can actually load and run</b> —
/// the stock <c>gpt2</c> architecture:
/// <list type="bullet">
/// <item>Tensors use llama.cpp's gpt2 names (<c>token_embd.weight</c>,
/// <c>position_embd.weight</c>, <c>blk.N.attn_norm</c>, <c>blk.N.attn_qkv</c>
/// (the separate Q/K/V projections fused exactly as GPT-2's <c>c_attn</c>),
/// <c>blk.N.attn_output</c>, <c>blk.N.ffn_up</c>, <c>blk.N.ffn_down</c>,
/// <c>output_norm</c>); the output head is weight-tied (omitted → llama.cpp
/// duplicates <c>token_embd</c>), matching how the model was trained.</item>
/// <item>Mandatory hyperparameters: <c>gpt2.context_length</c>,
/// <c>gpt2.embedding_length</c>, <c>gpt2.block_count</c>,
/// <c>gpt2.feed_forward_length</c>, <c>gpt2.attention.head_count</c>,
/// <c>gpt2.attention.layer_norm_epsilon</c> (1e-5, the trained epsilon).</item>
/// <item>A full <c>tokenizer.ggml</c> set: tokens (byte-unicode encoded, Ġ for
/// spaces — the GPT-2 convention llama.cpp and transformers both expect),
/// per-token types (specials as CONTROL/UNKNOWN), BOS/EOS/UNK/PAD ids, and BPE
/// merges that re-assemble every vocabulary word from its characters so prompt
/// encoding reaches the word ids the model was trained with.</item>
/// </list>
/// Honest caveats: the FFN activation is the tanh GELU approximation while
/// llama.cpp evaluates exact GELU (a sub-0.003 delta per activation), and the
/// word-level vocabulary means out-of-vocabulary words fall back to &lt;unk&gt;.
/// The mind's cognitive metadata (thinking switch, personality, …) travels in
/// <c>cognify.*</c> keys — unknown keys are ignored by llama.cpp.
/// </summary>
public static class LlamaCppGgufExporter
{
    private const string Prefix = "cognify.transformer.";

    /// <summary>GGML token types (llama.cpp's llama_token_type values, i32).</summary>
    private const int TokenNormal = 1, TokenUnknown = 2, TokenControl = 3;

    /// <summary>
    /// Exports the trained transformer as a llama.cpp-runnable gpt2 GGUF.
    /// <paramref name="path"/> is the <c>.gguf</c> FILE to write; an existing
    /// directory target writes <c>&lt;name&gt;-llamacpp.gguf</c> inside it,
    /// and missing parent folders are created.
    /// Throws <see cref="InvalidOperationException"/> when the neural language
    /// model has not been trained yet.
    /// </summary>
    public static LlamaCppGgufResult Export(Mind mind, string path, ExportOptions? options = null)
    {
        options ??= new ExportOptions();
        var neural = mind.NeuralLanguageModel;
        if (!neural.IsTrained)
            throw new InvalidOperationException(
                "The neural language model is not trained yet — call mind.TrainDeepModel(epochs) explicitly " +
                "before exporting for llama.cpp (train_file only feeds the training buffer; the automatic pass " +
                "fires by itself only after ~" + Cognify.Learning.TransformerLM.AutoTrainTokens + " new tokens). " +
                "The gpt2 GGUF needs real transformer weights.");

        var cfg = neural.Config;
        var vocab = neural.ExportVocab();
        var tensors = MindExporter.ExtractTensors(mind)
            .Where(t => t.Name.StartsWith(Prefix, StringComparison.Ordinal))
            .ToDictionary(t => t.Name, t => t, StringComparer.Ordinal);

        int dim = cfg.Dim;
        int layers = cfg.Layers;
        int loop = Math.Max(1, cfg.Loop);
        int physicalLayers = layers * loop;   // Loop Transformer: unrolled for llama.cpp
        int heads = cfg.Heads;

        // The exported GGUF must match a graph llama.cpp actually has. The
        // classic knobs (LayerNorm + learned positions + GELU + biases + full
        // MHA) export as the stock gpt2 architecture; the llama-family knobs
        // (RMSNorm + RoPE + SwiGLU + no biases, with optional grouped-query
        // attention) export as the stock llama architecture. Anything between
        // the two has no graph to run on — refuse rather than write weights
        // that would compute a different model than the one trained.
        bool llamaArch = cfg.Norm == Cognify.Learning.NormKind.RmsNorm
            && cfg.Position == Cognify.Learning.PositionKind.Rope
            && cfg.Ffn == Cognify.Learning.FfnKind.SwiGlu
            && !cfg.Biases;
        // The FinoNext transformer trains a TIED head (the token-embedding
        // table IS the output projection), so by default the export omits
        // output.weight and llama.cpp reuses token_embd — identical logits,
        // smaller file. TiedHead=false writes the explicit (redundant) copy.
        bool tiedHead = options.TiedHead;
        bool gpt2Arch = cfg.Norm == Cognify.Learning.NormKind.LayerNorm
            && cfg.Position == Cognify.Learning.PositionKind.Learned
            && cfg.Ffn == Cognify.Learning.FfnKind.Gelu
            && cfg.Biases
            && cfg.EffectiveKvHeads == heads;
        if (!llamaArch && !gpt2Arch)
            throw new NotSupportedException(
                "This model's architecture knobs (norm/position/ffn/biases/KvHeads) match neither the " +
                "exportable gpt2 recipe (LayerNorm, learned positions, GELU, biases, full MHA) nor the " +
                "exportable llama recipe (RMSNorm, RoPE, SwiGLU, no biases). No llama.cpp graph can run " +
                "a half-way architecture — adjust the config before exporting.");

        var wte = tensors[$"{Prefix}wte"];                       // [V][D]
        var wpe = llamaArch ? null : tensors[$"{Prefix}wpe"];    // [C][D] (no position table on RoPE models)
        int ffn = (int)tensors[$"{Prefix}l0.ffn.w1"].Shape[0];   // F1 rows = FFN width

        // Word-tokenizer minds: llama.cpp's GPT-2 BPE distinguishes the
        // line-initial spelling ("user" — bare) from the mid-line one
        // (" user" → "Ġuser"), but Cognify's word tokenizer is position-blind
        // and only ever trained the bare word. Export BOTH spellings as
        // separate vocab entries pointing at the SAME trained embedding row,
        // so a rendered prompt tokenizes to exactly the trained ids no matter
        // where a word stands in the line. Byte-level exports keep the plain
        // single-form vocabulary (their training text carried the raw bytes).
        bool wordMode = cfg.Tokenizer == Cognify.Learning.ModelTokenizer.Word;
        int embDim = (int)wte.Shape[1];
        var pieces = new List<string>();
        var data = new List<float>();
        var pieceKinds = new List<OutputRowKind>();
        if (wordMode)
        {
            // Specials (including the word-mode think markers) are exported
            // as SINGLE pieces — llama.cpp matches them by exact string
            // before its pre-tokenizer runs, which is the ONLY way a tag
            // like <think> survives a prompt intact (as a normal piece the
            // GPT-2 pre-regex splits it into untrained byte fragments).
            pieces.EnsureCapacity(vocab.Count * 2);
            data.EnsureCapacity(vocab.Count * 2 * embDim);
            for (int id = 0; id < vocab.Count; id++)
            {
                bool special = id < 6;   // <pad> <unk> <bos> <eos> <think> </think>
                pieces.Add(special ? vocab[id] : ByteEncode(vocab[id], leadingSpace: true));
                data.AddRange(wte.Data[(id * embDim)..((id + 1) * embDim)]);
                pieceKinds.Add(special ? OutputRowKind.Special : OutputRowKind.GForm);
                if (!special)
                {
                    pieces.Add(vocab[id]);   // bare, line-initial spelling — same row
                    data.AddRange(wte.Data[(id * embDim)..((id + 1) * embDim)]);
                    pieceKinds.Add(OutputRowKind.Bare);
                }
            }
        }
        else
        {
            pieces.EnsureCapacity(vocab.Count);
            data.EnsureCapacity(vocab.Count * embDim);
            for (int id = 0; id < vocab.Count; id++)
            {
                bool special = id < 4;
                pieces.Add(special ? vocab[id] : ByteEncode(vocab[id], leadingSpace: true));
                data.AddRange(wte.Data[(id * embDim)..((id + 1) * embDim)]);
                pieceKinds.Add(special ? OutputRowKind.Special : OutputRowKind.GForm);
            }
        }

        // GPT-2 BPE composability: llama.cpp assembles every prompt word from
        // single bytes via the merge ranks, and every merge RESULT must be a
        // vocab piece — a vocab of only whole words cannot even start
        // ("user" needs the intermediates 'us'/'use' in the vocab, and any
        // character without a piece is silently DROPPED from the prompt).
        // 1. Learn the merge order over the word pieces themselves (both
        //    spellings, as independent documents) — greedy rank replay then
        //    composes every word by construction, repeated substrings included.
        var wordDocs = pieces.Where((_, i) => pieceKinds[i] != OutputRowKind.Special).ToList();
        var (learnedMerges, learnedProducts) = LearnBpeMerges(wordDocs);
        // 2. Append the full byte alphabet plus every learned intermediate
        //    product with zero embedding rows. Trained ids stay stable
        //    (appended at the end); untrained rows sit at logit 0 — mid-pack,
        //    no more likely to be sampled than any wrong word, and the
        //    export's sampling profile shapes generation anyway.
        var known = new HashSet<string>(pieces, StringComparer.Ordinal);
        var byteMap = ByteMap();
        for (int b = 0; b < 256; b++)
        {
            if (known.Add(byteMap[b]))
            {
                pieces.Add(byteMap[b]);
                data.AddRange(new float[embDim]);   // zero row
                pieceKinds.Add(OutputRowKind.Untrained);
            }
        }
        foreach (var product in learnedProducts)
        {
            if (known.Add(product))
            {
                pieces.Add(product);
                data.AddRange(new float[embDim]);   // zero row
                pieceKinds.Add(OutputRowKind.Untrained);
            }
        }
        IReadOnlyList<string> exportPieces = pieces;
        float[] wteData = data.ToArray();
        long[] wteShape = new long[] { pieces.Count, embDim };
        int vocabSize = pieces.Count;

        // Untied output head: llama.cpp concatenates pieces byte-exactly, so
        // generation must emit the Ġ-prefixed (mid-line) spelling — a bare
        // piece loses its leading space ("knownto", "ianswer"). The trained
        // head rows live on the BARE words (the runtime tokenizer is
        // position-blind: EncodeContext only ever produces bare ids), so the
        // export MIRRORS each trained row onto the Ġ twin and squashes the
        // bare twin to a small positive scale: the sampling distribution
        // keeps the trained logits on the Ġ ids (same ranking, no sign
        // flips), bare twins sit far below, and the zero-row byte/intermediate
        // ids stay behind trained words. <eos> keeps its full trained row —
        // the model must be able to end its replies; pad, unk and bos are
        // squashed like bare words.
        var outputData = new List<float>(pieces.Count * embDim);
        for (int i = 0; i < pieces.Count; i++)
        {
            float scale = pieceKinds[i] switch
            {
                OutputRowKind.GForm => 1f,
                // The model must END replies (eos) and OPEN/CLOSE thoughts
                // (the think markers — </think> closes the thought so the
                // answer follows; llama.cpp's reasoning parser splits on it).
                OutputRowKind.Special when pieces[i] is "<eos>" or "<think>" or "</think>" => 1f,
                OutputRowKind.Special => SquashScale,
                OutputRowKind.Bare => SquashScale,
                _ => 0f,   // untrained byte / intermediate piece
            };
            if (scale == 0f)
            {
                outputData.AddRange(new float[embDim]);
                continue;
            }
            // Trained row of this piece: specials and byte-mode words keep
            // their id; word-mode pairs share the trained row of vocab id
            // 6 + (i-6)/2 (the Ġ twin and the bare twin of one trained word;
            // ids 0..5 are the six word-mode specials, emitted as single
            // pieces).
            int trainedRow = wordMode && i >= 6 ? 6 + (i - 6) / 2 : i;
            var row = wte.Data[(trainedRow * embDim)..((trainedRow + 1) * embDim)];
            for (int c = 0; c < embDim; c++)
                outputData.Add(scale * row[c]);
        }

        // Context extension (opt-in). gpt2 models trained with learned
        // absolute position embeddings for cfg.ContextLen tokens — a longer
        // GGUF window is possible by keeping the trained rows VERBATIM and
        // flat-extending beyond them (naive pi-style rescaling once put every
        // serving position at source ~0.0x and destroyed token order).
        // llama-family models carry no position table at all (RoPE rotates
        // positions natively) — any GGUF window ≥ the trained context works,
        // so the requested length is simply declared.
        int trainedContext = cfg.ContextLen;
        int context = llamaArch
            ? Math.Max(trainedContext, options.LlamaCppContextLength ?? trainedContext)
            : (int)wpe!.Shape[0];
        float[] wpeData = llamaArch ? [] : wpe!.Data;
        long[] wpeShape = llamaArch ? [] : wpe!.Shape;
        if (!llamaArch && options.LlamaCppContextLength is int wanted && wanted != context)
        {
            if (wanted < context)
                throw new ArgumentOutOfRangeException(nameof(options),
                    $"LlamaCppContextLength ({wanted}) cannot be below the trained context ({context}).");
            wpeData = InterpolatePositions(wpe.Data, context, wanted, dim);
            wpeShape = new long[] { wanted, dim };
            context = wanted;
        }

        // Every tensor we write, kept for the post-write self-verification.
        var writer = new GgufWriter();
        var written = new List<TensorSpec>();
        void Add(TensorSpec spec)
        {
            writer.AddTensor(spec);
            written.Add(spec);
        }

        string name = MindExporter.Sanitize(options.ModelName ?? mind.Name);
        writer.AddString("general.name", name);
        writer.AddString("general.description", options.Description ??
            $"Cognify mind '{mind.Name}' neural language model, exported for llama.cpp");
        writer.AddUInt32("general.file_type", 0);                // ALL_F32
        writer.AddUInt32("general.alignment", GgufWriter.DefaultAlignment);
        writer.AddUInt32("general.quantization_version", 2);
        writer.AddString("general.license", "mit");

        int headDim = dim / heads;
        if (llamaArch)
        {
            // The stock llama graph: RMSNorm + RoPE + SwiGLU + GQA — exactly
            // the sub-layers the config trained. No bias tensors exist in the
            // llama graph; RoPE metadata replaces the position-embedding
            // table entirely.
            writer.AddString("general.architecture", "llama");
            writer.AddUInt32("llama.context_length", (uint)context);
            writer.AddUInt32("llama.embedding_length", (uint)dim);
            writer.AddUInt32("llama.block_count", (uint)physicalLayers);
            writer.AddUInt32("llama.feed_forward_length", (uint)ffn);
            writer.AddUInt32("llama.attention.head_count", (uint)heads);
            writer.AddUInt32("llama.attention.head_count_kv", (uint)cfg.EffectiveKvHeads);
            writer.AddUInt32("llama.attention.key_length", (uint)headDim);
            writer.AddUInt32("llama.attention.value_length", (uint)headDim);
            writer.AddFloat32("llama.attention.layer_norm_rms_epsilon", 1e-5f);
            writer.AddFloat32("llama.rope.freq_base", (float)cfg.RopeFreqBase);
            writer.AddUInt32("llama.rope.dimension_count", (uint)headDim);
        }
        else
        {
            writer.AddString("general.architecture", "gpt2");
            writer.AddUInt32("gpt2.context_length", (uint)context);
            writer.AddUInt32("gpt2.embedding_length", (uint)dim);
            writer.AddUInt32("gpt2.block_count", (uint)physicalLayers);
            writer.AddUInt32("gpt2.feed_forward_length", (uint)ffn);
            writer.AddUInt32("gpt2.attention.head_count", (uint)heads);
            writer.AddFloat32("gpt2.attention.layer_norm_epsilon", 1e-5f);
        }

        WriteTokenizer(writer, exportPieces, learnedMerges);

        // Capability metadata — what the mind carries, tagged on the weights.
        WriteCapabilityMetadata(writer, mind);

        // Identity metadata — travels with the runnable weights. Level names
        // follow llama.cpp's --reasoning-effort ladder (low, medium, high,
        // xhigh, max) so serving stacks can map them 1:1.
        writer.AddBool("cognify.thinking.enabled",
            mind.Modules.Any(m => m.Name == "thinking"));
        writer.AddString("cognify.thinking.level",
            EffortName(mind.Config.Thinking.Level));
        writer.AddString("cognify.thinking.ceiling",
            mind.Config.Thinking.Ceiling.ToString().ToLowerInvariant());
        writer.AddUInt32("cognify.thinking.budget",
            (uint)mind.Config.Thinking.TokensFor(mind.Config.Thinking.Level));
        writer.AddBool("cognify.reasoning.enabled",
            mind.Modules.Any(m => m.Name == "reasoning") && mind.Config.Reasoning.Enabled);
        writer.AddString("cognify.reasoning.level",
            EffortName(mind.Config.Reasoning.Level));
        writer.AddString("cognify.reasoning.ceiling",
            mind.Config.Reasoning.Ceiling.ToString().ToLowerInvariant());
        writer.AddUInt32("cognify.reasoning.budget",
            (uint)mind.Config.Reasoning.TokensFor(mind.Config.Reasoning.Level));

        // Recommended sampling profile — sized to the vocabulary. Tiny
        // word-level models degenerate into "what you is what you" loops at
        // hot temperatures with no repetition penalty, and have no learned
        // sense of when to stop, so the profile caps the reply and tames
        // the sampling. Serving stacks can read these keys instead of
        // guessing (Unsloth: set the same values in its sampling panel).
        var sampling = SamplingFor(vocabSize);
        writer.AddFloat32("cognify.sampling.temperature", sampling.Temperature);
        writer.AddFloat32("cognify.sampling.top_p", sampling.TopP);
        writer.AddUInt32("cognify.sampling.top_k", sampling.TopK);
        writer.AddFloat32("cognify.sampling.repeat_penalty", sampling.RepeatPenalty);
        writer.AddUInt32("cognify.sampling.max_tokens", sampling.MaxTokens);
        writer.AddUInt32("cognify.cycles", (uint)mind.CycleCount);
        // Loop Transformer provenance: the runtime runs ONE stack `loop`
        // times (weight-tied); the GGUF materializes layers × loop physical
        // blocks (an unrolled model computes exactly the same function, and
        // llama.cpp has no weight tying across blocks). `layers` records the
        // logical stack the weights came from.
        writer.AddUInt32("cognify.transformer.layers", (uint)layers);
        writer.AddUInt32("cognify.transformer.loop", (uint)loop);

        if (llamaArch)
        {
            // llama-family tensors: names and shapes exactly what llama.cpp's
            // llama loader expects. Matrices stay in the trained [out][in]
            // row-major layout — the GGUF ne order (in-dim fastest) reads the
            // same bytes, so no transpose is written.
            Add(new TensorSpec("token_embd.weight", wteData, wteShape));
            // The trained head is the token-embedding table itself (tied);
            // with TiedHead (default) llama.cpp reuses token_embd as the head
            // and we skip the redundant copy.
            if (!tiedHead)
                Add(new TensorSpec("output.weight", outputData.ToArray(), pieces.Count, embDim));
            for (int l = 0; l < physicalLayers; l++)
            {
                string p = $"{Prefix}l{l % layers}.";
                Add(new TensorSpec($"blk.{l}.attn_norm.weight", tensors[$"{p}ln1.g"].Data, dim));
                Add(new TensorSpec($"blk.{l}.attn_q.weight", tensors[$"{p}attn.wq"].Data,
                    tensors[$"{p}attn.wq"].Shape));                // [dim, dim]
                Add(new TensorSpec($"blk.{l}.attn_k.weight", tensors[$"{p}attn.wk"].Data,
                    tensors[$"{p}attn.wk"].Shape));                // [kv*headDim, dim]
                Add(new TensorSpec($"blk.{l}.attn_v.weight", tensors[$"{p}attn.wv"].Data,
                    tensors[$"{p}attn.wv"].Shape));
                Add(new TensorSpec($"blk.{l}.attn_output.weight", tensors[$"{p}attn.wo"].Data,
                    tensors[$"{p}attn.wo"].Shape));
                Add(new TensorSpec($"blk.{l}.ffn_norm.weight", tensors[$"{p}ln2.g"].Data, dim));
                Add(new TensorSpec($"blk.{l}.ffn_gate.weight", tensors[$"{p}ffn.w1"].Data,
                    tensors[$"{p}ffn.w1"].Shape));                 // [ff, dim]
                Add(new TensorSpec($"blk.{l}.ffn_up.weight", tensors[$"{p}ffn.w3"].Data,
                    tensors[$"{p}ffn.w3"].Shape));                 // [ff, dim]
                Add(new TensorSpec($"blk.{l}.ffn_down.weight", tensors[$"{p}ffn.w2"].Data,
                    tensors[$"{p}ffn.w2"].Shape));                 // [dim, ff]
            }
            Add(new TensorSpec("output_norm.weight", tensors[$"{Prefix}lnf.g"].Data, dim));
        }
        else
        {
            Add(new TensorSpec("token_embd.weight", wteData, wteShape));      // [V][D] input embeddings; word-mode exports duplicate rows for the bare spellings
            Add(new TensorSpec("output.weight", outputData.ToArray(), pieces.Count, embDim));   // [V][D] untied head: trained logits on the Ġ forms (see above)
            Add(new TensorSpec("position_embd.weight", wpeData, wpeShape));   // [C][D], interpolated when requested

            for (int l = 0; l < physicalLayers; l++)
            {
                // Unroll: physical layer l carries the weights of logical block
                // (l % layers) — every application of the looped stack becomes
                // its own block in the GGUF.
                string p = $"{Prefix}l{l % layers}.";
                Add(new TensorSpec($"blk.{l}.attn_norm.weight", tensors[$"{p}ln1.g"].Data, dim));
                Add(new TensorSpec($"blk.{l}.attn_norm.bias", tensors[$"{p}ln1.b"].Data, dim));
                Add(FuseQkv($"blk.{l}.attn_qkv.weight",
                    tensors[$"{p}attn.wq"], tensors[$"{p}attn.wk"], tensors[$"{p}attn.wv"]));
                Add(FuseQkvBias($"blk.{l}.attn_qkv.bias",
                    tensors[$"{p}attn.bq"], tensors[$"{p}attn.bk"], tensors[$"{p}attn.bv"]));
                Add(new TensorSpec($"blk.{l}.attn_output.weight", tensors[$"{p}attn.wo"].Data,
                    tensors[$"{p}attn.wo"].Shape));
                Add(new TensorSpec($"blk.{l}.attn_output.bias", tensors[$"{p}attn.bo"].Data,
                    tensors[$"{p}attn.bo"].Shape));
                Add(new TensorSpec($"blk.{l}.ffn_norm.weight", tensors[$"{p}ln2.g"].Data, dim));
                Add(new TensorSpec($"blk.{l}.ffn_norm.bias", tensors[$"{p}ln2.b"].Data, dim));
                Add(new TensorSpec($"blk.{l}.ffn_up.weight", tensors[$"{p}ffn.w1"].Data,
                    tensors[$"{p}ffn.w1"].Shape));                    // [ff, dim]
                Add(new TensorSpec($"blk.{l}.ffn_up.bias", tensors[$"{p}ffn.b1"].Data, ffn));
                Add(new TensorSpec($"blk.{l}.ffn_down.weight", tensors[$"{p}ffn.w2"].Data,
                    tensors[$"{p}ffn.w2"].Shape));                    // [dim, ff]
                Add(new TensorSpec($"blk.{l}.ffn_down.bias", tensors[$"{p}ffn.b2"].Data, dim));
            }

            Add(new TensorSpec("output_norm.weight", tensors[$"{Prefix}lnf.g"].Data, dim));
            Add(new TensorSpec("output_norm.bias", tensors[$"{Prefix}lnf.b"].Data, dim));
        }

        string fullPath = MindExporter.ResolveOutputFile(path,
            MindExporter.Sanitize(options.ModelName ?? mind.Name) + "-llamacpp", ".gguf");
        writer.Write(fullPath);

        // ---- post-write self-verification ---------------------------------
        // 1. Full GGUF round-trip: re-read the file and compare every tensor
        //    value against what we just wrote. A corrupt or misplaced payload
        //    (wrong offsets, bad alignment) fails HERE, not inside llama.cpp.
        var reader = new GgufReader(fullPath);
        foreach (var spec in written)
        {
            float[] back = reader.ReadTensor(spec.Name);
            if (back.Length != spec.Data.Length)
                throw new InvalidOperationException(
                    $"export self-check failed: '{spec.Name}' read back {back.Length} values (wrote {spec.Data.Length})");
            for (int i = 0; i < back.Length; i++)
                if (back[i] != spec.Data[i])
                    throw new InvalidOperationException(
                        $"export self-check failed: '{spec.Name}' value {i} read back {back[i]}, wrote {spec.Data[i]}");
        }

        // 2. llama.cpp conformance: hyperparameters, tensor names and shapes,
        //    tokenizer metadata — the exact checks the stock gpt2 loader does.
        var report = GgufDiagnostics.Inspect(fullPath);
        if (!report.LoadableByStockLlamaCpp || report.Issues.Count > 0)
            throw new InvalidOperationException(
                "export self-check failed: the produced GGUF would not load in stock llama.cpp — " +
                report.Render());

        int tensorCount = written.Count;
        // The head adds a tensor only when UNTIED (TiedHead omits it —
        // llama.cpp reuses token_embd as the output projection).
        int headTensors = llamaArch ? (tiedHead ? 0 : 1) : 1;
        int expected = llamaArch
            ? 2 + physicalLayers * 9 + headTensors   // token_embd + (untied head) + 9 per block + output_norm
            : 5 + physicalLayers * 12;               // token_embd + output (always untied) + position_embd + 12 per block + output_norm pair
        if (tensorCount != expected)
            throw new InvalidOperationException(
                $"export self-check failed: wrote {tensorCount} tensors, expected {expected}");
        return new LlamaCppGgufResult(fullPath, tensorCount, vocabSize, dim, heads,
            physicalLayers, context, ffn, new FileInfo(fullPath).Length);
    }

    /// <summary>
    /// Resamples the trained absolute position embeddings ([srcCtx][dim],
    /// row-major) onto [dstCtx][dim] by linear interpolation (pi-style):
    /// new position i reads trained position i*(src-1)/(dst-1), so the
    /// trained window stretches over the extended context and both end rows
    /// are preserved exactly.
    /// </summary>
    private static float[] InterpolatePositions(float[] trained, int srcCtx, int dstCtx, int dim)
    {
        // CAUTION: a naive pi-style rescale (i * (src-1)/(dst-1)) maps EVERY
        // serving position inside the trained window to source ~0.0x — at
        // 24→2048 the whole prompt shares near-position-0 embeddings, the
        // model loses token order and the served GGUF degrades into pool
        // loops (in-process it closes at P(</think>)≈0.99 — the weights were
        // fine, the positions were destroyed). The trained rows are
        // therefore kept VERBATIM: serving prompts only need positions
        // < the trained context for the protocol arcs; rows beyond it are
        // flat-extended from the last trained row.
        var result = new float[dstCtx * dim];
        int copy = Math.Min(srcCtx, dstCtx) * dim;
        Array.Copy(trained, result, copy);
        for (int i = Math.Min(srcCtx, dstCtx); i < dstCtx; i++)
            Array.Copy(trained, (srcCtx - 1) * dim, result, i * dim, dim);
        return result;
    }

    private static TensorSpec FuseQkv(string name, TensorSpec wq, TensorSpec wk, TensorSpec wv)
    {
        int rows = (int)wq.Shape[0], cols = (int)wq.Shape[1];
        var fused = new float[rows * 3 * cols];
        int o = 0;
        foreach (var part in new[] { wq, wk, wv })
        {
            if (part.Shape.Length != 2 || part.Shape[0] != rows || part.Shape[1] != cols)
                throw new InvalidOperationException($"cannot fuse QKV: shape mismatch on '{part.Name}'");
            Array.Copy(part.Data, 0, fused, o, part.Data.Length);
            o += part.Data.Length;
        }
        return new TensorSpec(name, fused, rows * 3, cols);
    }

    private static TensorSpec FuseQkvBias(string name, TensorSpec bq, TensorSpec bk, TensorSpec bv)
    {
        int n = (int)bq.Shape[0];
        var fused = new float[n * 3];
        int o = 0;
        foreach (var part in new[] { bq, bk, bv })
        {
            Array.Copy(part.Data, 0, fused, o, part.Data.Length);
            o += part.Data.Length;
        }
        return new TensorSpec(name, fused, n * 3);
    }

    /// <summary>
    /// Capability metadata — mirrors the MindBuilder switches. The registered
    /// module list IS the capability set (WithAudio/WithCode/WithTools/…
    /// attach modules at build time); llama.cpp ignores unknown keys, but any
    /// harness reading the file can see what the mind carries. Alongside it,
    /// <c>tokenizer.chat_template</c> gives llama-server <c>--jinja</c> /
    /// Unsloth a working chat format — the one capability key llama.cpp
    /// actually honors at request time.
    /// </summary>
    private static void WriteCapabilityMetadata(GgufWriter writer, Mind mind)
    {
        var modules = mind.Modules.Select(m => m.Name).ToList();
        bool Has(string module) => modules.Contains(module);

        var thinkingLevels = EffortLevels(mind.Config.Thinking.Ceiling);
        var thinking = new Dictionary<string, object?>
        {
            // Module presence is the truth — a mind built without WithThinking
            // has no thinking module regardless of option defaults.
            ["enabled"] = Has("thinking"),
            ["level"] = EffortName(mind.Config.Thinking.Level),
            ["ceiling"] = mind.Config.Thinking.Ceiling.ToString().ToLowerInvariant(),
            // The effort ladder this mind implements (lowest→highest, the
            // level names llama.cpp's --reasoning-effort expects) and the
            // token budget each level buys — clients can implement the
            // levels directly from /props.
            ["levels"] = thinkingLevels,
            ["budget"] = mind.Config.Thinking.TokensFor(mind.Config.Thinking.Level),
            ["budgets"] = BudgetLadder(mind.Config.Thinking.Ceiling,
                mind.Config.Thinking.TokensFor),
        };
        // Unsloth Studio scans the TEMPLATE TEXT for quoted level names and
        // unions every ladder it finds; a reasoning ceiling ABOVE the
        // thinking ceiling would advertise rungs the exported model cannot
        // honor (the GGUF holds frozen weights — the runtime reasoning loop
        // does not ship). The template manifest therefore clamps the
        // reasoning ladder and current level into the thinking ladder; the
        // KV keys above keep the true reasoning ceiling. Lower reasoning
        // ceilings stay honest (a subset union-adds nothing).
        var reasoningLevels = EffortLevels(mind.Config.Reasoning.Ceiling)
            .Where(l => thinkingLevels.Contains(l)).ToList();
        var reasoningLevel = thinkingLevels.Contains(EffortName(mind.Config.Reasoning.Level))
            ? EffortName(mind.Config.Reasoning.Level)
            : thinkingLevels[^1];
        var reasoning = new Dictionary<string, object?>
        {
            ["enabled"] = Has("reasoning") && mind.Config.Reasoning.Enabled,
            ["level"] = reasoningLevel,
            ["ceiling"] = mind.Config.Reasoning.Ceiling.ToString().ToLowerInvariant(),
            ["levels"] = reasoningLevels,
            ["budget"] = mind.Config.Reasoning.TokensFor(mind.Config.Reasoning.Level),
            ["budgets"] = BudgetLadder(mind.Config.Reasoning.Ceiling,
                    mind.Config.Reasoning.TokensFor)
                .Where(kv => thinkingLevels.Contains(kv.Key))
                .ToDictionary(kv => kv.Key, kv => kv.Value),
        };
        var capabilities = new Dictionary<string, object?>
        {
            ["reasoning"] = Has("reasoning"),
            ["memory"] = Has("memory"),
            ["emotions"] = Has("emotions"),
            ["personality"] = Has("personality"),
            ["goals"] = Has("goals"),
            ["audio"] = Has("audio"),
            ["vision"] = Has("vision"),
            ["code"] = Has("code"),
            ["embeddings"] = Has("embeddings"),
            ["multilingual"] = Has("multilingual"),
            ["self_learning"] = Has("learning"),
            ["media_generation"] = Has("generation"),
            ["tools"] = Has("tools"),
            ["web_search"] = mind.Config.Tools.AllowWebSearch,
            ["web_fetch"] = mind.Config.Tools.AutoFetchWeb,
        };
        var toolNames = mind.Tools?.Registry.All().Select(t => t.Name).ToList()
                        ?? new List<string>();

        writer.AddStringArray("cognify.modules", modules);
        foreach (var (cap, on) in capabilities)
            writer.AddBool($"cognify.{cap}.enabled", Convert.ToBoolean(on));
        if (toolNames.Count > 0)
        {
            writer.AddUInt32("cognify.tools.count", (uint)toolNames.Count);
            writer.AddStringArray("cognify.tools.names", toolNames);
        }
        if (!string.IsNullOrEmpty(mind.Config.Description))
            writer.AddString("cognify.description", mind.Config.Description);

        // The manifest also rides inside the chat template as a Jinja `set`
        // (renders no output): llama-server exposes the template via
        // GET /props, so any client — cognify-chat.html, an agent harness,
        // Unsloth-style UIs — can read what this mind carries and gray out
        // what is missing. Single source of truth with the KV keys above.
        var manifest = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["version"] = 1,
            ["description"] = mind.Config.Description ?? string.Empty,
            ["thinking"] = thinking,
            ["reasoning"] = reasoning,
            ["capabilities"] = capabilities,
            ["tools"] = new Dictionary<string, object?>
            {
                ["enabled"] = Convert.ToBoolean(capabilities["tools"]),
                ["count"] = toolNames.Count,
                ["names"] = toolNames,
            },
        });
        // The template itself is GENERATED from the mind's live state (see
        // Mind.GenerateChatTemplate) and self-verified against the built-in
        // engine before it ships: a template that cannot render the mind's
        // own format never reaches a GGUF.
        var template = mind.GenerateChatTemplate(manifest.Replace("'", "\\u0027"));
        ChatTemplateGenerator.VerifyExportedTemplate(template,
            Convert.ToBoolean(thinking["enabled"]),
            mind.NeuralLanguageModel.Config.Tokenizer == Cognify.Learning.ModelTokenizer.Word);
        writer.AddString("cognify.chat_template.generator", ChatTemplateMeta.Generator);
        writer.AddString("tokenizer.chat_template", template);
    }

    // ---- effort ladders (llama.cpp-aligned) ---------------------------------

    /// <summary>
    /// The level name llama.cpp's <c>--reasoning-effort</c> ladder uses for
    /// this level: low, medium, high, xhigh (VeryHigh), max. Cognify's
    /// thinking and reasoning levels map 1:1 onto it, so a client can pass
    /// the exported level straight to <c>--reasoning-effort</c>.
    /// </summary>
    internal static string EffortName(ThinkingLevel level) => level switch
    {
        ThinkingLevel.Low => "low",
        ThinkingLevel.Medium => "medium",
        ThinkingLevel.High => "high",
        ThinkingLevel.VeryHigh => "xhigh",
        _ => "max"
    };

    /// <summary>
    /// The effort levels this mind implements, lowest→highest, cut at the
    /// ceiling — the same shape as llama.cpp's
    /// <c>chat_template_caps.reasoning_effort_levels</c> in GET /props.
    /// </summary>
    internal static List<string> EffortLevels(ThinkingCeiling ceiling)
    {
        var levels = new List<string>();
        foreach (ThinkingLevel level in Enum.GetValues<ThinkingLevel>())
        {
            if (level > ceiling.MaxLevel()) break;
            levels.Add(EffortName(level));
        }
        return levels;
    }

    /// <summary>
    /// The token budget each implemented level buys — the ladder a client
    /// needs to reproduce the mind's effort levels with
    /// <c>--reasoning-budget</c> semantics (N>0 = token cap per cycle).
    /// </summary>
    internal static Dictionary<string, int> BudgetLadder(ThinkingCeiling ceiling,
        Func<ThinkingLevel, int> tokensFor)
    {
        var ladder = new Dictionary<string, int>();
        foreach (ThinkingLevel level in Enum.GetValues<ThinkingLevel>())
        {
            if (level > ceiling.MaxLevel()) break;
            ladder[EffortName(level)] = tokensFor(level);
        }
        return ladder;
    }

    /// <summary>
    /// The level name llama.cpp's <c>--reasoning-effort</c> ladder uses for
    /// this <see cref="ReasoningLevel"/> — identical rungs to the thinking
    /// mapping (low, medium, high, xhigh for VeryHigh, max).
    /// </summary>
    internal static string EffortName(ReasoningLevel level) => level switch
    {
        ReasoningLevel.Low => "low",
        ReasoningLevel.Medium => "medium",
        ReasoningLevel.High => "high",
        ReasoningLevel.VeryHigh => "xhigh",
        _ => "max"
    };

    /// <summary>
    /// The reasoning effort levels this mind implements, lowest→highest, cut
    /// at the reasoning ceiling — llama.cpp's
    /// <c>chat_template_caps.reasoning_effort_levels</c> shape.
    /// </summary>
    internal static List<string> EffortLevels(ReasoningCeiling ceiling)
    {
        var levels = new List<string>();
        foreach (ReasoningLevel level in Enum.GetValues<ReasoningLevel>())
        {
            if (level > ceiling.MaxLevel()) break;
            levels.Add(EffortName(level));
        }
        return levels;
    }

    /// <summary>
    /// The reasoning token budget each implemented level buys — the ladder a
    /// client needs to reproduce the mind's effort levels with
    /// <c>--reasoning-budget</c> semantics (N>0 = token cap per cycle).
    /// </summary>
    internal static Dictionary<string, int> BudgetLadder(ReasoningCeiling ceiling,
        Func<ReasoningLevel, int> tokensFor)
    {
        var ladder = new Dictionary<string, int>();
        foreach (ReasoningLevel level in Enum.GetValues<ReasoningLevel>())
        {
            if (level > ceiling.MaxLevel()) break;
            ladder[EffortName(level)] = tokensFor(level);
        }
        return ladder;
    }

    /// <summary>A serving-stack sampling profile shipped as GGUF metadata.</summary>
    internal sealed record SamplingProfile(
        float Temperature, float TopP, uint TopK, float RepeatPenalty, uint MaxTokens);

    /// <summary>
    /// The sampling settings this model needs to produce clean output —
    /// sized to the vocabulary, because a word-level model trained on a
    /// small corpus degenerates into "what you is what you" loops at hot
    /// temperatures with no repetition penalty, and has no learned sense of
    /// when to stop:
    /// <list type="bullet">
    /// <item>&lt; 1k vocab pieces (greeting / toy scale): temp 0.7, repeat penalty 1.20, 128 max tokens.</item>
    /// <item>&lt; 32k pieces (small chat model): temp 0.7, repeat penalty 1.15, 256 max tokens.</item>
    /// <item>anything bigger: temp 0.8, repeat penalty 1.10, 512 max tokens.</item>
    /// </list>
    /// Top-k 40 / top-p 0.9 everywhere — wide enough for variety, narrow
    /// enough to keep the sampling out of the long tail. Emitted as
    /// <c>cognify.sampling.*</c> GGUF metadata so a serving stack can adopt
    /// the profile instead of guessing.
    /// </summary>
    internal static SamplingProfile SamplingFor(int vocabSize) => vocabSize switch
    {
        < 1_000 => new SamplingProfile(0.7f, 0.9f, 40, 1.20f, 128),
        < 32_768 => new SamplingProfile(0.7f, 0.9f, 40, 1.15f, 256),
        _ => new SamplingProfile(0.8f, 0.9f, 40, 1.10f, 512)
    };

    // ---- tokenizer ---------------------------------------------------------

    /// <summary>
    /// Writes the tokenizer.ggml metadata set: tokens in GPT-2 byte-unicode
    /// form (spaces become Ġ — the convention llama.cpp and transformers both
    /// decode), per-token types, special-token ids, and the LEARNED BPE merge
    /// ranks that re-assemble every vocabulary word so prompt encoding reaches
    /// the word ids the model was trained with (see <see cref="LearnBpeMerges"/>).
    /// </summary>
    private static void WriteTokenizer(GgufWriter writer, IReadOnlyList<string> pieces,
        IReadOnlyList<string> merges)
    {
        // pieces arrive FINAL: byte-unicode encoded, with the bare + Ġ
        // duplicate spellings already applied for word-tokenizer minds, plus
        // the byte alphabet and learned intermediates appended with zero rows.
        // merges arrive in learned (rank) order.
        var types = new List<int>(pieces.Count);
        foreach (var piece in pieces)
        {
            // <think> is a CONTROL token like <eos>: llama.cpp matches
            // specials by exact string before the GPT-2 pre-tokenizer runs,
            // which is what keeps a rendered cue's <think> intact (as normal
            // pieces the regex shreds the tag). </think> however must stay
            // NORMAL: the server's sampler refuses to emit CONTROL tokens,
            // so a control-typed close marker can never be generated — the
            // model wants it (top-1, ~0.77 probability at the thought-close
            // decision) and the sampler silently drops it. Prompts never
            // contain </think> in the think protocol, so input matching is
            // irrelevant for it; detokenization is type-independent, and the
            // reasoning parser splits the generated TEXT on the literal
            // "</think>" either way.
            bool special = piece is "<pad>" or "<unk>" or "<bos>" or "<eos>"
                or "<think>";
            types.Add(!special ? TokenNormal
                : piece == "<unk>" ? TokenUnknown : TokenControl);
        }

        writer.AddString("tokenizer.ggml.model", "gpt2");
        writer.AddString("tokenizer.ggml.pre", "default");
        writer.AddValue("tokenizer.ggml.tokens", GgufValueType.Array, pieces);
        writer.AddValue("tokenizer.ggml.token_type", GgufValueType.Array, types);
        writer.AddValue("tokenizer.ggml.merges", GgufValueType.Array, merges);
        writer.AddUInt32("tokenizer.ggml.bos_token_id", 2);
        writer.AddUInt32("tokenizer.ggml.eos_token_id", 3);
        writer.AddUInt32("tokenizer.ggml.unknown_token_id", 1);
        writer.AddUInt32("tokenizer.ggml.padding_token_id", 0);
        writer.AddBool("tokenizer.ggml.add_bos_token", false);
        writer.AddBool("tokenizer.ggml.add_eos_token", false);
    }

    /// <summary>
    /// Learns the BPE merge order the way real tokenizers train: every
    /// exported word piece (both spellings, as independent documents) starts
    /// as its single characters; each round the globally most frequent
    /// adjacent pair merges everywhere it occurs (ties broken deterministically
    /// by first appearance), and the merged symbol becomes an intermediate
    /// piece. The learned order is EXACTLY what greedy rank-based BPE in
    /// llama.cpp replays — the training merge sequence for a word is its
    /// greedy rank order restricted to that word — so every word composes
    /// back to its trained id by construction, including words with repeated
    /// substrings ("woodwork" composes through "wood"+"work", not a prefix
    /// chain). A prefix-chain emission cannot guarantee this: a competing
    /// pair from another word (the "wo" of "work" inside "woodwork") fires
    /// first under greedy ranking and leaves the word fragmented.
    /// Returns the ordered merge keys ("left right") and every multi-character
    /// product the merges create (the export appends them to the vocabulary
    /// with zero embedding rows). A final greedy simulation over every
    /// document guards the guarantee: any piece that fails to re-assemble
    /// aborts the export.
    /// </summary>
    internal static (List<string> Merges, List<string> Products) LearnBpeMerges(IReadOnlyList<string> docs)
    {
        var symbolizations = docs
            .Select(d => new List<string>(d.Select(c => c.ToString())))
            .ToList();
        var merges = new List<string>();
        var products = new List<string>();
        while (true)
        {
            // Count adjacent pairs across all documents (frequency order, the
            // same objective real BPE training optimizes).
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            int firstSeen = 0;
            var orderSeen = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var syms in symbolizations)
            {
                for (int i = 0; i + 1 < syms.Count; i++)
                {
                    var key = syms[i] + " " + syms[i + 1];
                    counts.TryGetValue(key, out int c);
                    counts[key] = c + 1;
                    if (!orderSeen.ContainsKey(key)) orderSeen[key] = firstSeen;
                    firstSeen++;
                }
            }
            if (counts.Count == 0) break;   // every document is a single symbol

            string best = "";
            int bestCount = 0, bestOrder = int.MaxValue;
            foreach (var (key, count) in counts)
            {
                if (count > bestCount || (count == bestCount && orderSeen[key] < bestOrder))
                {
                    best = key;
                    bestCount = count;
                    bestOrder = orderSeen[key];
                }
            }

            var parts = best.Split(' ', 2);
            string merged = parts[0] + parts[1];
            merges.Add(best);
            products.Add(merged);
            // Merge every (non-overlapping, leftmost-first) occurrence.
            foreach (var syms in symbolizations)
            {
                for (int i = 0; i + 1 < syms.Count; i++)
                {
                    if (syms[i] == parts[0] && syms[i + 1] == parts[1])
                    {
                        syms[i] = merged;
                        syms.RemoveAt(i + 1);
                    }
                }
            }
        }

        // Gate: greedy replay must re-assemble every document exactly.
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < merges.Count; i++) rank[merges[i]] = i;
        foreach (var doc in docs)
        {
            if (!SimulateBpe(doc, rank, out var applied))
                throw new InvalidOperationException(
                    $"learned BPE merge order cannot compose the vocabulary piece '{doc}' " +
                    "under greedy llama.cpp BPE — the exported tokenizer would fragment " +
                    "prompts into untrained ids. " +
                    $"applied=[{string.Join(", ", applied)}]");
        }
        return (merges, products);
    }

    /// <summary>Greedy rank-based BPE over a piece's own characters (one
    /// merge per round, lowest rank wins, exactly llama.cpp's loop). Returns
    /// true when the piece re-assembles to itself; <paramref name="applied"/>
    /// receives the merge keys in application order.</summary>
    private static bool SimulateBpe(string piece, Dictionary<string, int> rank, out List<string> applied)
    {
        var syms = new List<string>(piece.Select(c => c.ToString()));
        applied = new List<string>();
        while (syms.Count > 1)
        {
            int best = int.MaxValue;
            int bestIdx = -1;
            for (int i = 0; i + 1 < syms.Count; i++)
            {
                if (rank.TryGetValue(syms[i] + " " + syms[i + 1], out int r) && r < best)
                {
                    best = r;
                    bestIdx = i;
                }
            }
            if (bestIdx < 0) break;
            applied.Add(syms[bestIdx] + " " + syms[bestIdx + 1]);
            syms[bestIdx] += syms[bestIdx + 1];
            syms.RemoveAt(bestIdx + 1);
        }
        return syms.Count == 1 && syms[0] == piece;
    }

    /// <summary>How a piece's output-head row is scaled in the exported
    /// GGUF: GForm pieces carry the full trained logit (they detokenize with
    /// their leading space), Special pieces are squashed except &lt;eos&gt;
    /// (the model must end replies), Bare twins are squashed away, and
    /// Untrained bytes/intermediates get zero rows.</summary>
    private enum OutputRowKind { Special, GForm, Bare, Untrained }

    /// <summary>Output-head scale for pieces that must not win sampling
    /// (bare twins, pad/unk/bos): small enough to sit under every trained
    /// word, positive enough to never flip a wrong word's logit sign.</summary>
    private const float SquashScale = 0.05f;

    /// <summary>GPT-2 byte-unicode encoder: UTF-8 bytes → the printable
    /// characters llama.cpp expects; spaces become Ġ (U+0120).
    /// <paramref name="leadingSpace"/> prepends one synthetic Ġ for vocabulary
    /// words stored without spaces (skipped when the text already starts
    /// with one).</summary>
    internal static string ByteEncode(string text, bool leadingSpace)
    {
        var map = ByteMap();
        if (leadingSpace && !text.StartsWith(" ", StringComparison.Ordinal))
            text = " " + text;
        var source = Encoding.UTF8.GetBytes(text);
        var sb = new StringBuilder(source.Length);
        foreach (var b in source) sb.Append(map[b]);
        return sb.ToString();
    }

    private static string[]? _byteMap;

    private static string[] ByteMap()
    {
        if (_byteMap is not null) return _byteMap;
        var map = new string[256];
        int n = 0;
        for (int b = 0; b < 256; b++)
        {
            bool printable = (b >= 33 && b <= 126) || (b >= 161 && b <= 172) || (b >= 174 && b <= 255);
            map[b] = printable ? ((char)b).ToString() : new string((char)(256 + n++), 1);
        }
        _byteMap = map;
        return map;
    }
}
