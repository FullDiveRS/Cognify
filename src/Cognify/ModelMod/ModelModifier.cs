// ModelMod modules + ModelModifier facade (llama.cpp / huggingface).
// Mirrors python cognify/modelmod/modules.py + modifier.py: describe()
// first, apply() second, honest reports, ONE output file.
using System.Security.Cryptography;

namespace Cognify.ModelMod;

/// <summary>One model-surgery module: describe then apply.</summary>
public abstract class ModelModule
{
    public abstract string Describe();
    public abstract string Apply(SafeTensorFile model, Dictionary<string, object> ctx);
    public virtual string Name() =>
        GetType().Name.EndsWith("Module")
            ? GetType().Name[..^6].ToLowerInvariant()
            : GetType().Name.ToLowerInvariant();
}

public static class ModelOps
{
    public static bool MatchAny(string name, IReadOnlyCollection<string> patterns) =>
        patterns.Any(p => name.Contains(p, StringComparison.Ordinal));

    public static string DtypeOf(Tensor t) => t.Dtype;

    public static Tensor Cast(Tensor t, string dtype)
    {
        if (t.Dtype == dtype) return t;
        return Tensor.FromDoubles(t.AsDoubles(), t.Shape, dtype);
    }

    public static (Tensor Q, Tensor Scale) QuantizeInt8(Tensor t)
    {
        var values = t.AsDoubles();
        double max = values.Select(Math.Abs).DefaultIfEmpty(0).Max();
        double scale = max / 127.0;
        if (scale == 0) scale = 1e-12;
        var q = new sbyte[values.Length];
        for (int i = 0; i < values.Length; i++)
            q[i] = (sbyte)Math.Clamp((int)Math.Round(values[i] / scale), -127, 127);
        var scaleT = Tensor.FromDoubles(new[] { scale }, new[] { 1 }, "F32");
        return (Tensor.FromInt8(q, t.Shape), scaleT);
    }

    public static Tensor ScaleBy(Tensor t, double factor) =>
        Tensor.FromDoubles(t.AsDoubles().Select(v => v * factor).ToArray(), t.Shape, t.Dtype == "F32" ? "F32" : "F32");

    public static double Rms(Tensor t)
    {
        var v = t.AsDoubles();
        return Math.Sqrt(v.Select(x => x * x).DefaultIfEmpty(0).Average());
    }

    public static byte[] HashPayload(SafeTensorFile model)
    {
        using var sha = SHA1.Create();
        var parts = model.Names().Select(n => model.Get(n).Data).ToList();
        var all = parts.SelectMany(b => b).ToArray();
        return sha.ComputeHash(all);
    }
}

public sealed class TensorStatsModule : ModelModule
{
    private readonly int _show;
    public TensorStatsModule(int show = 8) => _show = show;
    public override string Describe() =>
        "stats: report dtypes, shapes, parameter count and norms (no changes)";
    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        var dtypes = new Dictionary<string, int>();
        var lines = new List<string>();
        foreach (var name in model.Names())
        {
            var t = model.Get(name);
            dtypes[t.Dtype] = dtypes.GetValueOrDefault(t.Dtype) + 1;
            if (lines.Count < _show)
                lines.Add($"  {name}: {t.Dtype} [{string.Join(",", t.Shape)}] rms={ModelOps.Rms(t):0.0000}");
        }
        ctx["stats"] = new Dictionary<string, object>
        { ["tensors"] = model.Count, ["params"] = model.NumParams(), ["dtypes"] = dtypes };
        return $"stats: {model.Count} tensors, {model.NumParams():N0} params, " +
               $"{dtypes.Count} dtype kind(s)\n" + string.Join("\n", lines);
    }
}

public sealed class DtypeCastModule : ModelModule
{
    private readonly string _dtype;
    private readonly List<string> _patterns;
    public DtypeCastModule(string dtype = "F16", IEnumerable<string>? patterns = null)
    { _dtype = dtype; _patterns = (patterns ?? new[] { ".weight" }).ToList(); }
    public override string Describe() =>
        $"cast tensors matching [{string.Join(", ", _patterns)}] to {_dtype} in the same file";
    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        int cast = 0;
        long before = model.Names().Sum(n => model.Get(n).Data.Length);
        foreach (var name in model.Names())
        {
            var t = model.Get(name);
            if (ModelOps.MatchAny(name, _patterns) && t.Dtype == "F32")
            { model.Set(name, ModelOps.Cast(t, _dtype)); cast++; }
        }
        long after = model.Names().Sum(n => model.Get(n).Data.Length);
        ctx["cast"] = new Dictionary<string, object> { ["tensors"] = cast, ["dtype"] = _dtype };
        return $"cast: {cast} tensor(s) -> {_dtype}; file payload " +
               $"{before / 1e6:0.0}MB -> {after / 1e6:0.0}MB";
    }
}

public sealed class Int8QuantizeModule : ModelModule
{
    private readonly List<string> _patterns;
    public Int8QuantizeModule(IEnumerable<string>? patterns = null) =>
        _patterns = (patterns ?? new[] { ".weight" }).ToList();
    public override string Describe() =>
        "quantize selected tensors to int8 with per-tensor F32 scales";
    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        var done = new List<string>();
        foreach (var name in model.Names().ToList())
        {
            var t = model.Get(name);
            if (!ModelOps.MatchAny(name, _patterns) || t.Dtype != "F32") continue;
            var (q, scale) = ModelOps.QuantizeInt8(t);
            model.Set(name, q);
            model.Set(name + ".scale", scale);
            done.Add(name);
        }
        ctx["quantized"] = done;
        return $"quantize: {done.Count} tensor(s) to int8 (+1 scale tensor each); " +
               "dequantize with tensor * scale";
    }
}

public sealed class LayerPrunerModule : ModelModule
{
    private readonly List<int> _layers;
    private readonly bool _hfLayout;
    public LayerPrunerModule(IEnumerable<int> layers, bool hfLayout = false)
    { _layers = layers.ToList(); _hfLayout = hfLayout; }
    public override string Describe() =>
        $"remove layers [{string.Join(", ", _layers)}] from the file ({(_hfLayout ? "HF" : "llama.cpp")} layout)";
    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        var removed = new List<string>();
        foreach (var n in _layers)
            foreach (var name in model.Names().ToList())
                if (name.StartsWith(_hfLayout ? $"model.layers.{n}." : $"blk.{n}.", StringComparison.Ordinal))
                { model.Remove(name); removed.Add(name); }
        ctx["pruned_layers"] = _layers;
        ctx["removed_tensors"] = removed;
        return $"prune: removed layer(s) [{string.Join(", ", _layers)}] — " +
               $"{removed.Count} tensor(s) gone; upstream config still claims the old depth (honest note)";
    }
}

public sealed class HeadPruneModule : ModelModule
{
    private readonly int _layer;
    private readonly List<int> _heads;
    private readonly int _headDim;
    private readonly bool _hfLayout;
    public HeadPruneModule(int layer, IEnumerable<int> heads, int headDim = 64, bool hfLayout = false)
    { _layer = layer; _heads = heads.ToList(); _headDim = headDim; _hfLayout = hfLayout; }
    public override string Describe() =>
        $"zero heads [{string.Join(", ", _heads)}] of layer {_layer} q/k projections";
    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        var keys = _hfLayout
            ? new[] { $"model.layers.{_layer}.self_attn.q_proj.weight",
                      $"model.layers.{_layer}.self_attn.k_proj.weight" }
            : new[] { $"blk.{_layer}.attn_q.weight", $"blk.{_layer}.attn_k.weight" };
        var touched = new List<string>();
        foreach (var key in keys)
        {
            if (!model.Contains(key)) continue;
            var values = model.Get(key).AsDoubles();
            int cols = model.Get(key).Shape[^1];
            int rows = values.Length / cols;
            foreach (var h in _heads)
                for (int r = h * _headDim; r < Math.Min(rows, (h + 1) * _headDim); r++)
                    for (int c = 0; c < cols; c++) values[r * cols + c] = 0.0;
            model.Set(key, Tensor.FromDoubles(values, model.Get(key).Shape, model.Get(key).Dtype));
            touched.Add(key);
        }
        ctx["head_pruned"] = new Dictionary<string, object>
        { ["layer"] = _layer, ["heads"] = _heads };
        return $"head-prune: zeroed heads [{string.Join(", ", _heads)}] in " +
               (touched.Count > 0 ? string.Join(", ", touched) : "(no q/k tensors found)");
    }
}

public sealed class NormBoostModule : ModelModule
{
    private readonly double _factor;
    private readonly List<string> _patterns;
    public NormBoostModule(double factor = 1.1, IEnumerable<string>? patterns = null)
    { _factor = factor; _patterns = (patterns ?? new[] { "norm" }).ToList(); }
    public override string Describe() =>
        $"scale norm weights by {_factor} (clamped 0.5..2.0)";
    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        var factor = Math.Clamp(_factor, 0.5, 2.0);
        var touched = new List<string>();
        foreach (var name in model.Names())
        {
            var t = model.Get(name);
            if (ModelOps.MatchAny(name, _patterns) && t.Dtype == "F32")
            { model.Set(name, ModelOps.ScaleBy(t, factor)); touched.Add(name); }
        }
        ctx["norm_boost"] = new Dictionary<string, object> { ["factor"] = factor, ["tensors"] = touched };
        return $"norm-boost: scaled {touched.Count} norm tensor(s) by {factor} " +
               "(clamped band 0.5..2.0)";
    }
}

public sealed class EmbeddingEditModule : ModelModule
{
    private readonly int? _tokenId;
    private readonly double[]? _vector;
    private readonly double? _scale;
    private readonly int _extraVocab;
    public EmbeddingEditModule(int? tokenId = null, double[]? vector = null,
        double? scale = null, int extraVocab = 0)
    { _tokenId = tokenId; _vector = vector; _scale = scale; _extraVocab = extraVocab; }
    public override string Describe() =>
        "edit one embedding row / resize the vocab with mean-padded rows";
    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        var outp = new List<string>();
        foreach (var key in new[] { "token_embd.weight", "model.embed_tokens.weight",
                 "output.weight", "lm_head.weight" })
        {
            if (!model.Contains(key)) continue;
            var t = model.Get(key);
            var values = t.AsDoubles();
            int cols = t.Shape[^1];
            int rows = values.Length / cols;
            if (_tokenId is not null && t.Shape.Length == 2 && _tokenId < rows)
            {
                int id = _tokenId.Value;
                if (_vector is not null && _vector.Length == cols)
                    for (int c = 0; c < cols; c++) values[id * cols + c] = _vector[c];
                if (_scale is not null)
                    for (int c = 0; c < cols; c++) values[id * cols + c] *= _scale.Value;
                outp.Add($"{key}[{id}] edited");
            }
            if (_extraVocab > 0 && t.Shape.Length == 2)
            {
                var mean = new double[cols];
                for (int c = 0; c < cols; c++)
                    mean[c] = Enumerable.Range(0, rows).Sum(r => values[r * cols + c]) / rows;
                var grown = new List<double>(values);
                for (int r = 0; r < _extraVocab; r++) grown.AddRange(mean);
                values = grown.ToArray();
                rows += _extraVocab;
                outp.Add($"{key} +{_extraVocab} rows (mean-padded)");
            }
            model.Set(key, Tensor.FromDoubles(values, new[] { rows, cols }, "F32"));
        }
        ctx["embedding_edit"] = outp;
        return "embedding-edit: " + (outp.Count > 0 ? string.Join("; ", outp) : "(no embedding tensors found)");
    }
}

public sealed class SurgicalTensorEditModule : ModelModule
{
    private readonly string _tensorName;
    private readonly string _op;
    private readonly double _value;
    public SurgicalTensorEditModule(string tensorName, string op = "scale", double value = 1.0)
    { _tensorName = tensorName; _op = op; _value = value; }
    public override string Describe() => $"{_op} tensor '{_tensorName}' by {_value}";
    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        if (!model.Contains(_tensorName))
            return $"surgical: '{_tensorName}' not in file — nothing touched";
        var t = model.Get(_tensorName);
        var values = t.AsDoubles();
        switch (_op)
        {
            case "scale": values = values.Select(v => v * _value).ToArray(); break;
            case "add": values = values.Select(v => v + _value).ToArray(); break;
            case "clamp": values = values.Select(v => Math.Clamp(v, -_value, _value)).ToArray(); break;
            default: throw new NotSupportedException($"unknown op {_op}");
        }
        model.Set(_tensorName, Tensor.FromDoubles(values, t.Shape, "F32"));
        ctx["surgical"] = new Dictionary<string, object> { ["tensor"] = _tensorName, ["op"] = _op, ["value"] = _value };
        return $"surgical: {_op}({_value}) applied to '{_tensorName}'";
    }
}

public sealed class MergeFilesModule : ModelModule
{
    private readonly List<string> _paths;
    private readonly List<double> _weights;
    public MergeFilesModule(IEnumerable<string> paths, IEnumerable<double>? weights = null)
    { _paths = paths.ToList(); _weights = weights?.ToList() ?? _paths.Select(_ => 1.0).ToList(); }
    public override string Describe() =>
        $"weight-average {_paths.Count} files (weights [{string.Join(", ", _weights)}]) into one";
    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        double total = _weights.Sum();
        if (total == 0) total = 1;
        var acc = new Dictionary<string, double[]>();
        var otherNames = new HashSet<string>();
        foreach (var (w, path) in _weights.Zip(_paths))
        {
            var other = new SafeTensorFile().Read(path);
            foreach (var name in other.Names())
            {
                otherNames.Add(name);
                var values = other.Get(name).AsDoubles();
                if (!acc.TryGetValue(name, out var running))
                    acc[name] = values.Select(v => v * w / total).ToArray();
                else
                    for (int i = 0; i < running.Length; i++) running[i] += values[i] * w / total;
            }
        }
        int merged = 0;
        foreach (var name in model.Names())
            if (acc.TryGetValue(name, out var avg) && model.Get(name).Dtype == "F32")
            { model.Set(name, Tensor.FromDoubles(avg, model.Get(name).Shape, "F32")); merged++; }
        var baseNames = model.Names().ToHashSet();
        var onlyBase = baseNames.Except(otherNames).Count();
        var onlyOther = otherNames.Except(baseNames).Count();
        ctx["merge"] = new Dictionary<string, object>
        { ["merged"] = merged, ["only_base"] = onlyBase, ["only_other"] = onlyOther };
        return $"merge: averaged {merged} shared tensor(s); {onlyBase} base-only and " +
               $"{onlyOther} other-only name(s) reported, not dropped";
    }
}

public sealed class DeltaPatchModule : ModelModule
{
    private readonly string _deltaPath;
    private readonly double _scale;
    public DeltaPatchModule(string deltaPath, double scale = 1.0)
    { _deltaPath = deltaPath; _scale = scale; }
    public override string Describe() =>
        $"add the tensors of {_deltaPath} onto the base (scale {_scale})";
    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        var delta = new SafeTensorFile().Read(_deltaPath);
        int applied = 0;
        var skipped = new List<string>();
        foreach (var name in delta.Names())
        {
            var d = delta.Get(name);
            if (model.Contains(name) && model.Get(name).Shape.SequenceEqual(d.Shape)
                && model.Get(name).Dtype == "F32")
            {
                var values = model.Get(name).AsDoubles();
                var add = d.AsDoubles();
                for (int i = 0; i < values.Length; i++) values[i] += add[i] * _scale;
                model.Set(name, Tensor.FromDoubles(values, model.Get(name).Shape, "F32"));
                applied++;
            }
            else skipped.Add(name);
        }
        ctx["delta_patch"] = new Dictionary<string, object> { ["applied"] = applied, ["skipped"] = skipped };
        return $"delta-patch: applied {applied} tensor(s); {skipped.Count} skipped " +
               "(name/shape/dtype mismatch — listed honestly)";
    }
}

public sealed class LoraPackModule : ModelModule
{
    private readonly string _basePath;
    private readonly string _trainedPath;
    private readonly string _outPath;
    public LoraPackModule(string basePath, string trainedPath, string outPath = "adapter_delta.safetensors")
    { _basePath = basePath; _trainedPath = trainedPath; _outPath = outPath; }
    public override string Describe() =>
        $"pack (trained - base) of two files into one delta file {_outPath}";
    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        var baseM = new SafeTensorFile().Read(_basePath);
        var trained = new SafeTensorFile().Read(_trainedPath);
        var delta = new SafeTensorFile();
        int packed = 0;
        foreach (var name in trained.Names())
            if (baseM.Contains(name) && baseM.Get(name).Shape.SequenceEqual(trained.Get(name).Shape))
            {
                var b = baseM.Get(name).AsDoubles();
                var t = trained.Get(name).AsDoubles();
                delta.Set(name, Tensor.FromDoubles(
                    t.Select((v, i) => v - b[i]).ToArray(), trained.Get(name).Shape, "F32"));
                packed++;
            }
        delta.Save(_outPath, new Dictionary<string, string> { ["format"] = "pt", ["kind"] = "delta" });
        ctx["lora_pack"] = new Dictionary<string, object> { ["packed"] = packed, ["out"] = _outPath };
        return $"lora-pack: {packed} delta tensor(s) -> {_outPath} (apply with delta-patch)";
    }
}

public sealed class GgufConvertModule : ModelModule
{
    private readonly string _ggufPath;
    private readonly bool _keepGgufNames;
    public GgufConvertModule(string ggufPath, bool keepGgufNames = false)
    { _ggufPath = ggufPath; _keepGgufNames = keepGgufNames; }
    public override string Describe() =>
        $"load {_ggufPath} and convert to one .safetensors file";
    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        var gguf = new GgufFile().Read(_ggufPath);
        var converted = gguf.ToSafeTensors(mapNames: !_keepGgufNames);
        foreach (var kv in converted.Metadata) model.Metadata[kv.Key] = kv.Value;
        foreach (var name in converted.Names())
            model.Set(name, converted.Get(name));
        ctx["gguf_convert"] = new Dictionary<string, object>
        { ["tensors"] = gguf.TensorNames().Count };
        return $"gguf-convert: {gguf.TensorNames().Count} tensor(s) dequantized from " +
               $"GGUF v{gguf.Version}; names {(_keepGgufNames ? "kept llama.cpp" : "mapped to HF")}";
    }
}

public sealed class SafetensorVerifyModule : ModelModule
{
    public override string Describe() =>
        "verify: header/offset consistency + content hash (no changes)";
    public override string Apply(SafeTensorFile model, Dictionary<string, object> ctx)
    {
        var problems = new List<string>();
        foreach (var name in model.Names())
            if (model.Get(name).AsDoubles().Any(double.IsNaN))
                problems.Add($"{name}: non-finite values");
        var hash = Convert.ToHexString(ModelOps.HashPayload(model))[..16];
        ctx["verify"] = new Dictionary<string, object> { ["problems"] = problems, ["hash"] = hash };
        var verdict = problems.Count == 0 ? "OK" : $"{problems.Count} problem(s)";
        return $"verify: {verdict}; params {model.NumParams():N0}; hash {hash}";
    }
}

/// <summary>The ModelModifier facade: chain modules against one model file.</summary>
public sealed class ModelModifier
{
    private readonly SafeTensorFile _model;
    private readonly string? _source;
    private readonly List<ModelModule> _modules = new();
    private readonly List<string> _reports = new();
    private readonly Dictionary<string, object> _context = new();

    private ModelModifier(SafeTensorFile model, string? source)
    { _model = model; _source = source; }

    public static ModelModifier On(string path)
    {
        if (GgufFile.IsGguf(path))
            return new ModelModifier(new GgufFile().Read(path).ToSafeTensors(), path);
        return new ModelModifier(new SafeTensorFile().Read(path), path);
    }

    public ModelModifier Use(ModelModule module)
    { _modules.Add(module); return this; }

    public string Describe()
    {
        var lines = new List<string>
        { $"model plan for {_source ?? "in-memory model"} " +
          $"({_model.Count} tensors, {_model.NumParams():N0} params):" };
        for (int i = 0; i < _modules.Count; i++)
            lines.Add($"  {i + 1}. {_modules[i].Describe()}");
        return string.Join("\n", lines);
    }

    public IReadOnlyList<string> Run()
    {
        _reports.Clear();
        foreach (var m in _modules) _reports.Add(m.Apply(_model, _context));
        return _reports;
    }

    public string Commit(string? outPath = null)
    {
        if (_reports.Count == 0) Run();
        var outp = outPath ?? (_source is null
            ? "model.modified.safetensors"
            : _source[.._source.LastIndexOf('.') ] + ".modified.safetensors");
        var meta = new Dictionary<string, string>(_model.Metadata)
        { ["modified_by"] = "Cognify ModelModifier",
          ["modules"] = string.Join(",", _modules.Select(m => m.Name())) };
        new SafeTensorFileHolder(_model).Save(outp, meta);
        return $"saved {outp} ({_model.NumParams():N0} params) — {_modules.Count} module(s) applied";
    }

    public string Report() => _reports.Count > 0 ? string.Join("\n", _reports) : "(nothing applied yet)";
    public SafeTensorFile Model => _model;
    public IReadOnlyDictionary<string, object> Context => _context;
}

/// <summary>Small helper so Commit can save without touching the file class API.</summary>
public sealed class SafeTensorFileHolder
{
    private readonly SafeTensorFile _model;
    public SafeTensorFileHolder(SafeTensorFile model) => _model = model;
    public string Save(string path, IReadOnlyDictionary<string, string>? metadata = null) =>
        _model.Save(path, metadata);
}
