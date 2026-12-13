using System.Text.Json;
using Cognify.Core;
using Cognify.Export;
using Cognify.Learning;
using Xunit;

namespace Cognify.Tests;

/// <summary>
/// Tests for optional capability toggling (MindBuilder.Without, minimal builds,
/// runtime DetachModule) and the Cognify.Export namespace (GGUF v3, safetensors,
/// tokenizer.json, llama.cpp config bundle).
/// </summary>
public class ExportTests : IDisposable
{
    private readonly string _dir;

    public ExportTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"cognify-export-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    // ------------------------------------------------------------------
    // Test minds
    // ------------------------------------------------------------------

    /// <summary>The exact minimal build from the feature request.</summary>
    private static Mind MinimalMind() =>
        MindBuilder.Create("ExampleAI")
            .WithThinking()
            .WithSelfLearning()
            .WithMemory()
            .Build();

    /// <summary>A rich mind with taught facts and feedback (produces non-trivial exports).</summary>
    private static Mind TrainedMind()
    {
        var mind = MindBuilder.Create("Yume")
            .Describe("A warm, curious companion AI.")
            .WithPersonality(p => p.Traits(openness: 0.9, extraversion: 0.75))
            .WithEmotions(e => e.Intensity(0.85))
            .WithReasoning()
            .WithThinking()
            .WithSelfLearning(l => l.Rate(0.12))
            .WithMemory()
            .WithGoals(g => g.AddGoal("make the user smile", 0.9, "kindness"))
            .Build();

        mind.Process(Stimulus.Text("My name is Alex.", intensity: 0.9));
        mind.Process(Stimulus.Text("Birds are animals. Animals are living things."));
        mind.Process(Stimulus.Text("The sky is blue."));
        mind.Reinforce(0.8);
        mind.Reinforce(-0.2);
        return mind;
    }

    // ------------------------------------------------------------------
    // Capability toggling
    // ------------------------------------------------------------------

    [Fact]
    public void Minimal_build_attaches_only_requested_modules()
    {
        using var mind = MinimalMind();

        Assert.True(mind.HasModule<Cognify.Thinking.ThinkingModule>());
        Assert.True(mind.HasModule<SelfLearningModule>());
        Assert.True(mind.HasModule<Memory.MemoryModule>());

        Assert.False(mind.HasModule<Cognify.Audio.AudioModule>());
        Assert.False(mind.HasModule<Cognify.Tools.ToolModule>());
        Assert.False(mind.HasModule<Cognify.Perception.VisionModule>());
        Assert.False(mind.HasModule<Cognify.Code.CodeModule>());
        Assert.False(mind.HasModule<Cognify.Emotions.EmotionModule>());
        Assert.False(mind.HasModule<Cognify.Reasoning.ReasoningModule>());
        Assert.False(mind.HasModule<Cognify.Generation.MediaGenerationModule>());
        Assert.False(mind.HasModule<Cognify.Embeddings.EmbeddingModule>());
        Assert.False(mind.HasModule<Cognify.Multilingual.MultilingualModule>());
        Assert.Equal(4, mind.Modules.Count); // thinking + learning + self-improvement + memory
    }

    [Fact]
    public void Minimal_mind_processes_stimuli_without_other_modules()
    {
        using var mind = MinimalMind();
        var reply = mind.Process("hello world");
        Assert.False(string.IsNullOrWhiteSpace(reply.Content));

        var question = mind.Ask("how are you today?");
        Assert.False(string.IsNullOrWhiteSpace(question.Content));

        mind.Reinforce(0.5); // learning works standalone
        Assert.True(mind.Module<SelfLearningModule>()!.Stats.TrainingSteps >= 0);
    }

    [Fact]
    public void Without_removes_previously_enabled_capabilities()
    {
        using var mind = MindBuilder.Create("Slim")
            .WithAllModules()
            .Without("audio", "tools", "generation", "code")
            .Build();

        Assert.False(mind.HasModule<Cognify.Audio.AudioModule>());
        Assert.False(mind.HasModule<Cognify.Tools.ToolModule>());
        Assert.False(mind.HasModule<Cognify.Generation.MediaGenerationModule>());
        Assert.False(mind.HasModule<Cognify.Code.CodeModule>());

        // Everything else stays attached.
        Assert.True(mind.HasModule<Cognify.Thinking.ThinkingModule>());
        Assert.True(mind.HasModule<Cognify.Reasoning.ReasoningModule>());
        Assert.True(mind.HasModule<Cognify.Emotions.EmotionModule>());
        Assert.True(mind.HasModule<Cognify.Perception.VisionModule>());
        Assert.Equal(19 - 4 + 1, mind.Modules.Count); // capabilities minus removed + self-improvement (rides on learning)
    }

    [Fact]
    public void Without_is_case_insensitive_and_chainable()
    {
        using var mind = MindBuilder.Create("Case")
            .WithAllModules()
            .Without("AUDIO").Without("Tools ")
            .Build();

        Assert.False(mind.HasModule<Cognify.Audio.AudioModule>());
        Assert.False(mind.HasModule<Cognify.Tools.ToolModule>());
    }

    [Fact]
    public void Without_unknown_capability_throws()
    {
        var builder = MindBuilder.Create("X").WithThinking();
        Assert.Throws<MindConfigurationException>(() => builder.Without("smell"));
    }

    [Fact]
    public void Without_empty_list_throws()
    {
        var builder = MindBuilder.Create("X").WithThinking();
        Assert.Throws<MindConfigurationException>(() => builder.Without());
    }

    [Fact]
    public void Runtime_detach_module_removes_capability()
    {
        using var mind = MindBuilder.Create("Detacher")
            .WithThinking()
            .WithMemory()
            .Build();

        Assert.True(mind.DetachModule<Memory.MemoryModule>());
        Assert.False(mind.HasModule<Memory.MemoryModule>());
        Assert.True(mind.HasModule<Cognify.Thinking.ThinkingModule>());

        // Still functional after detach.
        var reply = mind.Process("still alive?");
        Assert.False(string.IsNullOrWhiteSpace(reply.Content));
    }

    // ------------------------------------------------------------------
    // GGUF v3
    // ------------------------------------------------------------------

    [Fact]
    public void Gguf_file_has_valid_spec_header()
    {
        using var mind = TrainedMind();
        string path = Path.Combine(_dir, "yume.gguf");
        MindExporter.ExportGguf(mind, path);

        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length > 64);

        // Magic "GGUF" as u32 LE = 0x46554747.
        uint magic = BitConverter.ToUInt32(bytes, 0);
        Assert.Equal(0x46554747u, magic);
        Assert.Equal((byte)0x47, bytes[0]); // 'G'
        Assert.Equal((byte)0x47, bytes[1]); // 'G'
        Assert.Equal((byte)0x55, bytes[2]); // 'U'
        Assert.Equal((byte)0x46, bytes[3]); // 'F'

        uint version = BitConverter.ToUInt32(bytes, 4);
        Assert.Equal(3u, version);
    }

    [Fact]
    public void Gguf_walk_returns_all_kvs_and_tensors_with_aligned_offsets()
    {
        using var mind = TrainedMind();
        string path = Path.Combine(_dir, "yume.gguf");
        MindExporter.ExportGguf(mind, path);

        // Verify with the strict in-library reader (the same checks llama.cpp
        // performs on load: relative aligned offsets, data inside the file).
        var gguf = new GgufReader(path);

        Assert.Equal(6, gguf.Tensors.Count); // w1, b1, w2, b2, q_values, q_counts
        Assert.True(gguf.Metadata.Count >= 10);

        long next = 0;
        foreach (var info in gguf.Tensors)
        {
            Assert.Equal(GgmlType.F32, info.GgmlType);
            Assert.True(info.Offset >= next,
                $"Tensor '{info.Name}' offset {info.Offset} overlaps previous tensor (expected >= {next}).");
            Assert.Equal(0, info.Offset % 32);   // every tensor start is 32-byte aligned (GGUF spec)
            next = info.Offset + info.ByteLength;
        }

        // Offsets are RELATIVE to the data section — the last tensor's end
        // must land inside the file (absolute offsets would run past it).
        Assert.True(gguf.DataStart + next <= new FileInfo(path).Length);
    }

    [Fact]
    public void Gguf_tensor_values_match_live_network()
    {
        using var mind = TrainedMind();
        var net = mind.Module<SelfLearningModule>()!.Net;

        string path = Path.Combine(_dir, "yume.gguf");
        MindExporter.ExportGguf(mind, path);

        var gguf = new GgufReader(path);
        var info = gguf.Tensors.Single(t => t.Name == "cognify.net.w1");

        // Logical shape, outer first — [Hidden, In] exactly like the live net.
        Assert.Equal(new long[] { net.HiddenDim, net.InputDim }, info.Shape);
        var data = gguf.ReadTensor("cognify.net.w1");
        Assert.Equal(net.GetW1().SelectMany(r => r).Select(v => (float)v), data);
    }

    [Fact]
    public void Gguf_metadata_carries_mind_identity()
    {
        using var mind = TrainedMind();
        string path = Path.Combine(_dir, "yume.gguf");
        MindExporter.ExportGguf(mind, path);

        var kvs = ParseGgufMetadata(path);
        Assert.Equal("cognify", kvs["general.architecture"]);
        Assert.Equal("yume", kvs["general.name"]);
        Assert.Equal(32u, kvs["general.alignment"]);
        Assert.Contains("cognify.personality.openness", kvs.Keys);
    }

    [Fact]
    public void Gguf_export_works_for_minimal_mind()
    {
        using var mind = MinimalMind();
        string path = Path.Combine(_dir, "example.gguf");
        MindExporter.ExportGguf(mind, path);

        // Minimal mind still carries learning (thinking + learning + memory),
        // so its 4 MicroNet tensors (w1, b1, w2, b2) must be present.
        var gguf = new GgufReader(path);
        Assert.Equal(4, gguf.Tensors.Count);
    }

    [Fact]
    public void Gguf_export_into_existing_directory_writes_default_file_inside()
    {
        using var mind = MinimalMind();          // "ExampleAI" sanitizes to "exampleai"
        string target = Path.Combine(_dir, "export-folder");
        Directory.CreateDirectory(target);

        MindExporter.ExportGguf(mind, target);   // a DIRECTORY, not a .gguf path

        string expected = Path.Combine(target, "exampleai.gguf");
        Assert.True(File.Exists(expected), $"expected {expected} to exist");
        var gguf = new GgufReader(expected);
        Assert.Equal("exampleai", gguf.Metadata["general.name"].AsString());
    }

    [Fact]
    public void Gguf_export_creates_missing_parent_folders()
    {
        using var mind = MinimalMind();
        string path = Path.Combine(_dir, "does", "not", "exist", "yet.gguf");

        MindExporter.ExportGguf(mind, path);

        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Safetensors_export_into_existing_directory_writes_default_file_inside()
    {
        using var mind = MinimalMind();
        string target = Path.Combine(_dir, "st-folder");
        Directory.CreateDirectory(target);

        MindExporter.ExportSafetensors(mind, target);

        Assert.True(File.Exists(Path.Combine(target, "exampleai.safetensors")));
    }

    [Fact]
    public void LlamaCpp_export_into_existing_directory_writes_default_file_inside()
    {
        using var mind = TrainedMind();
        mind.TrainDeepModel(1);
        string target = Path.Combine(_dir, "llamacpp-folder");
        Directory.CreateDirectory(target);

        var result = MindExporter.ExportGgufForLlamaCpp(mind, target);

        string expected = Path.Combine(target, "yume-llamacpp.gguf");
        Assert.True(File.Exists(expected), $"expected {expected} to exist");
        Assert.Equal(expected, result.Path);
    }

    [Fact]
    public void LlamaCppGguf_requires_trained_transformer()
    {
        using var mind = MinimalMind();
        string path = Path.Combine(_dir, "x.gguf");
        var ex = Assert.Throws<InvalidOperationException>(
            () => MindExporter.ExportGgufForLlamaCpp(mind, path));
        Assert.Contains("not trained", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("TrainDeepModel", ex.Message);   // the fix it actually needs
    }

    [Fact]
    public void Small_corpus_needs_explicit_TrainDeepModel_before_llamacpp_export()
    {
        using var mind = MinimalMind();
        string corpus = Path.Combine(_dir, "tiny.txt");
        File.WriteAllLines(corpus,
            new[] { "Fino is friendly.", "Fino likes code.", "The sky is blue." });

        mind.TrainFile(corpus);   // feeds facts + the training buffer…
        Assert.False(mind.NeuralLanguageModel.IsTrained,
            "a 3-line corpus is far below the auto-train threshold (~600 tokens)");

        mind.TrainDeepModel(1);   // …the explicit deep pass is what trains the transformer
        Assert.True(mind.NeuralLanguageModel.IsTrained);
    }

    [Fact]
    public void LlamaCppGguf_can_extend_context_with_position_interpolation()
    {
        using var mind = TrainedMind();
        mind.TrainDeepModel(1);
        var cfg = mind.NeuralLanguageModel.Config;
        int trainedCtx = cfg.ContextLen, dim = cfg.Dim;

        string path = Path.Combine(_dir, "extended.gguf");
        var result = MindExporter.ExportGgufForLlamaCpp(mind, path,
            new ExportOptions { LlamaCppContextLength = 64 });
        Assert.Equal(64, result.ContextLength);

        var gguf = new GgufReader(path);
        Assert.Equal((uint)64, gguf.Metadata["gpt2.context_length"].AsUInt32());

        var wpe = gguf.ReadTensor("position_embd.weight");
        Assert.Equal(64 * dim, wpe.Length);

        // pi interpolation: new position i reads trained position i*(C-1)/63 —
        // so the first row is untouched and the last new row equals the last
        // trained row.
        var trainedWpe = MindExporter.ExtractTensors(mind)
            .First(t => t.Name == "cognify.transformer.wpe");
        for (int d = 0; d < dim; d++)
        {
            Assert.Equal(trainedWpe.Data[d], wpe[d]);
            Assert.Equal(trainedWpe.Data[(trainedCtx - 1) * dim + d], wpe[63 * dim + d]);
        }
    }

    [Fact]
    public void LlamaCppGguf_rejects_context_below_the_trained_window()
    {
        using var mind = TrainedMind();
        mind.TrainDeepModel(1);
        int trainedCtx = mind.NeuralLanguageModel.Config.ContextLen;

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            MindExporter.ExportGgufForLlamaCpp(mind, Path.Combine(_dir, "shrink.gguf"),
                new ExportOptions { LlamaCppContextLength = trainedCtx - 1 }));
        Assert.Contains("trained context", ex.Message);
    }

    [Fact]
    public void LlamaCppGguf_writes_full_capability_metadata_and_chat_template()
    {
        using var mind = MindBuilder.Create("Kiro")
            .Describe("A capability-check mind.")
            .WithReasoning()
            .WithThinking()
            .WithMemory()
            .WithEmotions()
            .WithPersonality(p => p.Traits(openness: 0.8))
            .WithGoals(g => g.AddGoal("help the user", 0.9, "kindness"))
            .WithAudio()
            .WithCode()
            .WithTools()
            .WithWebSearch()
            .WithAutoWebFetch()
            .Build();

        string corpus = Path.Combine(_dir, "kiro.txt");
        File.WriteAllLines(corpus, new[] { "Kiro is friendly.", "Kiro likes code.", "The sky is blue." });
        mind.TrainFile(corpus);   // feed the buffer — TrainDeepModel needs tokens to chew
        mind.TrainDeepModel(1);

        string path = Path.Combine(_dir, "kiro.gguf");
        MindExporter.ExportGgufForLlamaCpp(mind, path);

        var gguf = new GgufReader(path);

        // The registered module list IS the capability set.
        var modules = gguf.Metadata["cognify.modules"].AsStringArray();
        Assert.Contains("audio", modules);
        Assert.Contains("code", modules);
        Assert.Contains("tools", modules);
        Assert.Contains("reasoning", modules);
        Assert.DoesNotContain("vision", modules);

        Assert.True(gguf.Metadata["cognify.audio.enabled"].AsBool());
        Assert.True(gguf.Metadata["cognify.code.enabled"].AsBool());
        Assert.True(gguf.Metadata["cognify.tools.enabled"].AsBool());
        Assert.True(gguf.Metadata["cognify.reasoning.enabled"].AsBool());
        Assert.True(gguf.Metadata["cognify.web_search.enabled"].AsBool());
        Assert.True(gguf.Metadata["cognify.web_fetch.enabled"].AsBool());
        Assert.False(gguf.Metadata["cognify.vision.enabled"].AsBool());
        Assert.Equal("A capability-check mind.", gguf.Metadata["cognify.description"].AsString());

        Assert.True(gguf.Metadata["cognify.tools.count"].AsUInt32() >= 3); // built-ins: clock, calculator, text-stats
        Assert.Contains("clock", gguf.Metadata["cognify.tools.names"].AsStringArray());

        var template = gguf.Metadata["tokenizer.chat_template"].AsString();
        Assert.Contains("tools | tojson", template);
        Assert.Contains("enable_thinking", template);        // Qwen3-style kwarg honored
        Assert.Contains("assistant thought<think>", template); // thinking mind's cue (word tokenizer: no punctuation)

        // The capability manifest rides inside the template (a Jinja set, no
        // render output) and agrees with the KV metadata.
        var m = System.Text.RegularExpressions.Regex.Match(
            template, @"cognify_manifest = '(.*?)' %\}");
        Assert.True(m.Success);
        using var doc = JsonDocument.Parse(m.Groups[1].Value.Replace("\\u0027", "'"));
        var caps = doc.RootElement.GetProperty("capabilities");
        Assert.True(caps.GetProperty("audio").GetBoolean());
        Assert.False(caps.GetProperty("vision").GetBoolean());
        Assert.True(caps.GetProperty("tools").GetBoolean());
        bool hasClock = false;
        foreach (var n in doc.RootElement.GetProperty("tools").GetProperty("names").EnumerateArray())
            if (n.GetString() == "clock") hasClock = true;
        Assert.True(hasClock);
        Assert.Equal(gguf.Metadata["cognify.thinking.level"].AsString(),
            doc.RootElement.GetProperty("thinking").GetProperty("level").GetString());
    }

    [Fact]
    public void LlamaCppGguf_chat_template_reflects_thinking_switch()
    {
        using var mind = MindBuilder.Create("Mute").WithThinking(enabled: false).Build();
        string corpus = Path.Combine(_dir, "mute.txt");
        File.WriteAllLines(corpus, new[] { "Mute is quiet.", "Mute likes code.", "The sky is blue." });
        mind.TrainFile(corpus);
        mind.TrainDeepModel(1);

        string path = Path.Combine(_dir, "mute.gguf");
        MindExporter.ExportGgufForLlamaCpp(mind, path);

        var gguf = new GgufReader(path);
        Assert.False(gguf.Metadata["cognify.thinking.enabled"].AsBool());
        var template = gguf.Metadata["tokenizer.chat_template"].AsString();
        Assert.DoesNotContain("thought:", template);         // no cue — this mind cannot think
        Assert.EndsWith("assistant", template);
        Assert.Contains("cognify_manifest", template);
    }

    [Fact]
    public void LlamaCppGguf_uses_gpt2_architecture_and_exact_llama_cpp_tensor_set()
    {
        using var mind = TrainedMind();
        mind.TrainDeepModel(1);
        Assert.True(mind.NeuralLanguageModel.IsTrained);

        string path = Path.Combine(_dir, "yume-llamacpp.gguf");
        var result = MindExporter.ExportGgufForLlamaCpp(mind, path);

        var cfg = mind.NeuralLanguageModel.Config;
        Assert.Equal(3 + cfg.Layers * 12 + 2, result.TensorCount);   // + untied output head

        var gguf = new GgufReader(path);
        Assert.Equal("gpt2", gguf.Metadata["general.architecture"].AsString());
        Assert.Equal((uint)cfg.ContextLen, gguf.Metadata["gpt2.context_length"].AsUInt32());
        Assert.Equal((uint)cfg.Dim, gguf.Metadata["gpt2.embedding_length"].AsUInt32());
        Assert.Equal((uint)cfg.Layers, gguf.Metadata["gpt2.block_count"].AsUInt32());
        Assert.Equal((uint)cfg.Heads, gguf.Metadata["gpt2.attention.head_count"].AsUInt32());
        Assert.Equal(1e-5f, gguf.Metadata["gpt2.attention.layer_norm_epsilon"].AsFloat32());
        Assert.Equal("gpt2", gguf.Metadata["tokenizer.ggml.model"].AsString());

        // Exactly the tensor set llama.cpp's gpt2 graph loads (untied head:
        // token_embd for input, output.weight for sampling — see the
        // exporter's bare-twin squash note).
        var expected = new List<string> { "token_embd.weight", "output.weight", "position_embd.weight" };
        for (int l = 0; l < cfg.Layers; l++)
            expected.AddRange(new[]
            {
                $"blk.{l}.attn_norm.weight", $"blk.{l}.attn_norm.bias",
                $"blk.{l}.attn_qkv.weight", $"blk.{l}.attn_qkv.bias",
                $"blk.{l}.attn_output.weight", $"blk.{l}.attn_output.bias",
                $"blk.{l}.ffn_norm.weight", $"blk.{l}.ffn_norm.bias",
                $"blk.{l}.ffn_up.weight", $"blk.{l}.ffn_up.bias",
                $"blk.{l}.ffn_down.weight", $"blk.{l}.ffn_down.bias",
            });
        expected.AddRange(new[] { "output_norm.weight", "output_norm.bias" });
        Assert.Equal(expected, gguf.Tensors.Select(t => t.Name).ToList());

        // Logical shapes, outer first — [V, D] embeddings, [3D, D] fused QKV.
        // Word-tokenizer minds export BOTH spellings of every word (Ġ-prefixed
        // mid-line + bare line-initial) over the same embedding rows, plus the
        // GPT-2 BPE scaffolding (byte alphabet + intermediate merge products,
        // zero rows) that lets llama.cpp assemble whole words from bytes.
        int vocab = mind.NeuralLanguageModel.VocabularySize;
        var tokens = gguf.Metadata["tokenizer.ggml.tokens"].AsStringArray();
        int exportVocab = tokens.Count;
        // 6 word-mode specials (single pieces) + Ġ/bare twins for the words
        // + the byte alphabet + learned intermediates.
        Assert.True(exportVocab >= 6 + 2 * (vocab - 6) + 256,
            $"export vocab too small for words+bytes: {exportVocab}");
        Assert.Equal(new long[] { exportVocab, cfg.Dim },
            gguf.Tensors.Single(t => t.Name == "token_embd.weight").Shape);
        Assert.Equal(new long[] { cfg.ContextLen, cfg.Dim },
            gguf.Tensors.Single(t => t.Name == "position_embd.weight").Shape);
        Assert.Equal(new long[] { cfg.Dim * 3, cfg.Dim },
            gguf.Tensors.Single(t => t.Name == "blk.0.attn_qkv.weight").Shape);
        Assert.Equal(new long[] { cfg.Dim * 3 },
            gguf.Tensors.Single(t => t.Name == "blk.0.attn_qkv.bias").Shape);
        Assert.Equal(new long[] { exportVocab, cfg.Dim },
            gguf.Tensors.Single(t => t.Name == "output.weight").Shape);   // untied head, same [V, D]

        // Tokenizer: token count == embedding rows, specials verbatim (the
        // word-mode think markers among them — CONTROL tokens must survive
        // llama.cpp's pre-tokenizer), words byte-unicode with a leading Ġ,
        // merges rebuild the first word.
        Assert.Equal(new[] { "<pad>", "<unk>", "<bos>", "<eos>", "<think>", "</think>" },
            tokens.Take(6).ToArray());
        Assert.StartsWith("Ġ", tokens[6], StringComparison.Ordinal);
        // the duplicate spelling: every Ġ-word is followed by its bare form
        Assert.Equal(tokens[6][1..], tokens[7], StringComparer.Ordinal);
        Assert.Equal(2u, gguf.Metadata["tokenizer.ggml.bos_token_id"].AsUInt32());
        Assert.Equal(3u, gguf.Metadata["tokenizer.ggml.eos_token_id"].AsUInt32());
        var merges = gguf.Metadata["tokenizer.ggml.merges"].AsStringArray();
        Assert.NotEmpty(merges);   // llama.cpp refuses gpt2 vocabs without merges

        // GPT-2 BPE composability: every byte of the alphabet is a piece, and
        // every merge RESULT is a vocab piece — llama.cpp drops characters it
        // cannot symbolize, so a missing piece silently eats prompt text.
        var pieceSet = new HashSet<string>(tokens, StringComparer.Ordinal);
        Assert.True(pieceSet.Count(p => p.Length == 1) >= 256,
            "the byte alphabet must be exported as single-char pieces");
        foreach (var merge in merges)
        {
            var mp = merge.Split(' ', 2);
            Assert.True(mp.Length == 2 && pieceSet.Contains(mp[0]) &&
                        pieceSet.Contains(mp[1]) && pieceSet.Contains(mp[0] + mp[1]),
            $"merge '{merge}' references symbols outside the exported vocab");
        }

        // Greedy replay (llama.cpp's exact loop: lowest merge rank wins) must
        // re-assemble EVERY multi-character piece — learned ranks guarantee it
        // by construction, prefix chains would not ("woodwork" composes through
        // "wood"+"work", while the "wo" of "work" fires inside it).
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < merges.Count; i++) rank[merges[i]] = i;
        foreach (var piece in tokens.Where(p => p.Length > 1 &&
                                                p is not ("<pad>" or "<unk>" or "<bos>" or "<eos>"
                                                    or "<think>" or "</think>")))
        // (the think markers are CONTROL tokens — matched by exact string in
        // llama.cpp before any BPE runs — so they need no composition path)
        {
            var syms = new List<string>(piece.Select(c => c.ToString()));
            while (syms.Count > 1)
            {
                int best = int.MaxValue, bestIdx = -1;
                for (int i = 0; i + 1 < syms.Count; i++)
                    if (rank.TryGetValue(syms[i] + " " + syms[i + 1], out int r) && r < best)
                    {
                        best = r;
                        bestIdx = i;
                    }
                if (bestIdx < 0) break;
                syms[bestIdx] += syms[bestIdx + 1];
                syms.RemoveAt(bestIdx + 1);
            }
            Assert.True(syms.Count == 1 && syms[0] == piece,
                $"greedy BPE cannot compose '{piece}': got [{string.Join(", ", syms)}]");
        }

        // Fused QKV must equal [Wq; Wk; Wv] exactly (llama.cpp's c_attn layout).
        var fused = gguf.ReadTensor("blk.0.attn_qkv.weight");
        var parts = new[] { "wq", "wk", "wv" }
            .Select(suffix => mind.NeuralLanguageModel.ExportTensors()
                .Single(t => t.Name == $"cognify.transformer.l0.attn.{suffix}").Matrix)
            .SelectMany(m => m.SelectMany(r => r)).Select(v => (float)v).ToList();
        Assert.Equal(parts, fused);
    }

    [Fact]
    public void LlamaCppGguf_export_bundle_includes_runnable_file()
    {
        using var mind = TrainedMind();
        mind.TrainDeepModel(1);
        string dir = Path.Combine(_dir, "bundle");
        var files = MindExporter.ExportBundle(mind, dir);

        Assert.Contains(files, f => f.EndsWith("-llamacpp.gguf", StringComparison.Ordinal));
        var gguf = new GgufReader(Path.Combine(dir, files.Single(f => f.EndsWith("-llamacpp.gguf", StringComparison.Ordinal))));
        Assert.Equal("gpt2", gguf.Metadata["general.architecture"].AsString());
    }

    // ------------------------------------------------------------------
    // safetensors
    // ------------------------------------------------------------------

    [Fact]
    public void Safetensors_header_is_valid_and_offsets_contiguous()
    {
        using var mind = TrainedMind();
        string path = Path.Combine(_dir, "yume.safetensors");
        MindExporter.ExportSafetensors(mind, path);

        var bytes = File.ReadAllBytes(path);
        ulong headerLength = BitConverter.ToUInt64(bytes, 0);
        Assert.True(headerLength > 0);
        Assert.Equal(0ul, headerLength % 8);           // padded to multiple of 8
        Assert.True((long)headerLength < bytes.Length);

        string headerJson = System.Text.Encoding.UTF8.GetString(bytes, 8, (int)headerLength);
        using var doc = JsonDocument.Parse(headerJson);   // throws if invalid JSON
        var root = doc.RootElement;

        Assert.True(root.TryGetProperty("__metadata__", out _));
        Assert.Equal(6, root.EnumerateObject().Count(o => o.Name != "__metadata__"));

        // Offsets must be contiguous, ascending, starting at 0.
        var offsets = new List<(long Start, long End)>();
        foreach (var prop in root.EnumerateObject())
        {
            if (prop.Name == "__metadata__") continue;
            var descriptor = prop.Value;
            Assert.Equal("F32", descriptor.GetProperty("dtype").GetString());
            offsets.Add((
                descriptor.GetProperty("data_offsets")[0].GetInt64(),
                descriptor.GetProperty("data_offsets")[1].GetInt64()));
        }
        offsets = offsets.OrderBy(o => o.Start).ToList();
        Assert.Equal(0, offsets[0].Start);
        for (int i = 1; i < offsets.Count; i++)
            Assert.Equal(offsets[i - 1].End, offsets[i].Start);

        // File length = 8 + header + data region.
        Assert.Equal(8 + (long)headerLength + offsets[^1].End, bytes.Length);
    }

    [Fact]
    public void Safetensors_tensor_payload_round_trips()
    {
        using var mind = TrainedMind();
        var net = mind.Module<SelfLearningModule>()!.Net;
        string path = Path.Combine(_dir, "yume.safetensors");
        MindExporter.ExportSafetensors(mind, path);

        var bytes = File.ReadAllBytes(path);
        ulong headerLength = BitConverter.ToUInt64(bytes, 0);
        using var doc = JsonDocument.Parse(System.Text.Encoding.UTF8.GetString(bytes, 8, (int)headerLength));

        var b2 = doc.RootElement.GetProperty("cognify.net.b2");
        long start = b2.GetProperty("data_offsets")[0].GetInt64();
        long end = b2.GetProperty("data_offsets")[1].GetInt64();
        int dataStart = 8 + (int)headerLength;

        var expected = net.GetB2().Select(v => (float)v).ToArray();
        int floatCount = (int)((end - start) / 4);
        var actual = new float[floatCount];
        for (int i = 0; i < actual.Length; i++)
            actual[i] = BitConverter.ToSingle(bytes, dataStart + (int)start + i * 4);
        Assert.Equal(expected, actual);
    }

    // ------------------------------------------------------------------
    // Sharded safetensors ({base}-00001-of-{N}.safetensors + index.json)
    // ------------------------------------------------------------------

    [Fact]
    public void Safetensors_split_writes_huggingface_shards_and_index()
    {
        using var mind = TrainedMind();
        var result = MindExporter.ExportSafetensors(mind, Path.Combine(_dir, "yume.safetensors"), 3);

        Assert.True(result.IsSharded);
        Assert.Equal(3, result.WrittenShards);
        Assert.Equal(3, result.ShardFiles.Count);
        Assert.Equal(6, result.TensorCount);

        // HF naming convention, 5-digit zero padded.
        string[] expectedNames =
        {
            "yume-00001-of-00003.safetensors",
            "yume-00002-of-00003.safetensors",
            "yume-00003-of-00003.safetensors"
        };
        for (int i = 0; i < expectedNames.Length; i++)
        {
            Assert.EndsWith(expectedNames[i], result.ShardFiles[i]);
            Assert.True(File.Exists(Path.Combine(_dir, expectedNames[i])), $"Missing shard {expectedNames[i]}");
        }

        // Index file follows the HF convention and carries total_size + weight_map.
        Assert.NotNull(result.IndexPath);
        Assert.Equal("yume.safetensors.index.json", Path.GetFileName(result.IndexPath));
        using var doc = JsonDocument.Parse(File.ReadAllText(result.IndexPath!));
        var root = doc.RootElement;
        Assert.Equal(result.TotalTensorBytes, root.GetProperty("metadata").GetProperty("total_size").GetInt64());

        var weightMap = root.GetProperty("weight_map");
        Assert.Equal(6, weightMap.EnumerateObject().Count());
        var shardSet = expectedNames.ToHashSet();
        foreach (var prop in weightMap.EnumerateObject())
            Assert.True(shardSet.Contains(prop.Value.GetString()!), $"weight_map points at unknown shard: {prop.Value}");
    }

    [Fact]
    public void Safetensors_shard_payloads_reassemble_to_single_file()
    {
        using var mind = TrainedMind();
        string singlePath = Path.Combine(_dir, "single.safetensors");
        MindExporter.ExportSafetensors(mind, singlePath);
        var sharded = MindExporter.ExportSafetensors(mind, Path.Combine(_dir, "shard.safetensors"), 3);

        var single = ParseSafetensors(singlePath);
        Assert.Equal(6, single.Count);

        var reassembled = new Dictionary<string, (long[] Shape, byte[] Payload)>();
        foreach (string shardPath in sharded.ShardFiles)
            foreach (var (name, entry) in ParseSafetensors(shardPath))
            {
                Assert.False(reassembled.ContainsKey(name), $"tensor {name} appears in two shards");
                reassembled[name] = entry;
            }

        Assert.Equal(single.Keys.OrderBy(k => k), reassembled.Keys.OrderBy(k => k));
        foreach (var (name, expected) in single)
        {
            Assert.Equal(expected.Shape, reassembled[name].Shape);
            Assert.Equal(expected.Payload, reassembled[name].Payload);   // byte-for-byte identical
        }
    }

    [Fact]
    public void Safetensors_split_larger_than_tensor_count_clamps()
    {
        using var mind = TrainedMind();
        // The feature-request example: split into 62 — a mind only has whole
        // tensors, so the split clamps to the tensor count (6 here).
        var result = MindExporter.ExportSafetensors(mind, Path.Combine(_dir, "yume.safetensors"), 62);

        Assert.Equal(62, result.RequestedShards);
        Assert.Equal(result.TensorCount, result.WrittenShards);
        Assert.Equal(6, result.WrittenShards);
        Assert.True(File.Exists(Path.Combine(_dir, "yume-00001-of-00006.safetensors")));
        Assert.True(File.Exists(Path.Combine(_dir, "yume-00006-of-00006.safetensors")));
        Assert.False(File.Exists(Path.Combine(_dir, "yume-00007-of-00006.safetensors")));

        // No empty shards.
        foreach (string shard in result.ShardFiles)
            Assert.True(ParseSafetensors(shard).Count > 0);
    }

    [Fact]
    public void Safetensors_split_one_writes_exact_file_without_index()
    {
        using var mind = TrainedMind();
        string path = Path.Combine(_dir, "plain.safetensors");
        var result = MindExporter.ExportSafetensors(mind, path, 1);

        Assert.False(result.IsSharded);
        Assert.Null(result.IndexPath);
        Assert.Single(result.Files);
        Assert.Equal(path, result.PrimaryFile);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(Path.Combine(_dir, "plain.safetensors.index.json")));
    }

    [Fact]
    public void Safetensors_invalid_split_throws()
    {
        using var mind = TrainedMind();
        string path = Path.Combine(_dir, "yume.safetensors");
        Assert.Throws<ArgumentOutOfRangeException>(() => MindExporter.ExportSafetensors(mind, path, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => MindExporter.ExportSafetensors(mind, path, -5));
    }

    [Fact]
    public void Safetensors_split_mind_without_tensors_throws()
    {
        using var mind = MindBuilder.Create("Bare").WithThinking().WithMemory().Build();
        string path = Path.Combine(_dir, "bare.safetensors");
        Assert.Throws<InvalidOperationException>(() => MindExporter.ExportSafetensors(mind, path, 3));

        // Unsplit export of a tensor-less mind still works (metadata-only file).
        var result = MindExporter.ExportSafetensors(mind, path, 1);
        Assert.True(File.Exists(path));
        Assert.Equal(0, result.TensorCount);
    }

    [Fact]
    public void Export_bundle_with_safetensors_split_writes_shards()
    {
        using var mind = TrainedMind();
        string outDir = Path.Combine(_dir, "bundle-sharded");
        var files = MindExporter.ExportBundle(mind, outDir, new ExportOptions { SafetensorsSplit = 3 });

        Assert.Contains("yume-00001-of-00003.safetensors", files);
        Assert.Contains("yume.safetensors.index.json", files);
        Assert.DoesNotContain("yume.safetensors", files);
        Assert.True(File.Exists(Path.Combine(outDir, "yume-00002-of-00003.safetensors")));
        Assert.True(File.Exists(Path.Combine(outDir, "yume.safetensors.index.json")));
    }

    // ------------------------------------------------------------------
    // tokenizer.json
    // ------------------------------------------------------------------

    [Fact]
    public void Tokenizer_json_follows_hf_schema_and_contains_taught_words()
    {
        using var mind = TrainedMind();
        string tokDir = Path.Combine(_dir, "tokenizer");
        int vocabSize = MindExporter.ExportTokenizer(mind, tokDir);

        Assert.True(vocabSize > TokenizerExporter.SpecialTokens.Length);
        Assert.True(File.Exists(Path.Combine(tokDir, "tokenizer.json")));
        Assert.True(File.Exists(Path.Combine(tokDir, "vocab.json")));
        Assert.True(File.Exists(Path.Combine(tokDir, "special_tokens_map.json")));

        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(tokDir, "tokenizer.json")));
        var root = doc.RootElement;

        Assert.Equal("1.0", root.GetProperty("version").GetString());
        Assert.Equal("Lowercase", root.GetProperty("normalizer").GetProperty("type").GetString());
        Assert.Equal("Whitespace", root.GetProperty("pre_tokenizer").GetProperty("type").GetString());

        var model = root.GetProperty("model");
        Assert.Equal("WordPiece", model.GetProperty("type").GetString());
        Assert.Equal("[UNK]", model.GetProperty("unk_token").GetString());

        var vocab = model.GetProperty("vocab");
        // Specials occupy ids 0..4.
        Assert.Equal(0, vocab.GetProperty("[PAD]").GetInt32());
        Assert.Equal(1, vocab.GetProperty("[UNK]").GetInt32());
        // Words from taught facts must be present ("birds", "animals", "living", "things").
        Assert.True(vocab.TryGetProperty("birds", out _), "corpus word 'birds' missing from vocab.");
        Assert.True(vocab.TryGetProperty("animals", out _));
        Assert.True(vocab.TryGetProperty("living", out _));

        // Ids unique and dense.
        var ids = vocab.EnumerateObject().Select(p => p.Value.GetInt32()).OrderBy(i => i).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(0, ids[0]);
        Assert.Equal(ids.Count - 1, ids[^1]);
    }

    // ------------------------------------------------------------------
    // Bundle
    // ------------------------------------------------------------------

    [Fact]
    public void Export_bundle_contains_complete_llamacpp_toolchain()
    {
        using var mind = TrainedMind();
        string outDir = Path.Combine(_dir, "bundle");
        var files = MindExporter.ExportBundle(mind, outDir, new ExportOptions
        {
            ModelName = "Yume",
            QuantizationType = "Q4_K_M",
            Epochs = 2
        });

        Assert.Contains("yume.gguf", files);
        Assert.Contains("yume.safetensors", files);
        Assert.Contains("config.json", files);
        Assert.Contains("README.md", files);
        Assert.Contains("train_config.json", files);

        foreach (var expected in new[]
                 {
                     "yume.gguf", "yume.safetensors", "config.json", "README.md",
                     "train_config.json", "finetune.sh", "quantize.sh",
                     "training_data.txt", "val_data.txt",
                     "tokenizer/tokenizer.json", "tokenizer/vocab.json", "tokenizer/special_tokens_map.json"
                 })
            Assert.True(File.Exists(Path.Combine(outDir, expected)), $"Missing bundle file: {expected}");

        // finetune.sh references the standard llama.cpp trainer and our artifacts.
        // The target model is the RUNNABLE gpt2 export — llama.cpp cannot load
        // the 'cognify' archive GGUF.
        string finetune = File.ReadAllText(Path.Combine(outDir, "finetune.sh"));
        Assert.Contains("llama-finetune", finetune);
        Assert.Contains("yume-llamacpp.gguf", finetune);
        Assert.DoesNotContain("MODEL=\"yume.gguf\"", finetune);
        Assert.Contains("--lora-out", finetune);

        // quantize.sh targets the standard quant types.
        string quantize = File.ReadAllText(Path.Combine(outDir, "quantize.sh"));
        Assert.Contains("llama-quantize", quantize);
        Assert.Contains("Q4_K_M", quantize);
        Assert.Contains("Q8_0", quantize);

        // train_config.json is valid JSON with the usual keys.
        using var cfg = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "train_config.json")));
        Assert.Equal("yume-llamacpp.gguf", cfg.RootElement.GetProperty("model").GetString());
        Assert.Equal("training_data.txt", cfg.RootElement.GetProperty("train_data").GetString());
        Assert.Equal(2, cfg.RootElement.GetProperty("epochs").GetInt32());
        Assert.True(cfg.RootElement.TryGetProperty("quantization", out _));

        // Training corpus contains the taught facts (corpus keeps original casing).
        string training = File.ReadAllText(Path.Combine(outDir, "training_data.txt")).ToLowerInvariant();
        Assert.Contains("birds", training);
        Assert.Contains("animals", training);
    }

    [Fact]
    public void Export_bundle_works_for_minimal_mind()
    {
        using var mind = MinimalMind();
        string outDir = Path.Combine(_dir, "bundle-minimal");
        var files = MindExporter.ExportBundle(mind, outDir);

        Assert.True(File.Exists(Path.Combine(outDir, "exampleai.gguf")));
        Assert.True(File.Exists(Path.Combine(outDir, "exampleai.safetensors")));
        Assert.True(files.Count >= 10);
    }

    [Fact]
    public void Sanitize_produces_safe_model_names()
    {
        Assert.Equal("yume", MindExporter.Sanitize("Yume!"));
        Assert.Equal("my-ai-v2", MindExporter.Sanitize("My AI  V2"));
        Assert.Equal("cognify-model", MindExporter.Sanitize("   "));
    }

    // ------------------------------------------------------------------
    // llama.cpp robustness: script correctness, safetensors convention,
    // and GgufDiagnostics (the anti-"Failed to load model" tooling)
    // ------------------------------------------------------------------

    [Fact]
    public void Finetune_script_uses_single_backslash_continuations()
    {
        // Regression: the writer emitted verbatim "\\" into finetune.sh, which
        // bash reads as an escaped backslash — NOT a line continuation — so
        // the whole llama-finetune call broke on first run.
        using var mind = TrainedMind();
        string outDir = Path.Combine(_dir, "bundle-script");
        MindExporter.ExportBundle(mind, outDir, new ExportOptions { ModelName = "Yume" });

        string finetune = File.ReadAllText(Path.Combine(outDir, "finetune.sh"));
        Assert.DoesNotContain("\\\\\r\n", finetune);
        Assert.DoesNotContain("\\\\\n", finetune);
        Assert.Contains("\\\n", finetune);                       // single-backslash continuations exist
        Assert.Contains("--lora-out", finetune);
        Assert.Contains("llama-cli --model $MODEL --lora $LORA_OUT", finetune); // apply hint
    }

    [Fact]
    public void Safetensors_use_pt_format_metadata()
    {
        using var mind = TrainedMind();
        string path = Path.Combine(_dir, "yume.safetensors");
        MindExporter.ExportSafetensors(mind, path);

        byte[] bytes = File.ReadAllBytes(path);
        ulong headerLength = BitConverter.ToUInt64(bytes, 0);
        using var doc = JsonDocument.Parse(System.Text.Encoding.UTF8.GetString(
            bytes, 8, (int)headerLength));
        var metadata = doc.RootElement.GetProperty("__metadata__");
        Assert.Equal("pt", metadata.GetProperty("format").GetString());
    }

    [Fact]
    public void Diagnostics_vouches_for_the_runnable_gpt2_export()
    {
        using var mind = TrainedMind();
        mind.TrainDeepModel(1);
        string path = Path.Combine(_dir, "diag-ok.gguf");
        MindExporter.ExportGgufForLlamaCpp(mind, path);   // its own self-check must pass

        var report = GgufDiagnostics.Inspect(path);
        Assert.True(report.SpecValid);
        Assert.True(report.LoadableByStockLlamaCpp);
        Assert.Equal("gpt2", report.Architecture);
        Assert.Empty(report.Issues);
        Assert.Empty(report.Advice);
        Assert.All(report.TensorTypes, t => Assert.Equal("F32", t.TypeName));
    }

    [Fact]
    public void Diagnostics_explains_the_cognify_archive()
    {
        using var mind = TrainedMind();
        string path = Path.Combine(_dir, "diag-archive.gguf");
        MindExporter.ExportGguf(mind, path);

        var report = GgufDiagnostics.Inspect(path);
        Assert.True(report.SpecValid);
        Assert.Equal("cognify", report.Architecture);
        Assert.False(report.LoadableByStockLlamaCpp);     // not runnable — by design
        Assert.Contains("archive", report.Verdict, StringComparison.Ordinal);
        Assert.Contains(report.Advice, a => a.Contains("llamacpp.gguf", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnostics_flags_foreign_quant_types_with_honest_advice()
    {
        // Hand-build a minimal, structurally valid GGUF whose tensors use
        // MXFP4 (type 39) — the quant class that ships with publisher forks
        // and breaks older llama.cpp builds. The report must say exactly that.
        string path = Path.Combine(_dir, "diag-mxfp4.gguf");
        WriteForeignQuantGguf(path, typeId: 39);

        var report = GgufDiagnostics.Inspect(path);
        Assert.True(report.SpecValid);
        Assert.False(report.LoadableByStockLlamaCpp);
        Assert.Contains(report.TensorTypes, t => t.TypeId == 39 && t.TypeName == "MXFP4");
        Assert.Contains(report.Issues, i => i.Contains("MXFP4", StringComparison.Ordinal));
        Assert.Contains(report.Advice, a =>
            a.Contains("newer llama.cpp", StringComparison.OrdinalIgnoreCase) &&
            a.Contains("Pick another quant", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnostics_names_unknown_quant_ids_as_unknown()
    {
        string path = Path.Combine(_dir, "diag-future.gguf");
        WriteForeignQuantGguf(path, typeId: 200);

        var report = GgufDiagnostics.Inspect(path);
        Assert.Contains(report.TensorTypes, t =>
            t.TypeId == 200 && t.TypeName.Contains("unknown", StringComparison.Ordinal));
        Assert.False(report.LoadableByStockLlamaCpp);
    }

    [Fact]
    public void Diagnostics_rejects_structurally_broken_files()
    {
        string path = Path.Combine(_dir, "diag-truncated.gguf");
        using (var mind = TrainedMind())
        {
            mind.TrainDeepModel(1);
            MindExporter.ExportGgufForLlamaCpp(mind, path);
        }
        using (var stream = new FileStream(path, FileMode.Open))
        {
            stream.SetLength(stream.Length / 2);   // chop the payload off
        }

        var report = GgufDiagnostics.Inspect(path);
        Assert.False(report.SpecValid);
        Assert.False(report.LoadableByStockLlamaCpp);
        Assert.Contains(report.Issues, i => i.Contains("past the end", StringComparison.Ordinal));
    }

    /// <summary>Writes a minimal valid GGUF v3 with ONE metadata pair
    /// (arch=gpt2) and ONE tensor whose ggml type id is <paramref name="typeId"/>
    /// (payload bytes are filler — diagnostics never decodes payloads).</summary>
    private void WriteForeignQuantGguf(string path, uint typeId)
    {
        using var stream = new FileStream(path, FileMode.Create);
        using var w = new BinaryWriter(stream);
        w.Write(0x46554747u);                 // magic
        w.Write(3u);                          // version
        w.Write(1UL);                         // tensor count
        w.Write(1UL);                         // kv count
        w.Write((ulong) System.Text.Encoding.UTF8.GetByteCount("general.architecture"));
        w.Write(System.Text.Encoding.UTF8.GetBytes("general.architecture"));
        w.Write((uint)GgufValueType.String);
        w.Write((ulong) System.Text.Encoding.UTF8.GetByteCount("gpt2"));
        w.Write(System.Text.Encoding.UTF8.GetBytes("gpt2"));
        // tensor info: name, n_dims=1, ne=[32], type, offset=0
        w.Write((ulong) System.Text.Encoding.UTF8.GetByteCount("blk.0.attn_qkv.weight"));
        w.Write(System.Text.Encoding.UTF8.GetBytes("blk.0.attn_qkv.weight"));
        w.Write(1u);
        w.Write(32UL);
        w.Write(typeId);
        w.Write(0UL);
        // pad to the 32-byte data alignment, then filler payload bytes (enough
        // for the diagnostics' 1.25 B/elem quant upper bound + headroom)
        long pos = w.BaseStream.Position;
        long dataStart = (pos + 31) / 32 * 32;
        for (long i = pos; i < dataStart; i++) w.Write((byte)0);
        for (int i = 0; i < 104; i++) w.Write((byte)0xAB);
        w.Flush();
    }


    // ------------------------------------------------------------------
    // GGUF binary-walk helpers (shared by several tests)
    // ------------------------------------------------------------------

    private static string ReadString(BinaryReader r)
    {
        ulong length = r.ReadUInt64();
        var bytes = r.ReadBytes((int)length);
        return System.Text.Encoding.UTF8.GetString(bytes);
    }

    private static object? ReadGgufValue(BinaryReader r, GgufValueType type) => type switch
    {
        GgufValueType.UInt8 => r.ReadByte(),
        GgufValueType.Int8 => r.ReadSByte(),
        GgufValueType.UInt16 => r.ReadUInt16(),
        GgufValueType.Int16 => r.ReadInt16(),
        GgufValueType.UInt32 => r.ReadUInt32(),
        GgufValueType.Int32 => r.ReadInt32(),
        GgufValueType.Float32 => r.ReadSingle(),
        GgufValueType.Bool => r.ReadBoolean(),
        GgufValueType.String => ReadString(r),
        GgufValueType.UInt64 => r.ReadUInt64(),
        GgufValueType.Int64 => r.ReadInt64(),
        GgufValueType.Float64 => r.ReadDouble(),
        GgufValueType.Array => ReadArray(r),
        _ => throw new InvalidOperationException($"Undefined type {type}.")
    };

    private static object?[] ReadArray(BinaryReader r)
    {
        var elemType = (GgufValueType)r.ReadUInt32();
        ulong count = r.ReadUInt64();
        var items = new object?[count];
        for (ulong i = 0; i < count; i++) items[i] = ReadGgufValue(r, elemType);
        return items;
    }

    private static Dictionary<string, object?> ParseGgufMetadata(string path)
    {
        using var fs = File.OpenRead(path);
        using var r = new BinaryReader(fs);
        Assert.Equal(0x46554747u, r.ReadUInt32());
        Assert.Equal(3u, r.ReadUInt32());
        ulong tensorCount = r.ReadUInt64();
        ulong kvCount = r.ReadUInt64();

        var kvs = new Dictionary<string, object?>();
        for (ulong i = 0; i < kvCount; i++)
        {
            string key = ReadString(r);
            var type = (GgufValueType)r.ReadUInt32();
            kvs[key] = ReadGgufValue(r, type);
        }

        // Skip tensor infos so callers could keep reading data.
        const uint alignment = 32;
        long dataStart = Align(fs.Position, alignment);
        long offset = dataStart;
        for (ulong i = 0; i < tensorCount; i++)
        {
            ReadString(r);
            uint nDims = r.ReadUInt32();
            long elements = 1;
            for (uint d = 0; d < nDims; d++) elements *= (long)r.ReadUInt64();
            r.ReadUInt32(); // type
            r.ReadUInt64(); // offset
            offset += elements * 4;
            offset = Align(offset, alignment);
        }
        return kvs;
    }

    /// <summary>
    /// Parses a safetensors file: tensor name → (shape, raw payload bytes),
    /// reading each payload at the offset the header declares.
    /// </summary>
    private static Dictionary<string, (long[] Shape, byte[] Payload)> ParseSafetensors(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        ulong headerLength = BitConverter.ToUInt64(bytes, 0);
        using var doc = JsonDocument.Parse(System.Text.Encoding.UTF8.GetString(bytes, 8, (int)headerLength));
        int dataStart = 8 + (int)headerLength;

        var result = new Dictionary<string, (long[], byte[])>();
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (prop.Name == "__metadata__") continue;
            var d = prop.Value;
            long start = d.GetProperty("data_offsets")[0].GetInt64();
            long end = d.GetProperty("data_offsets")[1].GetInt64();
            var payload = new byte[end - start];
            Array.Copy(bytes, dataStart + start, payload, 0, payload.Length);
            var shape = d.GetProperty("shape").EnumerateArray().Select(x => x.GetInt64()).ToArray();
            result[prop.Name] = (shape, payload);
        }
        return result;
    }

    private static long Align(long value, long alignment) => (value + alignment - 1) / alignment * alignment;
}
