using System.Text;
using Cognify.Core;
using Cognify.Learning;
using Xunit;

namespace Cognify.Tests;

/// <summary>
/// weight_io + model_lab: container formats (safetensors / .npy / .npz /
/// GGUF), the byte-addressable WeightStore, ByteWeightTable, translating
/// external checkpoints into Cognify models, and the model workshop
/// (train / fine-tune / feature heads / checkpoints).
/// </summary>
public class WeightIOTests
{
    private static double[] ConstData(int count, double fill) =>
        Enumerable.Repeat(fill, count).ToArray();

    // ----------------------------------------------------------- safetensors
    [Fact]
    public void Safetensors_RoundTrip()
    {
        var tensors = new Dictionary<string, WeightTensor>
        {
            ["w"] = new("w", [2, 3], ConstData(6, 1.5)),
        };
        byte[] raw = SafetensorsWriterDefault(tensors);
        var back = SafetensorsReader.Load(raw);
        Assert.True(back.ContainsKey("w"));
        Assert.Equal([2, 3], back["w"].Shape);
        Assert.Equal(1.5, back["w"].Data[5], 5);
        // NaN-free sanity
        Assert.All(back["w"].Data, v => Assert.False(double.IsNaN(v)));
    }

    [Fact]
    public void Safetensors_RejectsGarbage()
    {
        Assert.Throws<InvalidWeightFormatException>(() => SafetensorsReader.Load(new byte[] { 0x01 }));
    }

    /// <summary>Builds a minimal safetensors container by hand (F32).</summary>
    private static byte[] SafetensorsWriterDefault(Dictionary<string, WeightTensor> tensors)
    {
        var header = new StringBuilder("{");
        var payload = new MemoryStream();
        int offset = 0;
        bool first = true;
        foreach (var (name, tensor) in tensors)
        {
            if (!first) header.Append(',');
            first = false;
            header.Append($"\"{name}\":{{\"dtype\":\"F32\",\"shape\":[{string.Join(",", tensor.Shape)}],\"data_offsets\":[{offset},{offset + tensor.Size * 4}]}}");
            for (int i = 0; i < tensor.Size; i++)
            {
                Span<byte> quad = stackalloc byte[4];
                System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(quad, (float)tensor.Data[i]);
                payload.Write(quad);
            }
            offset += tensor.Size * 4;
        }
        header.Append('}');
        var headerBytes = Encoding.UTF8.GetBytes(header.ToString());
        int pad = (8 - headerBytes.Length % 8) % 8;
        var output = new MemoryStream();
        using (var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ulong)(headerBytes.Length + pad));
            writer.Write(headerBytes);
            for (int i = 0; i < pad; i++) writer.Write((byte)' ');
            payload.Position = 0;
            payload.CopyTo(writer.BaseStream);
        }
        return output.ToArray();
    }

    // ---------------------------------------------------------------- npy/npz
    [Fact]
    public void Npy_RoundTrip()
    {
        var tensor = new WeightTensor("a", [2, 3], ConstData(6, 0.5));
        var back = NumpyIo.LoadNpy(NumpyIo.SaveNpy(tensor), "a");
        Assert.Equal([2, 3], back.Shape);
        Assert.Equal(0.5, back.Data[3], 5);
    }

    [Fact]
    public void Npz_RoundTrip()
    {
        var tensors = new List<WeightTensor>
        {
            new("a", [2], [7, 8]),
            new("b", [1], [3]),
        };
        var back = NumpyIo.LoadNpz(NumpyIo.SaveNpz(tensors));
        Assert.Equal(2, back.Count);
        Assert.Equal(7, back["a"].Data[0], 5);
        Assert.Equal(3, back["b"].Data[0], 5);
    }

    [Fact]
    public void Npy_RejectsGarbage()
    {
        Assert.Throws<InvalidWeightFormatException>(() => NumpyIo.LoadNpy(Encoding.ASCII.GetBytes("NOTNPY!")));
    }

    // ------------------------------------------------------------------ gguf
    [Fact]
    public void Gguf_ReadsF32WithMetadata()
    {
        // Hand-build a minimal GGUF: magic, v3, 1 tensor, 1 kv, aligned data.
        byte[] raw = BuildGguf();
        var (metadata, tensors) = GgufWeights.Load(raw);
        Assert.Equal("demo", metadata["general.name"]);
        Assert.True(tensors.ContainsKey("blk.0.attn_q.weight"));
        Assert.Equal(6.0, tensors["blk.0.attn_q.weight"].Data[5], 4);
    }

    private static byte[] BuildGguf()
    {
        using var output = new MemoryStream();
        using (var w = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Encoding.ASCII.GetBytes("GGUF"));
            w.Write(3u);
            w.Write(1UL);                    // tensor count
            w.Write(2UL);                    // kv count
            WriteGgufString(w, "general.name");
            w.Write(8u);                     // str type
            WriteGgufString(w, "demo");
            WriteGgufString(w, "general.alignment");
            w.Write(4u);                     // u32 type
            w.Write(32u);
            // tensor info
            WriteGgufString(w, "blk.0.attn_q.weight");
            w.Write(2u);                     // n dims
            w.Write(3UL); w.Write(2UL);      // innermost-first: ne = [3, 2]
            w.Write(0u);                     // F32
            w.Write(0UL);                    // offset
        }
        int pad = (32 - (int)output.Length % 32) % 32;
        for (int i = 0; i < pad; i++) output.WriteByte(0);
        using (var w = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
            for (int i = 0; i < 6; i++)
                w.Write((float)(1.0 + i));
        return output.ToArray();
    }

    private static void WriteGgufString(BinaryWriter w, string text)
    {
        var raw = Encoding.UTF8.GetBytes(text);
        w.Write((ulong)raw.Length);
        w.Write(raw);
    }

    // ----------------------------------------------------------- WeightStore
    [Fact]
    public void WeightStore_PerWeightAssignAndAdd()
    {
        var store = new WeightStore().Add("w", [2, 3], ConstData(6, 1.0));
        store.Set("w", 1, 9.5);
        Assert.Equal(9.5, store.Get("w", 1), 5);
        store.AddWeight("w", 1, 0.25);
        Assert.Equal(9.75, store.Get("w", 1), 4);
    }

    [Fact]
    public void WeightStore_PerBytePatch()
    {
        // 1.0 LE bytes = 00 00 80 3F; patching byte 2 to 00 gives 0x3F000000 = 0.5.
        var store = new WeightStore().Add("w", [1], [1.0]);
        Assert.Equal(0x80, store.GetByte("w", 2));
        store.SetByte("w", 2, 0x00);
        Assert.Equal(0.5, store.Get("w", 0), 5);
    }

    [Fact]
    public void WeightStore_CogwRoundTrip()
    {
        var store = new WeightStore().Add("a", [2, 2], ConstData(4, 3.0)).Add("b", [3], [1, 2, 3]);
        var clone = WeightStore.FromBytes(store.ToBytes());
        Assert.Equal(2, clone.Names.Count);
        Assert.Equal(3.0, clone.Get("b", 2), 5);
        Assert.Equal([2, 2], clone.Shape("a"));
    }

    [Fact]
    public void WeightStore_RejectsOutOfRange()
    {
        var store = new WeightStore().Add("w", [2], [0.0, 0.0]);
        Assert.Throws<ArgumentOutOfRangeException>(() => store.Set("w", 5, 1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.SetByte("w", 500, 0));
    }

    // ------------------------------------------------------- ByteWeightTable
    [Fact]
    public void ByteWeightTable_AssignAddGet()
    {
        var table = new ByteWeightTable();
        table.Assign(65, -1.0).Add(65, 0.5);
        Assert.Equal(-0.5, table.Get(65), 5);
        Assert.Equal(0.0, table.Get(0), 5);
    }

    [Fact]
    public void ByteWeightTable_JsonRoundTrip()
    {
        var table = new ByteWeightTable().Assign(200, 2.0);
        Assert.Equal(2.0, ByteWeightTable.FromJson(table.ToJson()).Get(200), 5);
    }

    // ------------------------------------------------------------- translation
    [Fact]
    public void Translate_Gpt2StyleTensors()
    {
        var cfg = new TransformerConfig { Dim = 4, Heads = 2, Layers = 1, ContextLen = 6, MaxVocab = 32 };
        var model = new TransformerLM(cfg);
        model.Observe("the cat sat");
        model.Observe("the dog ran");
        model.Train(1);
        int vocab = model.VocabularySize;
        var tensors = new Dictionary<string, WeightTensor>
        {
            ["transformer.wte.weight"] = new("wte", [vocab, 4], ConstData(vocab * 4, 0.1)),
            ["transformer.h.0.attn.c_attn.weight"] = new("qkv", [4, 12], ConstData(48, 0.3)),
            ["transformer.ln_f.weight"] = new("lnf", [4], ConstData(4, 1.0)),
        };
        var report = ExternalWeightTranslator.Translate(model, tensors, "gpt2-demo");
        Assert.Equal(3, report.Matched.Count);
        Assert.Contains("transformer.wte.weight", report.Matched);
        Assert.True(model.PredictNext("the", 3).Count > 0);
    }

    [Fact]
    public void Translate_VocabPadding()
    {
        var cfg = new TransformerConfig { Dim = 4, Heads = 2, Layers = 1, ContextLen = 6, MaxVocab = 32 };
        var model = new TransformerLM(cfg);
        model.Observe("one two three four");
        model.Train(1);
        int vocab = model.VocabularySize;
        var small = new Dictionary<string, WeightTensor>
        {
            ["transformer.wte.weight"] = new("wte", [vocab - 2, 4], ConstData((vocab - 2) * 4, 0.1)),
        };
        var report = ExternalWeightTranslator.Translate(model, small);
        Assert.Single(report.Matched);
        Assert.Equal(vocab, model.VocabularySize);
        // The embedding table was padded back to the vocabulary size.
        Assert.Equal(vocab, model.ExportTensors().First(t => t.Name == "cognify.transformer.wte").Matrix.Length);
    }

    [Fact]
    public void Translate_SkipsUnknownNames()
    {
        var model = new TransformerLM(new TransformerConfig { Dim = 4, Heads = 2, Layers = 1, ContextLen = 6 });
        var report = ExternalWeightTranslator.Translate(model,
            new Dictionary<string, WeightTensor> { ["mystery.weight"] = new("m", [3], [1, 2, 3]) });
        Assert.Empty(report.Matched);
        Assert.Contains("mystery.weight", report.Skipped);
    }

    // ----------------------------------------------------------------- bridge
    [Fact]
    public void WeightBridge_SnapshotEditApply()
    {
        var cfg = new TransformerConfig { Dim = 4, Heads = 2, Layers = 1, ContextLen = 6, MaxVocab = 32 };
        var model = new TransformerLM(cfg);
        model.Observe("hello world");
        model.Train(1);
        var store = WeightBridge.ModelToWeightStore(model);
        Assert.True(store.Names.Contains("cognify.transformer.wte"));
        store.Set("cognify.transformer.wte", 0, 0.123);
        Assert.True(WeightBridge.ApplyWeightStore(model, store) > 0);
    }
}

/// <summary>ModelLab: train / fine-tune / feature heads / checkpoints.</summary>
public class ModelLabTests
{
    private static readonly string[] Texts =
    [
        "the sky is blue", "the sea is blue", "the cat sat on the mat",
        "hello world", "the dog ran fast",
    ];

    [Fact]
    public void Train_ExistingModel_Learns()
    {
        var lab = new ModelLab();
        // 24 epochs: the honest left-aligned window loss has no trivial
        // pad-position component anymore, so a toy corpus needs a real run
        // before the loss trend beats the single-batch noise of InitialLoss.
        var report = lab.Train(Texts, TransformerTrainOptions.For(24));
        Assert.True(report.FinalLoss < report.InitialLoss);
        Assert.True(report.Epochs >= 1);
    }

    [Fact]
    public void FineTune_KeepsTrainingGently()
    {
        var lab = new ModelLab();
        lab.Train(Texts, TransformerTrainOptions.For(3));
        var report = lab.FineTune(["blue skies over the sea"], 2);
        Assert.True(0 < report.LearningRate);
        Assert.True(report.LearningRate < lab.Model.Config.LearningRate);
        Assert.Equal(1, report.Samples);
    }

    [Fact]
    public void AttachFeature_AndPredict()
    {
        var lab = new ModelLab();
        lab.Train(Texts, TransformerTrainOptions.For(3));
        var head = lab.AttachFeature("intent",
            ["book a flight", "reserve a seat", "cancel my booking",
             "what time is it", "how are you", "tell me a joke"],
            ["booking", "booking", "booking", "question", "question", "question"]);
        Assert.Equal(6, head.TrainedOn);
        var (label, probs) = lab.PredictFeature("intent", "book a flight");
        Assert.Equal("booking", label);
        Assert.True(Math.Abs(probs.Values.Sum() - 1.0) < 0.01);
    }

    [Fact]
    public void AttachFeature_RejectsUntrainedModel()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new ModelLab().AttachFeature("x", ["a", "b"], ["one", "two"]));
    }

    [Fact]
    public void Checkpoint_RestoresEverything()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"cognify-lab-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var lab = new ModelLab(new TransformerLM(new TransformerConfig
            {
                Dim = 8, Heads = 2, Layers = 1, ContextLen = 8,
                Tokenizer = ModelTokenizer.ByteLevel,
            }));
            lab.Train(Texts, TransformerTrainOptions.For(2));
            lab.AttachFeature("intent", ["book a flight", "what time is it"], ["booking", "question"]);
            lab.SetByteWeights(new ByteWeightTable().Assign(122, 6.0));
            string path = Path.Combine(dir, "model.cogckpt");
            lab.Checkpoint(path);

            var lab2 = new ModelLab();          // different architecture on purpose
            Assert.True(lab2.Restore(path));
            Assert.Equal(lab.Model.VocabularySize, lab2.Model.VocabularySize);
            Assert.Equal(lab.Model.EpochsTrained, lab2.Model.EpochsTrained);
            Assert.Equal("booking", lab2.PredictFeature("intent", "book a flight").Label);
            Assert.NotNull(lab2.Model.ByteWeights);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Restore_RejectsForeignFormat()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cognify-foreign-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{\"hello\": \"world\"}");
        try
        {
            Assert.ThrowsAny<Exception>(() => new ModelLab().Restore(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ByteWeights_BiasChangesPredictions()
    {
        var lab = new ModelLab(new TransformerLM(new TransformerConfig
        {
            Dim = 8, Heads = 2, Layers = 1, ContextLen = 8,
            Tokenizer = ModelTokenizer.ByteLevel,
        }));
        lab.Train(["zebra zone zigzag", "amazing zebras"], TransformerTrainOptions.For(2));
        var table = new ByteWeightTable().Assign(122 /* 'z' */, 8.0);
        var flat = new double[table.ToArray().Length];
        var raw = table.ToArray();
        // specials (4) + 256 bytes
        var bias = new double[4 + raw.Length];
        Array.Copy(raw, 0, bias, 4, raw.Length);
        lab.Model.SetByteWeights(bias);
        var predictions = lab.Model.PredictNext("the", 8);
        Assert.True(predictions.Count > 0);
        Assert.Equal("z", predictions[0].Token);
        lab.Model.SetByteWeights(null);
    }

    [Fact]
    public void WeightsStore_EditAndApply()
    {
        var lab = new ModelLab();
        lab.Train(Texts, TransformerTrainOptions.For(2));
        var store = lab.Weights();
        store.AddWeight("cognify.transformer.wte", 0, 0.25);
        Assert.True(lab.ApplyWeights(store) > 0);
    }
}
