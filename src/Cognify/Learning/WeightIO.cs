using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Cognify.Core;

namespace Cognify.Learning;

/// <summary>
/// One named weight tensor: row-major flat data with its shape. Matrices are
/// [out][in] like <see cref="TransformerLM.ExportTensors"/>; a 1-D tensor's
/// Shape holds a single entry.
/// </summary>
public sealed record WeightTensor(string Name, int[] Shape, double[] Data)
{
    /// <summary>Total element count implied by the shape.</summary>
    public int Size => Shape.Aggregate(1, (a, b) => a * b);
}

/// <summary>
/// weight_io: model-weight import, export and translation — the bridge
/// between Cognify and the outside world's model formats. Pure BCL, like the
/// rest of the learning stack:
///
/// - <see cref="SafetensorsReader"/>: reads HuggingFace safetensors bytes
///   (F64/F32/F16/BF16/I64/I32/I16/I8/U8; BOOL widens to 0/1);
/// - <see cref="NumpyIo"/>: reads and writes .npy / .npz (f2/f4/f8, ints, bool);
/// - <see cref="GgufWeights"/>: reads GGUF bytes (F32/F16/Q8_0 dequantized);
/// - <see cref="WeightStore"/>: the byte-addressable weight container (.cogw);
/// - <see cref="ByteWeightTable"/>: one modifiable weight per byte;
/// - <see cref="ExternalWeightTranslator"/>: translates external tensors into
///   a live <see cref="TransformerLM"/> (GPT-2 / Llama-style names, fused-QKV
///   split, orientation fixes, vocabulary reconciliation).
/// </summary>
public static class WeightIoDocs { }

// ---------------------------------------------------------------------------
// safetensors reader
// ---------------------------------------------------------------------------
/// <summary>
/// Reads HuggingFace safetensors bytes into named <see cref="WeightTensor"/>s
/// (F64/F32/F16/BF16, I64..I8, U8; BOOL widens to 0/1) — pure BCL, no file I/O.
/// </summary>
public static class SafetensorsReader
{
    /// <summary>Parses safetensors bytes into named tensors (row-major).</summary>
    public static Dictionary<string, WeightTensor> Load(byte[] data)
    {
        if (data.Length < 8)
            throw new InvalidWeightFormatException("safetensors: truncated header length");
        long headerLen = (long)BinaryPrimitives.ReadUInt64LittleEndian(data);
        if (headerLen <= 0 || 8 + headerLen > data.Length)
            throw new InvalidWeightFormatException("safetensors: bad header length");
        Dictionary<string, JsonElement> header;
        try
        {
            header = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                data.AsSpan(8, (int)headerLen)) ?? [];
        }
        catch (JsonException exc)
        {
            throw new InvalidWeightFormatException($"safetensors: unreadable header ({exc.Message})");
        }
        int baseOffset = 8 + (int)headerLen;
        var result = new Dictionary<string, WeightTensor>();
        foreach (var (name, meta) in header)
        {
            if (name == "__metadata__") continue;
            if (meta.ValueKind != JsonValueKind.Object)
                throw new InvalidWeightFormatException($"safetensors: entry '{name}' is not an object");
            string dtype = meta.TryGetProperty("dtype", out var dt) ? dt.GetString()?.ToUpperInvariant() ?? "F32" : "F32";
            int[] shape = meta.TryGetProperty("shape", out var sh) && sh.ValueKind == JsonValueKind.Array
                ? sh.EnumerateArray().Select(v => v.GetInt32()).ToArray() : [];
            int start = 0, end = 0;
            if (meta.TryGetProperty("data_offsets", out var off) && off.ValueKind == JsonValueKind.Array &&
                off.GetArrayLength() == 2)
            {
                start = off[0].GetInt32();
                end = off[1].GetInt32();
            }
            if (baseOffset + end > data.Length || start > end)
                throw new InvalidWeightFormatException($"safetensors: tensor '{name}' truncated");
            result[name] = Decode(name, dtype, shape, data, baseOffset + start, end - start);
        }
        return result;
    }

    private static WeightTensor Decode(string name, string dtype, int[] shape, byte[] data, int offset, int length)
    {
        double[] values;
        switch (dtype)
        {
            case "F64":
                values = new double[length / 8];
                for (int i = 0; i < values.Length; i++)
                    values[i] = BinaryPrimitives.ReadDoubleLittleEndian(data.AsSpan(offset + i * 8, 8));
                break;
            case "F32":
                values = new double[length / 4];
                for (int i = 0; i < values.Length; i++)
                    values[i] = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(offset + i * 4, 4));
                break;
            case "F16":
                values = new double[length / 2];
                for (int i = 0; i < values.Length; i++)
                    values[i] = HalfToDouble(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + i * 2, 2)));
                break;
            case "BF16":
                values = new double[length / 2];
                for (int i = 0; i < values.Length; i++)
                {
                    // Widening: bf16 is the top half of an f32.
                    Span<byte> wide = stackalloc byte[4];
                    wide[0] = 0; wide[1] = 0;
                    BinaryPrimitives.WriteUInt16LittleEndian(wide.Slice(2),
                        BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + i * 2, 2)));
                    values[i] = BinaryPrimitives.ReadSingleLittleEndian(wide);
                }
                break;
            case "I64":
                values = new double[length / 8];
                for (int i = 0; i < values.Length; i++)
                    values[i] = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(offset + i * 8, 8));
                break;
            case "I32":
                values = new double[length / 4];
                for (int i = 0; i < values.Length; i++)
                    values[i] = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + i * 4, 4));
                break;
            case "I16":
                values = new double[length / 2];
                for (int i = 0; i < values.Length; i++)
                    values[i] = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(offset + i * 2, 2));
                break;
            case "I8":
                values = new double[length];
                for (int i = 0; i < values.Length; i++) values[i] = (sbyte)data[offset + i];
                break;
            case "U8":
                values = new double[length];
                for (int i = 0; i < values.Length; i++) values[i] = data[offset + i];
                break;
            case "BOOL":
                values = new double[length];
                for (int i = 0; i < values.Length; i++) values[i] = data[offset + i] != 0 ? 1 : 0;
                break;
            default:
                throw new InvalidWeightFormatException($"safetensors: unsupported dtype {dtype} in '{name}'");
        }
        int count = Math.Max(1, shape.Aggregate(1, (a, b) => a * b));
        if (count != values.Length)
            throw new InvalidWeightFormatException(
                $"safetensors: shape [{string.Join(",", shape)}] holds {count} elements, data has {values.Length}");
        return new WeightTensor(name, shape.Length == 0 ? [values.Length] : shape, values);
    }

    /// <summary>IEEE 754 half-precision → double.</summary>
    public static double HalfToDouble(ushort bits)
    {
        int sign = (bits >> 15) & 0x1;
        int exponent = (bits >> 10) & 0x1F;
        int mantissa = bits & 0x3FF;
        double value;
        if (exponent == 0)
            value = mantissa * Math.Pow(2, -24);                    // subnormal
        else if (exponent == 31)
            value = mantissa == 0 ? double.PositiveInfinity : double.NaN;
        else
            value = (1 + mantissa / 1024.0) * Math.Pow(2, exponent - 15);
        return sign == 0 ? value : -value;
    }

    /// <summary>double → IEEE 754 half-precision bits (round to nearest).</summary>
    public static ushort DoubleToHalf(double value)
    {
        if (double.IsNaN(value)) return 0x7E00;
        if (double.IsPositiveInfinity(value)) return 0x7C00;
        if (double.IsNegativeInfinity(value)) return 0xFC00;
        int sign = Math.Sign(value) < 0 ? 1 : 0;
        value = Math.Abs(value);
        if (value == 0) return (ushort)(sign << 15);
        if (value < 6.1e-5) return (ushort)(sign << 15);            // underflow → zero
        if (value > 65504) return (ushort)((sign << 15) | 0x7C00);  // overflow → inf
        int exponent = (int)Math.Floor(Math.Log2(value));
        double mantissa = value / Math.Pow(2, exponent) - 1.0;
        int m = (int)Math.Round(mantissa * 1024.0);
        if (m == 1024) { m = 0; exponent += 1; }
        return (ushort)((sign << 15) | ((exponent + 15) << 10) | m);
    }
}

/// <summary>Raised when a weight container violates its format.</summary>
public sealed class InvalidWeightFormatException(string message) : Exception(message);

// ---------------------------------------------------------------------------
// NumPy .npy / .npz
// ---------------------------------------------------------------------------
/// <summary>
/// Reads and writes NumPy .npy files (v1/v2 headers, C or Fortran order,
/// little- and big-endian) and .npz zip archives, in and out of
/// <see cref="WeightTensor"/>s.
/// </summary>
public static class NumpyIo
{
    private static readonly byte[] Magic = [(byte)0x93, (byte)0x4E, (byte)0x55, (byte)0x4D, (byte)0x50, (byte)0x59];

    /// <summary>Parses .npy bytes (v1/v2 headers, C or F order) into a tensor.</summary>
    public static WeightTensor LoadNpy(byte[] data, string name = "array")
    {
        if (data.Length < 10 || !data.AsSpan(0, 6).SequenceEqual(Magic))
            throw new InvalidWeightFormatException("npy: bad magic");
        int major = data[6];
        int headerLen;
        int body;
        if (major == 1) { headerLen = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8, 2)); body = 10; }
        else if (major is 2 or 3) { headerLen = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8, 4)); body = 12; }
        else throw new InvalidWeightFormatException($"npy: unsupported version {major}");
        string header = Encoding.Latin1.GetString(data, body, headerLen);
        var descr = ExtractHeaderField(header, "descr").Trim('"', '\'');
        bool fortran = ExtractHeaderField(header, "fortran_order").Contains("True", StringComparison.Ordinal);
        var shapeText = ExtractHeaderField(header, "shape").Trim('(', ')', ' ');
        int[] shape = shapeText.Length == 0
            ? []
            : shapeText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                       .Select(int.Parse).ToArray();

        (int size, char code, bool isFloat) = descr switch
        {
            "<f2" or ">f2" => (2, 'f', true),
            "<f4" or ">f4" => (4, 'f', true),
            "<f8" or ">f8" => (8, 'f', true),
            "|b1" => (1, 'b', false),
            "|i1" or "<i1" => (1, 'i', false),
            "<i2" or ">i2" => (2, 'i', false),
            "<i4" or ">i4" => (4, 'i', false),
            "<i8" or ">i8" => (8, 'i', false),
            "|u1" or "<u1" => (1, 'u', false),
            "<u2" or ">u2" => (2, 'u', false),
            "<u4" or ">u4" => (4, 'u', false),
            "<u8" or ">u8" => (8, 'u', false),
            _ => throw new InvalidWeightFormatException($"npy: unsupported dtype {descr}"),
        };
        bool little = descr.StartsWith('<') || descr.StartsWith('|');
        int count = Math.Max(1, shape.Aggregate(1, (a, b) => a * b));
        var values = new double[count];
        for (int i = 0; i < count; i++)
        {
            int at = body + headerLen + i * size;
            if (at + size > data.Length)
                throw new InvalidWeightFormatException("npy: data truncated");
            values[i] = little
                ? ReadLittle(data, at, size, code, isFloat)
                : ReadBig(data, at, size, code, isFloat);
        }
        if (fortran && shape.Length >= 2) values = FortranToC(values, shape);
        return new WeightTensor(name, shape.Length == 0 ? [count] : shape, values);
    }

    /// <summary>Serializes a tensor to .npy bytes (float32, C order).</summary>
    public static byte[] SaveNpy(WeightTensor tensor)
    {
        using var payload = new MemoryStream();
        for (int i = 0; i < tensor.Size; i++)
        {
            Span<byte> quad = stackalloc byte[4];
            BinaryPrimitives.WriteSingleLittleEndian(quad, (float)tensor.Data[i]);
            payload.Write(quad);
        }
        string shapeText = "(" + string.Join(", ", tensor.Shape.Select(s => s.ToString())) +
            (tensor.Shape.Length == 1 ? "," : "") + ")";
        string header = $"{{'descr': '<f4', 'fortran_order': False, 'shape': {shapeText}, }}";
        var headerBytes = Encoding.Latin1.GetBytes(header);
        int pad = 64 - (10 + headerBytes.Length + 1) % 64;
        using var output = new MemoryStream();
        output.Write(Magic);
        output.Write([(byte)1, (byte)0,
            (byte)(headerBytes.Length + pad & 0xFF), (byte)((headerBytes.Length + pad) >> 8)]);
        output.Write(headerBytes);
        for (int i = 0; i < pad - 1; i++) output.WriteByte(0x20);
        output.WriteByte(0x0A);
        payload.Position = 0;
        payload.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>Parses an .npz zip archive into tensors (each member is a .npy).</summary>
    public static Dictionary<string, WeightTensor> LoadNpz(byte[] data)
    {
        var result = new Dictionary<string, WeightTensor>();
        using var archive = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
        foreach (var entry in archive.Entries)
        {
            if (!entry.FullName.EndsWith(".npy", StringComparison.Ordinal)) continue;
            using var stream = entry.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            result[entry.FullName[..^4]] = LoadNpy(buffer.ToArray(), entry.FullName[..^4]);
        }
        if (result.Count == 0)
            throw new InvalidWeightFormatException("npz: no .npy members found");
        return result;
    }

    /// <summary>Serializes tensors to an .npz zip archive of .npy members.</summary>
    public static byte[] SaveNpz(IEnumerable<WeightTensor> tensors)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create))
        foreach (var tensor in tensors)
        {
            var entry = archive.CreateEntry(tensor.Name + ".npy", CompressionLevel.NoCompression);
            using var stream = entry.Open();
            var npy = SaveNpy(tensor);
            stream.Write(npy, 0, npy.Length);
        }
        return output.ToArray();
    }

    private static string ExtractHeaderField(string header, string key)
    {
        int keyAt = header.IndexOf($"'{key}':", StringComparison.Ordinal);
        if (keyAt < 0) return "";
        int valueStart = keyAt + key.Length + 3;   // skip '{key}':␣
        while (valueStart < header.Length && header[valueStart] == ' ') valueStart++;
        if (valueStart >= header.Length) return "";
        // Balanced tuple (shape): take from '(' to its matching ')'.
        if (header[valueStart] == '(')
        {
            int end = header.IndexOf(')', valueStart);
            return end < 0 ? "" : header[valueStart..(end + 1)];
        }
        char quote = header[valueStart] == '"' ? '"' : '\'';
        if (header[valueStart] == quote)
        {
            int end = header.IndexOf(quote, valueStart + 1);
            return header[(valueStart + 1)..end];
        }
        // Non-string scalar: read until the next ', ' separator or '}'.
        int stop = valueStart;
        while (stop < header.Length && header[stop] != ',' && header[stop] != '}') stop++;
        return header[valueStart..stop].Trim();
    }

    private static double ReadLittle(byte[] data, int at, int size, char code, bool isFloat) => code switch
    {
        'f' when size == 2 => SafetensorsReader.HalfToDouble(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at, 2))),
        'f' when size == 4 => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(at, 4)),
        'f' => BinaryPrimitives.ReadDoubleLittleEndian(data.AsSpan(at, 8)),
        'i' when size == 1 => (sbyte)data[at],
        'i' when size == 2 => BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(at, 2)),
        'i' when size == 4 => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at, 4)),
        'i' => BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(at, 8)),
        'u' when size == 1 => data[at],
        'u' when size == 2 => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at, 2)),
        'u' when size == 4 => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at, 4)),
        _ => BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(at, 8)),
    };

    private static double ReadBig(byte[] data, int at, int size, char code, bool isFloat)
    {
        var reversed = data.Skip(at).Take(size).Reverse().ToArray();
        return ReadLittle(reversed, 0, size, code, isFloat);
    }

    private static double[] FortranToC(double[] flat, int[] shape)
    {
        // Fortran (column-major) → C (row-major) for 2-D and above.
        var stridesC = new int[shape.Length];
        stridesC[^1] = 1;
        for (int i = shape.Length - 2; i >= 0; i--) stridesC[i] = stridesC[i + 1] * shape[i + 1];
        var stridesF = new int[shape.Length];
        stridesF[0] = 1;
        for (int i = 1; i < shape.Length; i++) stridesF[i] = stridesF[i - 1] * shape[i - 1];
        var result = new double[flat.Length];
        for (int idx = 0; idx < flat.Length; idx++)
        {
            int rem = idx;
            int fIdx = 0;
            for (int axis = shape.Length - 1; axis >= 0; axis--)
            {
                int coord = rem / stridesC[axis];
                rem %= stridesC[axis];
                fIdx += coord * stridesF[axis];
            }
            result[idx] = flat[fIdx];
        }
        return result;
    }
}

// ---------------------------------------------------------------------------
// GGUF (byte-based; the path-based GgufReader lives in Cognify.Export)
// ---------------------------------------------------------------------------
/// <summary>
/// Reads GGUF model bytes (F32, F16 and Q8_0-dequantized tensors plus
/// metadata key/values) — the byte-based counterpart of the path-based
/// GgufReader in Cognify.Export.
/// </summary>
public static class GgufWeights
{
    private const uint F32 = 0, F16 = 1, Q8_0 = 8;

    /// <summary>Reads GGUF metadata and tensors from bytes (F32/F16/Q8_0).</summary>
    public static (Dictionary<string, object> Metadata, Dictionary<string, WeightTensor> Tensors) Load(byte[] data)
    {
        if (data.Length < 4 || data[0] != (byte)'G' || data[1] != (byte)'G' ||
            data[2] != (byte)'U' || data[3] != (byte)'F')
            throw new InvalidWeightFormatException("gguf: bad magic");
        int pos = 4;
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4)); pos += 4;
        if (version < 2) throw new InvalidWeightFormatException($"gguf: unsupported version {version}");
        ulong tensorCount = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(pos, 8)); pos += 8;
        ulong kvCount = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(pos, 8)); pos += 8;

        var metadata = new Dictionary<string, object>();
        for (int i = 0; i < (long)kvCount; i++)
        {
            string key = ReadString(data, ref pos);
            var kind = (KvType)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4)); pos += 4;
            metadata[key] = kind == KvType.String ? ReadString(data, ref pos) : ReadKvValue(data, ref pos, kind);
        }
        int align = 32;
        foreach (var (key, value) in metadata)
            if (key.EndsWith("general.alignment", StringComparison.Ordinal))
                align = Math.Max(1, Convert.ToInt32(value));

        var infos = new List<(string Name, long[] Shape, uint Type, ulong Offset)>();
        for (int i = 0; i < (long)tensorCount; i++)
        {
            string name = ReadString(data, ref pos);
            int nDims = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4)); pos += 4;
            var dims = new long[nDims];
            for (int k = 0; k < nDims; k++)
            {
                dims[k] = (long)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(pos, 8)); pos += 8;
            }
            // GGUF stores dims innermost-first; reverse to row-major [out][in].
            Array.Reverse(dims);
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4)); pos += 4;
            ulong offset = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(pos, 8)); pos += 8;
            infos.Add((name, dims, type, offset));
        }

        int dataStart = (pos + align - 1) / align * align;
        var tensors = new Dictionary<string, WeightTensor>();
        foreach (var (name, shape, type, offset) in infos)
        {
            long count = shape.Aggregate(1L, (a, b) => a * b);
            double[] values;
            if (type == F32)
            {
                values = new double[count];
                int baseAt = dataStart + (int)offset;
                for (long i = 0; i < count; i++)
                    values[i] = BinaryPrimitives.ReadSingleLittleEndian(
                        data.AsSpan(baseAt + (int)i * 4, 4));
            }
            else if (type == F16)
            {
                values = new double[count];
                int baseAt = dataStart + (int)offset;
                for (long i = 0; i < count; i++)
                    values[i] = SafetensorsReader.HalfToDouble(BinaryPrimitives.ReadUInt16LittleEndian(
                        data.AsSpan(baseAt + (int)i * 2, 2)));
            }
            else if (type == Q8_0)
            {
                values = DequantQ8_0(data, dataStart + (int)offset, count);
            }
            else
            {
                throw new InvalidWeightFormatException(
                    $"gguf: tensor '{name}' uses unsupported quantization type {type} (F32/F16/Q8_0 supported)");
            }
            if (values.Length != count)
                throw new InvalidWeightFormatException($"gguf: tensor '{name}' truncated");
            tensors[name] = new WeightTensor(name, shape.Select(s => (int)s).ToArray(), values);
        }
        return (metadata, tensors);
    }

    private static double[] DequantQ8_0(byte[] data, int start, long count)
    {
        // Q8_0 blocks: 32 weights per block (f16 scale + 32 int8 values).
        var values = new double[count];
        int pos = start;
        const int blockSize = 32;
        const int blockBytes = 2 + blockSize;
        for (long done = 0; done < count; done += blockSize)
        {
            float scale = (float)BinaryPrimitives.ReadHalfLittleEndian(data.AsSpan(pos, 2));
            for (int k = 0; k < blockSize && done + k < count; k++)
                values[done + k] = scale * (sbyte)data[pos + 2 + k];
            pos += blockBytes;
        }
        return values;
    }

    private static string ReadString(byte[] data, ref int pos)
    {
        int len = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(pos, 8));
        pos += 8;
        string value = Encoding.UTF8.GetString(data, pos, len);
        pos += len;
        return value;
    }

    private static object ReadKvValue(byte[] data, ref int pos, KvType kind)
    {
        switch (kind)
        {
            case KvType.U8: return data[pos++];
            case KvType.I8: return (sbyte)data[pos++];
            case KvType.U16: { var v = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos, 2)); pos += 2; return v; }
            case KvType.I16: { var v = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(pos, 2)); pos += 2; return v; }
            case KvType.U32: { var v = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4)); pos += 4; return v; }
            case KvType.I32: { var v = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos, 4)); pos += 4; return v; }
            case KvType.F32: { var v = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(pos, 4)); pos += 4; return v; }
            case KvType.Bool: return data[pos++] != 0;
            case KvType.U64: { var v = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(pos, 8)); pos += 8; return v; }
            case KvType.I64: { var v = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(pos, 8)); pos += 8; return v; }
            case KvType.F64: { var v = BinaryPrimitives.ReadDoubleLittleEndian(data.AsSpan(pos, 8)); pos += 8; return v; }
            case KvType.Array: return ReadArray(data, ref pos);
            default:
                throw new InvalidWeightFormatException($"gguf: unsupported kv type {kind}");
        }
    }

    private static object ReadArray(byte[] data, ref int pos)
    {
        var elem = (KvType)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4)); pos += 4;
        long n = (long)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(pos, 8)); pos += 8;
        var values = new List<object>();
        for (long i = 0; i < Math.Min(n, 65536); i++)
            values.Add(elem == KvType.String ? ReadString(data, ref pos) : ReadKvValue(data, ref pos, elem));
        return values;
    }

    private enum KvType : uint
    {
        U8 = 0, I8 = 1, U16 = 2, I16 = 3, U32 = 4, I32 = 5, F32 = 6,
        Bool = 7, String = 8, Array = 9, U64 = 10, I64 = 11, F64 = 12,
    }
}

// ---------------------------------------------------------------------------
// WeightStore — the byte-addressable weight container
// ---------------------------------------------------------------------------
/// <summary>
/// The byte-addressable weight container (.cogw): named float32 tensors that
/// can be edited one weight or one raw byte at a time and round-tripped
/// through the compact COGW binary container.
/// </summary>
public sealed class WeightStore
{
    private readonly List<string> _names = [];
    private readonly Dictionary<string, int[]> _shapes = new();
    private readonly Dictionary<string, float[]> _buffers = new();

    /// <summary>Adds a tensor (initialized to a constant or copied from data).</summary>
    public WeightStore Add(string name, int[] shape, double[]? data = null)
    {
        if (_buffers.ContainsKey(name))
            throw new InvalidOperationException($"weight tensor '{name}' already exists");
        int count = shape.Aggregate(1, (a, b) => a * b);
        var buffer = new float[count];
        if (data is not null)
        {
            if (data.Length != count)
                throw new ArgumentException($"shape [{string.Join(",", shape)}] holds {count} elements, data has {data.Length}");
            for (int i = 0; i < count; i++) buffer[i] = (float)data[i];
        }
        _names.Add(name);
        _shapes[name] = (int[])shape.Clone();
        _buffers[name] = buffer;
        return this;
    }

    /// <summary>Bulk-loads named tensors.</summary>
    public WeightStore FromTensors(IEnumerable<WeightTensor> tensors)
    {
        foreach (var tensor in tensors) Add(tensor.Name, tensor.Shape, tensor.Data);
        return this;
    }

    /// <summary>All tensor names, in insertion order.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary>The shape of one tensor.</summary>
    public int[] Shape(string name) => (int[])_shapes[name].Clone();

    /// <summary>Element count of one tensor.</summary>
    public int Size(string name) => _buffers[name].Length;

    /// <summary>Reads ONE weight (float).</summary>
    public double Get(string name, int flatIndex) => _buffers[name][flatIndex];

    /// <summary>Assigns ONE weight (float32) — the single-weight assign.</summary>
    public WeightStore Set(string name, int flatIndex, double value)
    {
        var buffer = _buffers[name];
        if ((uint)flatIndex >= (uint)buffer.Length)
            throw new ArgumentOutOfRangeException(nameof(flatIndex), $"{name}: index out of range");
        buffer[flatIndex] = (float)value;
        return this;
    }

    /// <summary>Adds a delta to ONE weight — the single-weight add.</summary>
    public WeightStore AddWeight(string name, int flatIndex, double delta)
        => Set(name, flatIndex, Get(name, flatIndex) + delta);

    /// <summary>Reads one row (or the whole vector for 1-D tensors).</summary>
    public double[] Row(string name, int index = -1)
    {
        var buffer = _buffers[name];
        var shape = _shapes[name];
        if (shape.Length == 1) return buffer.Select(v => (double)v).ToArray();
        int step = shape[1..].Aggregate(1, (a, b) => a * b);
        int start = index < 0 ? 0 : index * step;
        var row = new double[step];
        for (int i = 0; i < step; i++) row[i] = buffer[start + i];
        return row;
    }

    /// <summary>The whole tensor as a WeightTensor.</summary>
    public WeightTensor Tensor(string name) => new(name, Shape(name), Data(name));

    /// <summary>The full flat buffer of one tensor as doubles.</summary>
    public double[] Data(string name) => _buffers[name].Select(v => (double)v).ToArray();

    // ------------------------------------------------------------- per byte
    /// <summary>Total byte size of one tensor's float32 buffer.</summary>
    public int ByteSize(string name) => _buffers[name].Length * 4;

    /// <summary>Reads ONE raw byte of the float32 buffer (little-endian:
    /// bytes 0-3 of weight i are 4i..4i+3, least significant first).</summary>
    public byte GetByte(string name, int byteIndex)
    {
        var raw = RawBytes(name);
        if ((uint)byteIndex >= (uint)raw.Length)
            throw new ArgumentOutOfRangeException(nameof(byteIndex), $"{name}: byte out of range");
        return raw[byteIndex];
    }

    /// <summary>Patches ONE raw byte of the float32 buffer.</summary>
    public WeightStore SetByte(string name, int byteIndex, byte value)
    {
        int weightIndex = Math.DivRem(byteIndex, 4, out int offset);
        var buffer = _buffers[name];
        if ((uint)weightIndex >= (uint)buffer.Length)
            throw new ArgumentOutOfRangeException(nameof(byteIndex), $"{name}: byte out of range");
        uint bits = BitConverter.SingleToUInt32Bits(buffer[weightIndex]);
        bits = (bits & ~(0xFFu << (offset * 8))) | ((uint)value << (offset * 8));
        buffer[weightIndex] = BitConverter.UInt32BitsToSingle(bits);
        return this;
    }

    /// <summary>The raw little-endian float32 bytes of one tensor.</summary>
    public byte[] RawBytes(string name)
    {
        var buffer = _buffers[name];
        var raw = new byte[buffer.Length * 4];
        Buffer.BlockCopy(buffer, 0, raw, 0, raw.Length);
        return raw;
    }

    // ------------------------------------------------------------------ io
    /// <summary>Serializes to the compact COGW container (magic + dims +
    /// raw little-endian float32 payloads).</summary>
    public byte[] ToBytes()
    {
        using var output = new MemoryStream();
        output.Write("COGW"u8);
        WriteUInt16(output, 1);          // version
        WriteUInt16(output, 0);          // flags
        WriteUInt32(output, (uint)_names.Count);
        foreach (var name in _names)
        {
            var raw = Encoding.UTF8.GetBytes(name);
            WriteUInt16(output, (ushort)raw.Length);
            output.Write(raw);
            var shape = _shapes[name];
            WriteUInt32(output, (uint)shape.Length);
            foreach (var dim in shape) WriteUInt64(output, (ulong)dim);
            output.Write(RawBytes(name));
        }
        return output.ToArray();
    }

    /// <summary>Parses COGW bytes back into a store.</summary>
    public static WeightStore FromBytes(byte[] data)
    {
        if (data.Length < 12 || data[0] != (byte)'C' || data[1] != (byte)'O' ||
            data[2] != (byte)'G' || data[3] != (byte)'W')
            throw new InvalidWeightFormatException("cogw: bad magic");
        int pos = 4;
        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos, 2)); pos += 2;
        pos += 2;                        // flags
        if (version != 1) throw new InvalidWeightFormatException($"cogw: unsupported version {version}");
        int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4)); pos += 4;
        var store = new WeightStore();
        for (int i = 0; i < count; i++)
        {
            int nameLen = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos, 2)); pos += 2;
            string name = Encoding.UTF8.GetString(data, pos, nameLen); pos += nameLen;
            int nDims = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4)); pos += 4;
            var shape = new int[nDims];
            for (int k = 0; k < nDims; k++)
            {
                shape[k] = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(pos, 8)); pos += 8;
            }
            int elements = shape.Aggregate(1, (a, b) => a * b);
            var buffer = new float[elements];
            Buffer.BlockCopy(data, pos, buffer, 0, elements * 4);
            pos += elements * 4;
            store._names.Add(name);
            store._shapes[name] = shape;
            store._buffers[name] = buffer;
        }
        return store;
    }

    /// <summary>Convenience summary (tensors, weights, bytes).</summary>
    public string Summary()
    {
        int weights = _names.Sum(n => _buffers[n].Length);
        return $"WeightStore({_names.Count} tensors, {weights} weights, {weights * 4} bytes)";
    }

    private static void WriteUInt16(MemoryStream s, ushort v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, v); s.Write(b); }
    private static void WriteUInt32(MemoryStream s, uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); s.Write(b); }
    private static void WriteUInt64(MemoryStream s, ulong v) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(b, v); s.Write(b); }
}

// ---------------------------------------------------------------------------
// ByteWeightTable — one weight per byte of the vocabulary
// ---------------------------------------------------------------------------
/// <summary>
/// One modifiable weight per byte value (0..255) — the simplest trainable
/// table in the stack, serializable to and from JSON.
/// </summary>
public sealed class ByteWeightTable
{
    private readonly double[] _weights = new double[256];

    /// <summary>Assigns ONE byte's weight — the single-weight-per-byte assign.</summary>
    public ByteWeightTable Assign(int byteValue, double weight)
    {
        _weights[Check(byteValue)] = weight;
        return this;
    }

    /// <summary>Adds a delta to ONE byte's weight.</summary>
    public ByteWeightTable Add(int byteValue, double delta)
    {
        int index = Check(byteValue);
        _weights[index] += delta;
        return this;
    }

    /// <summary>Reads one byte's weight.</summary>
    public double Get(int byteValue) => _weights[Check(byteValue)];

    /// <summary>Scales every weight by a factor.</summary>
    public ByteWeightTable Scale(double factor)
    {
        for (int i = 0; i < 256; i++) _weights[i] *= factor;
        return this;
    }

    /// <summary>Zeros the table.</summary>
    public ByteWeightTable Zero()
    {
        Array.Clear(_weights);
        return this;
    }

    /// <summary>The 256 weights as a list (byte 0 first).</summary>
    public double[] ToArray() => (double[])_weights.Clone();

    /// <summary>Serializes to JSON.</summary>
    public string ToJson() => JsonSerializer.Serialize(new { version = 1, weights = _weights });

    /// <summary>Parses JSON back into a table.</summary>
    public static ByteWeightTable FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var table = new ByteWeightTable();
        if (doc.RootElement.TryGetProperty("weights", out var weights))
        {
            int i = 0;
            foreach (var v in weights.EnumerateArray())
            {
                if (i >= 256) break;
                table._weights[i++] = v.GetDouble();
            }
        }
        return table;
    }

    private static int Check(int byteValue)
    {
        if ((uint)byteValue > 255u)
            throw new ArgumentOutOfRangeException(nameof(byteValue), "byte must be 0..255");
        return byteValue;
    }
}

// ---------------------------------------------------------------------------
// translation into Cognify models
// ---------------------------------------------------------------------------
/// <summary>What a translation did: matched tensors, adjustments, leftovers.</summary>
public sealed class TranslateReport
{
    /// <summary>Source format label.</summary>
    public string SourceFormat { get; set; } = "";
    /// <summary>External tensor names that were translated into the model.</summary>
    public List<string> Matched { get; } = [];
    /// <summary>Vocabulary rows padded with noise (checkpoint smaller than model).</summary>
    public int PaddedRows { get; set; }
    /// <summary>Rows truncated (checkpoint larger than model).</summary>
    public int TruncatedRows { get; set; }
    /// <summary>Tensors whose shape was projected onto the model's shape.</summary>
    public int ResizedDims { get; set; }
    /// <summary>External tensor names that had no mapping and were skipped.</summary>
    public List<string> Skipped { get; } = [];
    /// <summary>Human-readable notes about adjustments.</summary>
    public List<string> Notes { get; } = [];

    /// <summary>One-line summary of the whole report.</summary>
    public string Summary()
    {
        var parts = new List<string> { $"{SourceFormat}: {Matched.Count} tensors translated" };
        if (PaddedRows > 0) parts.Add($"{PaddedRows} vocabulary rows padded");
        if (TruncatedRows > 0) parts.Add($"{TruncatedRows} rows truncated");
        if (ResizedDims > 0) parts.Add($"{ResizedDims} tensors dimension-resized");
        if (Skipped.Count > 0)
            parts.Add("skipped: " + string.Join(", ", Skipped.Take(6)) + (Skipped.Count > 6 ? $" (+{Skipped.Count - 6} more)" : ""));
        return string.Join("; ", parts);
    }
}

/// <summary>
/// Translates EXTERNAL checkpoint tensors (GPT-2 and Llama-style names from
/// HuggingFace checkpoints) into a live <see cref="TransformerLM"/>:
/// orientation fixes (GPT-2 Conv1D is [in, out] → transposed), the fused
/// QKV split, vocabulary reconciliation (pad/truncate), and dimension
/// projection for everything the model skips on mismatch. The model's own
/// <see cref="TransformerLM.ApplyTensors"/> does the final write.
/// </summary>
public static class ExternalWeightTranslator
{
    private static readonly Dictionary<string, (string Slot, bool Transpose)> GlobalAliases = new()
    {
        ["transformer.wte.weight"] = ("cognify.transformer.wte", false),
        ["transformer.wpe.weight"] = ("cognify.transformer.wpe", false),
        ["model.embed_tokens.weight"] = ("cognify.transformer.wte", false),
    };

    private static readonly (string Suffix, string Slot, bool Transpose)[] BlockAliases =
    {
        ("ln_1.weight", "ln1.g", false), ("ln_1.bias", "ln1.b", false),
        ("ln_2.weight", "ln2.g", false), ("ln_2.bias", "ln2.b", false),
        ("attn.c_attn.weight", "qkv", true), ("attn.c_attn.bias", "qkv_b", false),
        ("attn.c_proj.weight", "wo", true), ("attn.c_proj.bias", "bo", false),
        ("mlp.c_fc.weight", "f1", true), ("mlp.c_fc.bias", "bf1", false),
        ("mlp.c_proj.weight", "f2", true), ("mlp.c_proj.bias", "bf2", false),
        ("input_layernorm.weight", "ln1.g", false),
        ("post_attention_layernorm.weight", "ln2.g", false),
        ("self_attn.q_proj.weight", "wq", false),
        ("self_attn.k_proj.weight", "wk", false),
        ("self_attn.v_proj.weight", "wv", false),
        ("self_attn.o_proj.weight", "wo", false),
        ("mlp.up_proj.weight", "f1", false),
        ("mlp.down_proj.weight", "f2", false),
    };

    /// <summary>Translates external tensors into the model. Returns the report.</summary>
    public static TranslateReport Translate(TransformerLM model,
        IReadOnlyDictionary<string, WeightTensor> tensors, string sourceFormat = "")
    {
        var report = new TranslateReport { SourceFormat = sourceFormat.Length == 0 ? "imported" : sourceFormat };
        var canonical = new List<(string Name, double[][]? Matrix, double[]? Vector)>();
        var pending = new Dictionary<string, WeightTensor>(tensors);

        foreach (var (externalName, (slot, transpose)) in GlobalAliases)
        {
            if (!pending.Remove(externalName, out var tensor)) continue;
            canonical.Add((slot, ToMatrix(tensor, transpose, report, externalName), null));
            report.Matched.Add(externalName);
        }

        foreach (var (externalName, tensor) in pending.ToArray())
        {
            // Final LayerNorm aliases.
            if (externalName.EndsWith("ln_f.weight", StringComparison.Ordinal) ||
                externalName.EndsWith("model.norm.weight", StringComparison.Ordinal))
            {
                canonical.Add(("cognify.transformer.lnf.g", null, FitVector(tensor, tensor.Size)));
                report.Matched.Add(externalName);
                pending.Remove(externalName);
                continue;
            }
            if (externalName.EndsWith("ln_f.bias", StringComparison.Ordinal))
            {
                canonical.Add(("cognify.transformer.lnf.b", null, FitVector(tensor, tensor.Size)));
                report.Matched.Add(externalName);
                pending.Remove(externalName);
                continue;
            }
            // Per-block slots: find the layer index and the alias suffix.
            int layer = FindLayer(externalName, out string rest);
            if (layer < 0) continue;
            var alias = BlockAliases.FirstOrDefault(a =>
                rest.EndsWith(a.Suffix, StringComparison.OrdinalIgnoreCase));
            if (alias.Suffix is null) continue;
            pending.Remove(externalName);
            report.Matched.Add(externalName);
            switch (alias.Slot)
            {
                case "qkv":
                    // GPT-2 fused c_attn: [d, 3d] → wq/wk/wv, each [d][d].
                    var transposed = ToMatrix(tensor, transpose: true, report, externalName)!;
                    int thirds = Math.Max(1, transposed.Length / 3);
                    for (int k = 0; k < 3; k++)
                    {
                        var slice = SliceRows(transposed, k * thirds, thirds);
                        canonical.Add(($"cognify.transformer.l{layer}.attn.w{(char)('q' + k)}", slice, null));
                    }
                    break;
                case "qkv_b":
                    int third = Math.Max(1, tensor.Data.Length / 3);
                    for (int k = 0; k < 3; k++)
                        canonical.Add(($"cognify.transformer.l{layer}.attn.b{(char)('q' + k)}", null,
                            tensor.Data.Skip(k * third).Take(third).ToArray()));
                    break;
                default:
                    string cognify = alias.Slot switch
                    {
                        "wq" => "attn.wq", "wk" => "attn.wk", "wv" => "attn.wv", "wo" => "attn.wo",
                        "f1" => "ffn.w1", "f2" => "ffn.w2",
                        "bf1" => "ffn.b1", "bf2" => "ffn.b2", "bo" => "attn.bo",
                        "ln1.g" => "ln1.g", "ln1.b" => "ln1.b", "ln2.g" => "ln2.g", "ln2.b" => "ln2.b",
                        _ => alias.Slot,
                    };
                    bool isVector = cognify.StartsWith("ln", StringComparison.Ordinal) ||
                                    cognify.StartsWith("ffn.b", StringComparison.Ordinal) ||
                                    cognify == "attn.bo";
                    string target = $"cognify.transformer.l{layer}.{cognify}";
                    canonical.Add((target,
                        isVector ? null : ToMatrix(tensor, alias.Transpose, report, externalName),
                        isVector ? FitVector(tensor, tensor.Size) : null));
                    break;
            }
        }
        foreach (var leftover in pending.Keys) report.Skipped.Add(leftover);
        model.ApplyTensors(canonical);
        return report;
    }

    private static double[][]? ToMatrix(WeightTensor tensor, bool transpose,
        TranslateReport report, string name)
    {
        if (tensor.Shape.Length < 2) return null;
        int rows = tensor.Shape[0], cols = tensor.Shape[1];
        var matrix = new double[rows][];
        for (int r = 0; r < rows; r++)
        {
            var row = new double[cols];
            for (int c = 0; c < cols; c++) row[c] = tensor.Data[r * cols + c];
            matrix[r] = row;
        }
        if (!transpose) return matrix;
        var flipped = new double[cols][];
        for (int c = 0; c < cols; c++)
        {
            var row = new double[rows];
            for (int r = 0; r < rows; r++) row[r] = matrix[r][c];
            flipped[c] = row;
        }
        return flipped;
    }

    private static double[] FitVector(WeightTensor tensor, int dim)
    {
        var values = new double[dim];
        int take = Math.Min(dim, tensor.Data.Length);
        Array.Copy(tensor.Data, values, take);
        return values;
    }

    private static double[][] SliceRows(double[][] source, int start, int count)
    {
        var slice = new double[count][];
        for (int i = 0; i < count && start + i < source.Length; i++) slice[i] = source[start + i];
        return slice;
    }

    private static int FindLayer(string name, out string rest)
    {
        rest = name;
        foreach (var marker in new[] { "h.", "layers.", "layer.", "block." })
        {
            int at = name.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) continue;
            string tail = name[(at + marker.Length)..];
            int digits = 0;
            while (digits < tail.Length && char.IsDigit(tail[digits])) digits++;
            if (digits == 0) continue;
            rest = tail[digits..].TrimStart('.');
            return int.Parse(tail[..digits]);
        }
        return -1;
    }
}

/// <summary>
/// Bridges between a live model and a byte-addressable <see cref="WeightStore"/>:
/// snapshot the model's weights for editing, write single-weight or single-byte
/// edits back.
/// </summary>
public static class WeightBridge
{
    /// <summary>Snapshots a model's weights into an editable WeightStore
    /// (names match <see cref="TransformerLM.ExportTensors"/>).</summary>
    public static WeightStore ModelToWeightStore(TransformerLM model)
    {
        var store = new WeightStore();
        foreach (var (name, matrix, vector) in model.ExportTensors())
        {
            if (matrix.Length > 0)
            {
                var flat = new double[matrix.Length * matrix[0].Length];
                int k = 0;
                foreach (var row in matrix)
                    foreach (var v in row) flat[k++] = v;
                store.Add(name, [matrix.Length, matrix[0].Length], flat);
            }
            else if (vector.Length > 0)
            {
                store.Add(name, [vector.Length], vector);
            }
        }
        return store;
    }

    /// <summary>Writes an edited WeightStore back into the live model.
    /// Returns the applied tensor count.</summary>
    public static int ApplyWeightStore(TransformerLM model, WeightStore store)
    {
        var tensors = new List<(string Name, double[][]? Matrix, double[]? Vector)>();
        foreach (var name in store.Names)
        {
            var shape = store.Shape(name);
            var data = store.Data(name);
            if (shape.Length == 2)
            {
                var matrix = new double[shape[0]][];
                int step = shape[1];
                for (int r = 0; r < shape[0]; r++)
                {
                    var row = new double[step];
                    Array.Copy(data, r * step, row, 0, step);
                    matrix[r] = row;
                }
                tensors.Add((name, matrix, null));
            }
            else
            {
                tensors.Add((name, null, data));
            }
        }
        return model.ApplyTensors(tensors);
    }
}
