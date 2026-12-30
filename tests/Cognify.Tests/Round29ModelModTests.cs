// Round 29: ModelModifier for llama.cpp / huggingface.
using Cognify.ModelMod;
using Cognify.Core;
using Xunit;

namespace Cognify.Tests;

public class Round29ModelModTests : IDisposable
{
    private readonly string _dir;
    private readonly string _tinySt;
    private readonly string _tinyHf;
    private const string GgufUpload = "/home/z/my-project/upload/fino-llamacpp.gguf";

    public Round29ModelModTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "modelmod_tests_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
        _tinySt = WriteLlamaStyle("tiny.safetensors", 2);
        _tinyHf = WriteHfStyle("tiny_hf.safetensors", 2);
    }

    private string WriteLlamaStyle(string name, int layers, int vocab = 16, int dim = 8)
    {
        var st = new SafeTensorFile();
        st.Metadata["format"] = "pt";
        var rng = new Random(7);
        st.Set("token_embd.weight", RandTensor(rng, vocab, dim));
        st.Set("output_norm.weight", Ones(dim));
        st.Set("output.weight", RandTensor(rng, vocab, dim));
        for (int n = 0; n < layers; n++)
        {
            st.Set($"blk.{n}.attn_norm.weight", Ones(dim));
            st.Set($"blk.{n}.attn_q.weight", RandTensor(rng, dim, dim));
            st.Set($"blk.{n}.attn_k.weight", RandTensor(rng, dim, dim));
            st.Set($"blk.{n}.ffn_up.weight", RandTensor(rng, dim, dim * 2));
            st.Set($"blk.{n}.ffn_down.weight", RandTensor(rng, dim * 2, dim));
        }
        return st.Save(Path.Combine(_dir, name));
    }

    private string WriteHfStyle(string name, int layers, int vocab = 16, int dim = 8)
    {
        var st = new SafeTensorFile();
        var rng = new Random(9);
        st.Set("model.embed_tokens.weight", RandTensor(rng, vocab, dim));
        st.Set("lm_head.weight", RandTensor(rng, vocab, dim));
        for (int n = 0; n < layers; n++)
        {
            st.Set($"model.layers.{n}.self_attn.q_proj.weight", RandTensor(rng, dim, dim));
            st.Set($"model.layers.{n}.input_layernorm.weight", Ones(dim));
            st.Set($"model.layers.{n}.mlp.up_proj.weight", RandTensor(rng, dim, dim * 2));
        }
        return st.Save(Path.Combine(_dir, name));
    }

    private static double[] RandValues(Random rng, int rows, int cols)
    {
        var v = new double[rows * cols];
        for (int i = 0; i < v.Length; i++) v[i] = (rng.NextDouble() - 0.5) * 0.2;
        return v;
    }

    private static Tensor RandTensor(Random rng, int rows, int cols) =>
        Tensor.FromDoubles(RandValues(rng, rows, cols), new[] { rows, cols }, "F32");

    private static Tensor Ones(int n) =>
        Tensor.FromDoubles(Enumerable.Repeat(1.0, n).ToArray(), new[] { n }, "F32");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    // ------------------------------------------------ format IO
    [Fact]
    public void Safetensors_roundtrip_preserves_tensors()
    {
        var st = new SafeTensorFile().Read(_tinySt);
        var outp = st.Save(Path.Combine(_dir, "b.safetensors"));
        var again = new SafeTensorFile().Read(outp);
        Assert.Equal(st.Names(), again.Names());
        foreach (var name in st.Names())
            Assert.Equal(st.Get(name).AsDoubles(), again.Get(name).AsDoubles());
    }

    [Fact]
    public void F16_cast_and_back()
    {
        var st = new SafeTensorFile().Read(_tinySt);
        var orig = st.Get("blk.0.attn_q.weight").AsDoubles();
        st.Set("blk.0.attn_q.weight", ModelOps.Cast(st.Get("blk.0.attn_q.weight"), "F16"));
        var p = st.Save(Path.Combine(_dir, "f16.safetensors"));
        var back = new SafeTensorFile().Read(p).Get("blk.0.attn_q.weight").AsDoubles();
        for (int i = 0; i < orig.Length; i++)
            Assert.True(Math.Abs(orig[i] - back[i]) < 0.01, $"[{i}] {orig[i]} vs {back[i]}");
    }

    // ------------------------------------------------ the modules
    [Fact]
    public void Stats_and_verify_are_read_only()
    {
        var mm = ModelModifier.On(_tinySt);
        var before = mm.Model.Names();
        var reports = mm.Use(new TensorStatsModule()).Use(new SafetensorVerifyModule()).Run();
        Assert.Equal(before, mm.Model.Names());
        Assert.Contains("params", reports[1]);
    }

    [Fact]
    public void Dtype_cast_shrinks_payload()
    {
        var mm = ModelModifier.On(_tinySt);
        var report = mm.Use(new DtypeCastModule("F16")).Run()[0];
        var after = mm.Model.Names().Sum(n => mm.Model.Get(n).Data.Length);
        var before = new SafeTensorFile().Read(_tinySt).Names().Sum(n => new SafeTensorFile().Read(_tinySt).Get(n).Data.Length);
        Assert.True(after < before);
        Assert.Contains("F16", report);
    }

    [Fact]
    public void Int8_quantize_dequantizes()
    {
        var mm = ModelModifier.On(_tinySt);
        mm.Use(new Int8QuantizeModule()).Run();
        var orig = new SafeTensorFile().Read(_tinySt).Get("blk.0.attn_q.weight").AsDoubles();
        var q = mm.Model.Get("blk.0.attn_q.weight");
        var scale = mm.Model.Get("blk.0.attn_q.weight.scale").AsDoubles()[0];
        Assert.Equal("I8", q.Dtype);
        Assert.True(scale > 0);
        var deq = q.AsDoubles().Select(v => v * scale).ToArray();
        for (int i = 0; i < orig.Length; i++)
            Assert.True(Math.Abs(deq[i] - orig[i]) <= scale / 2 + 1e-6);
    }

    [Fact]
    public void Layer_pruner_both_layouts()
    {
        var mm = ModelModifier.On(_tinySt);
        mm.Use(new LayerPrunerModule(new[] { 1 })).Run();
        Assert.DoesNotContain(mm.Model.Names(), n => n.StartsWith("blk.1."));
        var mm2 = ModelModifier.On(_tinyHf);
        mm2.Use(new LayerPrunerModule(new[] { 0 }, hfLayout: true)).Run();
        Assert.DoesNotContain(mm2.Model.Names(), n => n.StartsWith("model.layers.0."));
    }

    [Fact]
    public void Head_prune_zeroes_correct_rows()
    {
        var mm = ModelModifier.On(_tinySt);
        var before = new SafeTensorFile().Read(_tinySt).Get("blk.0.attn_q.weight").AsDoubles();
        mm.Use(new HeadPruneModule(0, new[] { 0 }, headDim: 4)).Run();
        var after = mm.Model.Get("blk.0.attn_q.weight").AsDoubles();
        int cols = 8;
        for (int r = 0; r < 4; r++)
            for (int c = 0; c < cols; c++)
                Assert.Equal(0.0, after[r * cols + c]);
        for (int r = 4; r < 8; r++)
            for (int c = 0; c < cols; c++)
                Assert.Equal(before[r * cols + c], after[r * cols + c]);
    }

    [Fact]
    public void Norm_boost_clamps()
    {
        var mm = ModelModifier.On(_tinySt);
        mm.Use(new NormBoostModule(5.0)).Run();
        Assert.Contains("clamped", mm.Report());
        Assert.Equal(2.0, mm.Model.Get("blk.0.attn_norm.weight").AsDoubles()[0]);
    }

    [Fact]
    public void Embedding_edit_and_vocab_resize()
    {
        var mm = ModelModifier.On(_tinySt);
        mm.Use(new EmbeddingEditModule(tokenId: 3,
            vector: Enumerable.Repeat(0.5, 8).ToArray())).Run();
        Assert.Equal(0.5, mm.Model.Get("token_embd.weight").AsDoubles()[3 * 8]);
        var mm2 = ModelModifier.On(_tinySt);
        mm2.Use(new EmbeddingEditModule(extraVocab: 4)).Run();
        Assert.Equal(20, mm2.Model.Get("token_embd.weight").Shape[0]);
    }

    [Fact]
    public void Surgical_edit_one_tensor()
    {
        var mm = ModelModifier.On(_tinySt);
        var orig = new SafeTensorFile().Read(_tinySt).Get("output_norm.weight").AsDoubles();
        mm.Use(new SurgicalTensorEditModule("output_norm.weight", "scale", 2.0)).Run();
        var after = mm.Model.Get("output_norm.weight").AsDoubles();
        for (int i = 0; i < orig.Length; i++) Assert.Equal(orig[i] * 2.0, after[i]);
    }

    [Fact]
    public void Delta_patch_and_lora_pack()
    {
        var baseP = WriteLlamaStyle("base.safetensors", 1);
        var trainedM = new SafeTensorFile().Read(baseP);
        var values = trainedM.Get("blk.0.attn_q.weight").AsDoubles()
            .Select(v => v + 0.01).ToArray();
        trainedM.Set("blk.0.attn_q.weight",
            Tensor.FromDoubles(values, trainedM.Get("blk.0.attn_q.weight").Shape, "F32"));
        var trainedP = trainedM.Save(Path.Combine(_dir, "trained.safetensors"));

        var mm0 = ModelModifier.On(baseP);
        var r0 = mm0.Use(new LoraPackModule(baseP, trainedP,
            Path.Combine(_dir, "delta.safetensors"))).Run()[0];
        Assert.Contains("lora-pack", r0);
        var delta = new SafeTensorFile().Read(Path.Combine(_dir, "delta.safetensors"));
        Assert.All(delta.Get("blk.0.attn_q.weight").AsDoubles(), v => Assert.Equal(0.01, v, 6));

        var mm = ModelModifier.On(baseP);
        mm.Use(new DeltaPatchModule(Path.Combine(_dir, "delta.safetensors"))).Run();
        var baseVals = new SafeTensorFile().Read(baseP).Get("blk.0.attn_q.weight").AsDoubles();
        var patched = mm.Model.Get("blk.0.attn_q.weight").AsDoubles();
        for (int i = 0; i < baseVals.Length; i++)
            Assert.Equal(baseVals[i] + 0.01, patched[i], 6);
    }

    [Fact]
    public void Q8_block_quantize_dequantize()
    {
        var flat = Enumerable.Range(0, 96).Select(i => -1.0 + 2.0 * i / 95.0).ToArray();
        var packed = GgufFile.QuantizeQ8(flat);
        Assert.Equal(96 / 32 * 34, packed.Length);
        for (int b = 0; b < 3; b++)
        {
            float scale = Tensor.ReadF16(packed.AsSpan(b * 34, 2));
            for (int i = 0; i < 32; i++)
            {
                int idx = b * 32 + i;
                double v = (sbyte)packed[b * 34 + 2 + i] * scale;
                Assert.True(Math.Abs(v - flat[idx]) <= 1.0 / 127 + 1e-6);
            }
        }
    }

    // --------------------------------------------------- GGUF path
    [Fact]
    public void Gguf_real_uploaded_file_reads()
    {
        var gguf = new GgufFile().Read(GgufUpload);
        Assert.True(gguf.Version >= 2);
        Assert.True(gguf.TensorNames().Count > 0);
        Assert.Contains(gguf.Kv.Keys, k => k.StartsWith("general."));
        var arr = gguf.TensorValues(gguf.TensorNames().First());
        Assert.All(arr, v => Assert.False(double.IsNaN(v)));
    }

    [Fact]
    public void Gguf_to_single_safetensors()
    {
        var gguf = new GgufFile().Read(GgufUpload);
        var st = gguf.ToSafeTensors();
        var outp = st.Save(Path.Combine(_dir, "converted.safetensors"));
        var back = new SafeTensorFile().Read(outp);
        Assert.Equal(st.NumParams(), back.NumParams());
        Assert.Contains(back.Names(), n => n.Contains("model.layers.") || n == "token_embd.weight");
    }

    [Fact]
    public void Gguf_name_mapping_both_ways()
    {
        Assert.Equal("model.layers.5.self_attn.q_proj.weight", NameMap.GgufToHf("blk.5.attn_q.weight"));
        Assert.Equal("model.embed_tokens.weight", NameMap.GgufToHf("token_embd.weight"));
        Assert.Equal("blk.5.attn_q.weight", NameMap.HfToGguf("model.layers.5.self_attn.q_proj.weight"));
        Assert.Equal("token_embd.weight", NameMap.HfToGguf("model.embed_tokens.weight"));
    }

    [Fact]
    public void Gguf_write_roundtrip()
    {
        var rng = new Random(3);
        var tensors = new Dictionary<string, Tensor>
        { ["blk.0.attn_q.weight"] = RandTensor(rng, 8, 8) };
        var g = new GgufFile();
        var outp = g.Write(Path.Combine(_dir, "out.gguf"), tensors,
            new Dictionary<string, object> { ["general.name"] = "tiny-test" });
        var back = new GgufFile().Read(outp);
        Assert.Equal("tiny-test", back.Kv["general.name"]);
        var orig = tensors["blk.0.attn_q.weight"].AsDoubles();
        var backV = back.TensorValues("blk.0.attn_q.weight");
        for (int i = 0; i < orig.Length; i++)
            Assert.Equal(orig[i], backV[i], 5);
    }

    // ------------------------------------------- facade + mind wiring
    [Fact]
    public void Facade_plan_run_commit()
    {
        var mm = ModelModifier.On(_tinySt);
        mm.Use(new DtypeCastModule("F16")).Use(new SafetensorVerifyModule());
        Assert.Contains("model plan", mm.Describe());
        var reports = mm.Run();
        Assert.Equal(2, reports.Count);
        var saved = mm.Commit(Path.Combine(_dir, "out.safetensors"));
        Assert.Contains("saved", saved);
        Assert.Equal("Cognify ModelModifier",
            new SafeTensorFile().Read(Path.Combine(_dir, "out.safetensors")).Metadata["modified_by"]);
    }

    [Fact]
    public void Facade_auto_detects_gguf()
    {
        var mm = ModelModifier.On(GgufUpload);
        Assert.True(mm.Model.NumParams() > 0);
        Assert.Equal("gguf-v3", mm.Model.Metadata["source"]);
    }

    [Fact]
    public void Mind_wiring_runs_model_surgery()
    {
        var mind = MindBuilder.Create("m").Build();
        var report = mind.RunModelSurgery(_tinySt,
            Path.Combine(_dir, "mind_out.safetensors"),
            mm => mm.Use(new DtypeCastModule("F16")));
        Assert.Contains("saved", report);
        Assert.True(File.Exists(Path.Combine(_dir, "mind_out.safetensors")));
    }
}
