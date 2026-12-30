// ModelMod IO: single-file .safetensors read/write + GGUF v3 subset
// reader, implemented from the format specs (no external deps).
// Mirrors python cognify/modelmod/io.py.
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Cognify.ModelMod;

/// <summary>One tensor in a single .safetensors file (row-major F32/F16).</summary>
public sealed class Tensor
{
    public string Dtype = "F32";
    public int[] Shape = Array.Empty<int>();
    public byte[] Data = Array.Empty<byte>();

    public int NumElements() => Shape.Aggregate(1, (a, b) => a * b);
    public double[] AsDoubles()
    {
        var outp = new double[NumElements()];
        if (Dtype == "F32")
            for (int i = 0; i < outp.Length; i++)
                outp[i] = BitConverter.Int32BitsToSingle(
                    BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan(i * 4)));
        else if (Dtype == "F16")
            for (int i = 0; i < outp.Length; i++)
                outp[i] = ReadF16(Data.AsSpan(i * 2));
        else if (Dtype == "I8")
            for (int i = 0; i < outp.Length; i++) outp[i] = (sbyte)Data[i];
        else throw new NotSupportedException(Dtype);
        return outp;
    }

    public static Tensor FromDoubles(double[] values, int[] shape, string dtype = "F32")
    {
        var t = new Tensor { Dtype = dtype, Shape = shape };
        int n = values.Length;
        if (dtype == "F32")
        {
            t.Data = new byte[n * 4];
            for (int i = 0; i < n; i++)
                BinaryPrimitives.WriteInt32LittleEndian(
                    t.Data.AsSpan(i * 4), BitConverter.SingleToInt32Bits((float)values[i]));
        }
        else if (dtype == "F16")
        {
            t.Data = new byte[n * 2];
            for (int i = 0; i < n; i++)
                WriteF16(t.Data.AsSpan(i * 2), (float)values[i]);
        }
        else if (dtype == "I8")
        {
            t.Data = new byte[n];
            for (int i = 0; i < n; i++)
                t.Data[i] = (byte)Math.Clamp((int)Math.Round(values[i]), -127, 127);
        }
        else throw new NotSupportedException(dtype);
        return t;
    }

    public static Tensor FromInt8(sbyte[] values, int[] shape)
    {
        var t = new Tensor { Dtype = "I8", Shape = shape, Data = new byte[values.Length] };
        for (int i = 0; i < values.Length; i++) t.Data[i] = (byte)values[i];
        return t;
    }

    public static short FloatToF16Bits(float v)
    {
        var bits = (uint)BitConverter.SingleToInt32Bits(v);
        uint sign = (bits >> 16) & 0x8000;
        int exp = (int)((bits >> 23) & 0xFF) - 127 + 15;
        uint mant = (bits >> 13) & 0x3FF;
        if (exp <= 0) return (short)sign;                    // flush to zero
        if (exp >= 31) return (short)(sign | 0x7C00);        // inf
        return (short)(sign | (uint)(exp << 10) | mant);
    }

    public static float ReadF16(ReadOnlySpan<byte> b)
    {
        ushort h = BinaryPrimitives.ReadUInt16LittleEndian(b);
        uint sign = (uint)(h & 0x8000) << 16;
        int exp = (h >> 10) & 0x1F;
        uint mant = (uint)(h & 0x3FF);
        uint bits;
        if (exp == 0) bits = sign;
        else if (exp == 0x1F) bits = sign | 0x7F800000u | (mant << 13);
        else bits = sign | ((uint)(exp + 112) << 23) | (mant << 13);
        return BitConverter.Int32BitsToSingle((int)bits);
    }

    public static void WriteF16(Span<byte> dst, float v) =>
        BinaryPrimitives.WriteUInt16LittleEndian(dst, (ushort)FloatToF16Bits(v));
}

/// <summary>Reader/writer for ONE .safetensors file (spec: u64 header len,
/// JSON header, tensor data). Deterministic byte layout, 8-aligned data.</summary>
public sealed class SafeTensorFile
{
    public Dictionary<string, string> Metadata { get; } = new();
    private readonly Dictionary<string, Tensor> _tensors = new();

    public static bool IsSafeTensor(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> head = stackalloc byte[2];
            return fs.Read(head) == 2 && head[0] == (byte)'{' && head[1] == (byte)'"';
        }
        catch { return false; }
    }

    public SafeTensorFile Read(string path)
    {
        var blob = File.ReadAllBytes(path);
        long hlen = BinaryPrimitives.ReadInt64LittleEndian(blob.AsSpan(0, 8));
        var header = JsonDocument.Parse(
            Encoding.UTF8.GetString(blob, 8, (int)hlen)).RootElement;
        _tensors.Clear();
        Metadata.Clear();
        long dataStart = 8 + hlen;
        foreach (var prop in header.EnumerateObject())
        {
            if (prop.Name == "__metadata__")
            {
                foreach (var kv in prop.Value.EnumerateObject())
                    Metadata[kv.Name] = kv.Value.GetString() ?? "";
                continue;
            }
            var info = prop.Value;
            int start = info.GetProperty("data_offsets")[0].GetInt32();
            int end = info.GetProperty("data_offsets")[1].GetInt32();
            var t = new Tensor
            {
                Dtype = info.GetProperty("dtype").GetString() ?? "F32",
                Shape = info.GetProperty("shape").EnumerateArray()
                    .Select(s => s.GetInt32()).ToArray(),
                Data = blob[(int)(dataStart + start)..(int)(dataStart + end)],
            };
            _tensors[prop.Name] = t;
        }
        return this;
    }

    public IReadOnlyCollection<string> Names() => _tensors.Keys.OrderBy(k => k).ToList();
    public bool Contains(string name) => _tensors.ContainsKey(name);
    public Tensor Get(string name) => _tensors[name];
    public void Set(string name, Tensor t) => _tensors[name] = t;
    public void Remove(string name) => _tensors.Remove(name);
    public long NumParams() => _tensors.Values.Sum(t => t.NumElements());
    public int Count => _tensors.Count;

    public byte[] ToBytes(IReadOnlyDictionary<string, string>? metadata = null)
    {
        var header = new StringBuilder("{");
        bool first = true;
        long offset = 0;
        foreach (var name in Names())
        {
            var t = _tensors[name];
            if (!first) header.Append(',');
            first = false;
            header.Append(JsonSerializer.Serialize(name)).Append(":{")
                .Append("\"dtype\":\"").Append(t.Dtype).Append("\",\"shape\":[")
                .Append(string.Join(",", t.Shape)).Append("],\"data_offsets\":[")
                .Append(offset).Append(',').Append(offset + t.Data.Length)
                .Append("]}");
            offset += t.Data.Length;
        }
        var meta = metadata ?? (IReadOnlyDictionary<string, string>)Metadata;
        if (meta.Count > 0)
        {
            header.Append(",\"__metadata__\":{");
            first = true;
            foreach (var kv in meta.OrderBy(kv => kv.Key))
            {
                if (!first) header.Append(',');
                first = false;
                header.Append(JsonSerializer.Serialize(kv.Key)).Append(':')
                    .Append(JsonSerializer.Serialize(kv.Value));
            }
            header.Append('}');
        }
        header.Append('}');
        var headerBytes = Encoding.UTF8.GetBytes(header.ToString());
        var pad = (8 + headerBytes.Length) % 8 == 0 ? 0 : 8 - (8 + headerBytes.Length) % 8;
        var all = new byte[8 + headerBytes.Length + pad + offset];
        BinaryPrimitives.WriteInt64LittleEndian(
            all.AsSpan(0, 8), headerBytes.Length + pad);
        Encoding.UTF8.GetBytes(header.ToString(), 0, header.Length,
            all, 8);
        for (int i = 0; i < pad; i++) all[8 + headerBytes.Length + i] = (byte)' ';
        long cursor = 8 + headerBytes.Length + pad;
        foreach (var name in Names())
        {
            Array.Copy(_tensors[name].Data, 0, all, cursor, _tensors[name].Data.Length);
            cursor += _tensors[name].Data.Length;
        }
        return all;
    }

    public string Save(string path, IReadOnlyDictionary<string, string>? metadata = null)
    {
        File.WriteAllBytes(path, ToBytes(metadata));
        return path;
    }
}

/// <summary>GGUF v3 subset reader/writer (llama.cpp): F32/F16/BF16/I8/Q8_0
/// tensors, scalar and array KVs. Mirrors python modelmod/io.py.</summary>
public sealed class GgufFile
{
    public int Version = 3;
    public Dictionary<string, object> Kv = new();
    public Dictionary<string, (int[] Dims, int Type, long Offset)> TensorInfos = new();
    private byte[] _data = Array.Empty<byte>();
    public int Alignment = 32;
    public string? SourcePath;

    private const int GgmlF32 = 0, GgmlF16 = 1, GgmlQ8 = 8, GgmlI8 = 24, GgmlBf16 = 30;
    public static bool IsGguf(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> magic = stackalloc byte[4];
            if (fs.Read(magic) != 4) return false;
            return magic[0] == (byte)'G' && magic[1] == (byte)'G'
                && magic[2] == (byte)'U' && magic[3] == (byte)'F';
        }
        catch { return false; }
    }

    public GgufFile Read(string path)
    {
        var blob = File.ReadAllBytes(path);
        SourcePath = path;
        int pos = 0;
        if (blob[0] != (byte)'G' || blob[1] != (byte)'G' || blob[2] != (byte)'U' || blob[3] != (byte)'F')
            throw new InvalidDataException("not a GGUF file (bad magic)");
        pos = 4;
        Version = (int)ReadU32(blob, ref pos);
        long nTensors = (long)ReadU64(blob, ref pos);
        long nKv = (long)ReadU64(blob, ref pos);
        for (long i = 0; i < nKv; i++)
        {
            var key = ReadString(blob, ref pos);
            var value = ReadValue(blob, ref pos);
            Kv[key] = value;
        }
        Alignment = Kv.TryGetValue("general.alignment", out var al) ? Convert.ToInt32(al) : 32;
        for (long i = 0; i < nTensors; i++)
        {
            var name = ReadString(blob, ref pos);
            int nDims = (int)ReadU32(blob, ref pos);
            var dims = new int[nDims];
            for (int d = 0; d < nDims; d++) dims[d] = (int)ReadU64(blob, ref pos);
            int type = (int)ReadU32(blob, ref pos);
            long offset = (long)ReadU64(blob, ref pos);
            TensorInfos[name] = (dims, type, offset);
        }
        long dataStart = (pos + Alignment - 1) / Alignment * Alignment;
        _data = blob[(int)dataStart..];
        return this;
    }

    public IReadOnlyCollection<string> TensorNames() => TensorInfos.Keys.OrderBy(k => k).ToList();

    public double[] TensorValues(string name)
    {
        var (dims, type, offset) = TensorInfos[name];
        int n = dims.Aggregate(1, (a, b) => a * b);
        var raw = _data.AsSpan((int)offset);
        var outp = new double[n];
        switch (type)
        {
            case GgmlF32:
                for (int i = 0; i < n; i++)
                    outp[i] = BitConverter.Int32BitsToSingle(
                        BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(i * 4)));
                break;
            case GgmlF16:
                for (int i = 0; i < n; i++)
                    outp[i] = Tensor.ReadF16(raw.Slice(i * 2));
                break;
            case GgmlBf16:
                for (int i = 0; i < n; i++)
                {
                    uint bits = (uint)BinaryPrimitives.ReadUInt16LittleEndian(raw.Slice(i * 2)) << 16;
                    outp[i] = BitConverter.Int32BitsToSingle((int)bits);
                }
                break;
            case GgmlI8:
                for (int i = 0; i < n; i++) outp[i] = (sbyte)raw[i];
                break;
            case GgmlQ8:
            {
                int blocks = n / 32;
                for (int b = 0; b < blocks; b++)
                {
                    var block = raw.Slice(b * 34, 34);
                    float scale = Tensor.ReadF16(block.Slice(0, 2));
                    for (int i = 0; i < 32; i++)
                        outp[b * 32 + i] = (sbyte)block[2 + i] * scale;
                }
                break;
            }
            default:
                throw new NotSupportedException($"GGML tensor type {type} (F32/F16/BF16/I8/Q8_0 supported)");
        }
        return outp;
    }

    public SafeTensorFile ToSafeTensors(bool mapNames = true)
    {
        var st = new SafeTensorFile();
        st.Metadata["format"] = "pt";
        st.Metadata["source"] = "gguf-v3";
        st.Metadata["converted_from"] = SourcePath ?? "memory";
        foreach (var name in TensorNames())
        {
            var arr = TensorValues(name);
            int n = arr.Length;
            var dims = TensorInfos[name].Dims;
            int rows = dims.Length == 2 ? dims[1] : n;   // GGUF dims are reversed
            int cols = dims.Length == 2 ? dims[0] : 1;
            st.Set(mapNames ? NameMap.GgufToHf(name) : name,
                Tensor.FromDoubles(arr, new[] { rows, cols }));
        }
        return st;
    }

    // -- writing ---------------------------------------------------------
    public string Write(string path, Dictionary<string, Tensor> tensors,
        Dictionary<string, object>? kv = null, string tensorType = "F32")
    {
        var all = new List<byte>();
        void Put(byte[] bytes) => all.AddRange(bytes);
        void U32(uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); Put(b); }
        void U64(ulong v) { var b = new byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(b, v); Put(b); }
        void Str(string s)
        {
            var raw = Encoding.UTF8.GetBytes(s);
            U64((ulong)raw.Length);
            Put(raw);
        }
        all.AddRange(new[] { (byte)'G', (byte)'G', (byte)'U', (byte)'F' });
        U32(3);
        U64((ulong)tensors.Count);
        var allKv = new Dictionary<string, object> { ["general.alignment"] = 32 };
        if (kv is not null) foreach (var kv2 in kv) allKv[kv2.Key] = kv2.Value;
        U64((ulong)allKv.Count);
        foreach (var (key, value) in allKv.OrderBy(k2 => k2.Key))
        {
            Str(key);
            WriteKvValue(value, all, U32, U64, Str);
        }
        int type = tensorType switch { "F16" => GgmlF16, "Q8_0" => GgmlQ8, _ => GgmlF32 };
        var data = new List<byte>();
        var offsets = new Dictionary<string, long>();
        foreach (var (name, t) in tensors.OrderBy(k2 => k2.Key))
        {
            while (data.Count % 32 != 0) data.Add(0);
            offsets[name] = data.Count;
            Str(name);
            U32((uint)t.Shape.Length);
            foreach (var d in t.Shape.Reverse()) U64((ulong)d);
            U32((uint)type);
            U64((ulong)offsets[name]);
        }
        long dataStart = (all.Count + 31) / 32 * 32;
        while (all.Count < dataStart) all.Add(0);
        foreach (var (name, t0) in tensors.OrderBy(k2 => k2.Key))
        {
            var t = t0;
            if (type == GgmlF32 && t.Dtype != "F32")
                t = Tensor.FromDoubles(t.AsDoubles(), t.Shape, "F32");
            if (type == GgmlF16 && t.Dtype != "F16")
                t = Tensor.FromDoubles(t.AsDoubles(), t.Shape, "F16");
            if (type == GgmlQ8)
            {
                var values = t.AsDoubles();
                var packed = QuantizeQ8(values);
                data.AddRange(packed);
            }
            else data.AddRange(t.Data);
        }
        all.AddRange(data);
        File.WriteAllBytes(path, all.ToArray());
        return path;
    }

    public static byte[] QuantizeQ8(double[] values)
    {
        int blocks = (values.Length + 31) / 32;
        var outp = new byte[blocks * 34];
        for (int b = 0; b < blocks; b++)
        {
            double max = 0;
            for (int i = 0; i < 32; i++)
            {
                int idx = b * 32 + i;
                if (idx < values.Length) max = Math.Max(max, Math.Abs(values[idx]));
            }
            float scale = (float)(max / 127.0);
            if (scale == 0) scale = 1e-12f;
            Tensor.WriteF16(outp.AsSpan(b * 34, 2), scale);
            for (int i = 0; i < 32; i++)
            {
                int idx = b * 32 + i;
                double v = idx < values.Length ? values[idx] : 0.0;
                outp[b * 34 + 2 + i] = (byte)Math.Clamp(
                    (int)Math.Round(v / scale), -127, 127);
            }
        }
        return outp;
    }

    private static void WriteKvValue(object value, List<byte> all, Action<uint> u32,
        Action<ulong> u64, Action<string> str)
    {
        void Put64(ulong v)
        {
            var b = new byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(b, v);
            all.AddRange(b);
        }
        switch (value)
        {
            case string s:
                u32(8); str(s); break;
            case bool b:
                u32(7); all.AddRange(new[] { (byte)(b ? 1 : 0) }); break;
            case int i:
                u32(10); Put64((ulong)i); break;
            case long l:
                u32(10); Put64((ulong)l); break;
            case double d:
                u32(12); Put64((ulong)BitConverter.DoubleToInt64Bits(d)); break;
            case List<object> list:
                u32(9);
                u32(list.All(v => v is int) ? 4u : list.All(v => v is double) ? 12u : 8u);
                u64((ulong)list.Count);
                foreach (var v in list) WriteKvValue(v, all, u32, u64, str);
                break;
            default:
                throw new NotSupportedException($"KV value {value}");
        }
    }

    private static uint ReadU32(byte[] blob, ref int pos)
    {
        var v = BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(pos, 4));
        pos += 4;
        return v;
    }

    private static ulong ReadU64(byte[] blob, ref int pos)
    {
        var v = BinaryPrimitives.ReadUInt64LittleEndian(blob.AsSpan(pos, 8));
        pos += 8;
        return v;
    }

    private static string ReadString(byte[] blob, ref int pos)
    {
        long n = (long)ReadU64(blob, ref pos);
        var s = Encoding.UTF8.GetString(blob, pos, (int)n);
        pos += (int)n;
        return s;
    }

    private object ReadValue(byte[] blob, ref int pos)
    {
        uint type = ReadU32(blob, ref pos);
        if (type == 9)
        {
            uint etype = ReadU32(blob, ref pos);
            long count = (long)ReadU64(blob, ref pos);
            var list = new List<object>();
            for (long i = 0; i < count; i++)
            {
                var scalar = ReadScalar(blob, ref pos, etype);
                list.Add(scalar);
            }
            return list;
        }
        return ReadScalar(blob, ref pos, type);
    }

    private object ReadScalar(byte[] blob, ref int pos, uint type)
    {
        switch (type)
        {
            case 0: return (sbyte)blob[pos++];
            case 1: return (byte)blob[pos++];
            case 2: { var v = BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(pos, 2)); pos += 2; return v; }
            case 3: { var v = BinaryPrimitives.ReadInt16LittleEndian(blob.AsSpan(pos, 2)); pos += 2; return v; }
            case 4: return ReadU32(blob, ref pos);
            case 5: { var v = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(pos, 4)); pos += 4; return v; }
            case 6: return BitConverter.Int32BitsToSingle((int)ReadU32(blob, ref pos));
            case 7: return blob[pos++] != 0;
            case 8: return ReadString(blob, ref pos);
            case 10: return ReadU64(blob, ref pos);
            case 11: { var v = BinaryPrimitives.ReadInt64LittleEndian(blob.AsSpan(pos, 8)); pos += 8; return v; }
            case 12: return BitConverter.Int64BitsToDouble((long)ReadU64(blob, ref pos));
            default: throw new NotSupportedException($"GGUF value type {type}");
        }
    }
}

/// <summary>llama.cpp <-> huggingface tensor-name mapping (llama arch).</summary>
public static class NameMap
{
    private static readonly (string Gguf, string Hf)[] Table =
    {
        ("blk.{0}.attn_q.weight", "model.layers.{0}.self_attn.q_proj.weight"),
        ("blk.{0}.attn_k.weight", "model.layers.{0}.self_attn.k_proj.weight"),
        ("blk.{0}.attn_v.weight", "model.layers.{0}.self_attn.v_proj.weight"),
        ("blk.{0}.attn_output.weight", "model.layers.{0}.self_attn.o_proj.weight"),
        ("blk.{0}.ffn_gate.weight", "model.layers.{0}.mlp.gate_proj.weight"),
        ("blk.{0}.ffn_up.weight", "model.layers.{0}.mlp.up_proj.weight"),
        ("blk.{0}.ffn_down.weight", "model.layers.{0}.mlp.down_proj.weight"),
        ("blk.{0}.attn_norm.weight", "model.layers.{0}.input_layernorm.weight"),
        ("blk.{0}.ffn_norm.weight", "model.layers.{0}.post_attention_layernorm.weight"),
    };

    private static readonly Dictionary<string, string> Simple = new(StringComparer.Ordinal)
    { ["token_embd.weight"] = "model.embed_tokens.weight",
      ["output.weight"] = "lm_head.weight",
      ["output_norm.weight"] = "model.norm.weight" };

    private static readonly Dictionary<string, string> SimpleInv =
        Simple.ToDictionary(kv => kv.Value, kv => kv.Key);

    public static string GgufToHf(string name)
    {
        if (Simple.TryGetValue(name, out var hit)) return hit;
        foreach (var (gguf, hf) in Table)
        {
            var prefix = gguf[..gguf.IndexOf("{0}", StringComparison.Ordinal)];
            var suffix = gguf[(gguf.IndexOf("{0}", StringComparison.Ordinal) + 3)..];
            if (name.StartsWith(prefix, StringComparison.Ordinal)
                && name.EndsWith(suffix, StringComparison.Ordinal))
            {
                var layer = name[prefix.Length..^suffix.Length];
                return hf.Replace("{0}", layer);
            }
        }
        return name;
    }

    public static string HfToGguf(string name)
    {
        if (SimpleInv.TryGetValue(name, out var hit)) return hit;
        foreach (var (gguf, hf) in Table)
        {
            var prefix = hf[..hf.IndexOf("{0}", StringComparison.Ordinal)];
            var suffix = hf[(hf.IndexOf("{0}", StringComparison.Ordinal) + 3)..];
            if (name.StartsWith(prefix, StringComparison.Ordinal)
                && name.EndsWith(suffix, StringComparison.Ordinal))
            {
                var layer = name[prefix.Length..^suffix.Length];
                return gguf.Replace("{0}", layer);
            }
        }
        return name;
    }
}
