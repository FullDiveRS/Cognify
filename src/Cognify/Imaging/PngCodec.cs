using System.IO.Compression;
using System.Text;

namespace Cognify.Imaging;

/// <summary>
/// Pure-C# PNG codec. Encodes 8-bit RGB PNGs with per-scanline adaptive
/// filtering (smaller files than filter None). Decodes every common PNG:
/// bit depths 1/2/4/8/16, gray, RGB, palette, gray+alpha and RGBA, both
/// progressive (Adam7) and non-interlaced. Uses <see cref="ZLibStream"/> for
/// the zlib wrapper around the IDAT payload.
/// </summary>
public static class PngCodec
{
    /// <summary>The 8-byte PNG signature.</summary>
    public static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Encodes a buffer as an 8-bit RGB PNG with adaptive scanline filtering.</summary>
    public static byte[] Encode(PixelBuffer image) => Encode(image, adaptive: true);

    /// <summary>Encodes a buffer as an 8-bit RGB PNG.</summary>
    /// <param name="image">Pixels to encode.</param>
    /// <param name="adaptive">Try every scanline filter and keep the one that compresses best (slower, smaller).</param>
    public static byte[] Encode(PixelBuffer image, bool adaptive)
    {
        using var outStream = new MemoryStream();
        outStream.Write(Signature);
        WriteChunk(outStream, "IHDR", BuildIhdr(image.Width, image.Height));
        outStream.Write(Chunk("IDAT", Compress(Scanlines(image, adaptive))));
        WriteChunk(outStream, "IEND", Array.Empty<byte>());
        return outStream.ToArray();
    }

    /// <summary>Decodes a PNG (or the first frame of an APNG) into RGB.</summary>
    public static PixelBuffer Decode(byte[] data)
    {
        if (data.Length < 8 || !data.AsSpan(0, 8).SequenceEqual(Signature))
            throw new ImageDecodeException("not a PNG stream");
        int width = 0, height = 0, colorType = -1, bitDepth = 0, interlace = 0;
        byte[]? palette = null;
        var idat = new List<byte>();

        int pos = 8;
        while (pos + 8 <= data.Length)
        {
            int length = ReadInt(data, pos);
            var type = Encoding.ASCII.GetString(data, pos + 4, 4);
            if (length < 0 || pos + 12 + length > data.Length)
                throw new ImageDecodeException("truncated PNG chunk");
            var body = new byte[length];
            Array.Copy(data, pos + 8, body, 0, length);

            switch (type)
            {
                case "IHDR":
                    if (length < 13) throw new ImageDecodeException("short IHDR chunk");
                    width = ReadInt(body, 0);
                    height = ReadInt(body, 4);
                    bitDepth = body[8];
                    colorType = body[9];
                    interlace = body[12];
                    break;
                case "PLTE":
                    palette = body;
                    break;
                case "IDAT":
                    idat.AddRange(body);
                    break;
                case "IEND":
                    goto done;
            }
            pos += 12 + length;
        }
    done:
        if (width <= 0 || height <= 0)
            throw new ImageDecodeException("missing IHDR chunk");
        if (width > 1 << 20 || height > 1 << 20 || (long)width * height > 100_000_000)
            throw new ImageDecodeException($"PNG too large ({width}x{height})");
        if (bitDepth is not (1 or 2 or 4 or 8 or 16))
            throw new ImageDecodeException($"unsupported PNG bit depth {bitDepth}");
        if (interlace != 0 && interlace != 1)
            throw new ImageDecodeException($"unsupported PNG interlace method {interlace}");
        int channels = colorType switch
        {
            0 => 1,
            2 => 3,
            3 => 1,
            4 => 2,
            6 => 4,
            _ => throw new ImageDecodeException($"unsupported PNG color type {colorType}"),
        };
        if (colorType == 3 && bitDepth > 8)
            throw new ImageDecodeException("palette PNGs cannot have a bit depth above 8");
        if (colorType != 3 && colorType != 0 && bitDepth < 8)
            throw new ImageDecodeException($"bit depth {bitDepth} is only valid for palette and grayscale PNGs");
        if (colorType == 3 && palette is null)
            throw new ImageDecodeException("palette PNG without PLTE chunk");

        byte[] raw;
        try
        {
            raw = Decompress(idat.ToArray());
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            throw new ImageDecodeException($"corrupt PNG pixel data ({ex.Message})", ex);
        }

        var image = new PixelBuffer(width, height);
        if (interlace == 1)
        {
            // Adam7: seven passes covering the image in growing strides.
            int cursor = 0;
            foreach (var (xStart, yStart, xStep, yStep) in Adam7)
            {
                int passWidth = (width - xStart + xStep - 1) / xStep;
                int passHeight = (height - yStart + yStep - 1) / yStep;
                if (passWidth <= 0 || passHeight <= 0) continue;
                cursor = DecodePass(raw, cursor, passWidth, passHeight, channels, bitDepth, colorType, palette,
                    (x, y, r, g, b) => image.SetPixel(xStart + x * xStep, yStart + y * yStep, r, g, b));
            }
            return image;
        }

        DecodePass(raw, 0, width, height, channels, bitDepth, colorType, palette,
            (x, y, r, g, b) => image.SetPixel(x, y, r, g, b));
        return image;
    }

    /// <summary>Reads one pass (or the whole image) of filtered scanlines and hands each pixel to <paramref name="emit"/>.</summary>
    private static int DecodePass(byte[] raw, int cursor, int width, int height, int channels, int bitDepth, int colorType,
        byte[]? palette, Action<int, int, byte, byte, byte> emit)
    {
        int bitsPerPixel = channels * bitDepth;
        int stride = (width * bitsPerPixel + 7) / 8;
        int filterStep = Math.Max(1, bitsPerPixel / 8);
        if (raw.Length < cursor + (long)height * (stride + 1))
            throw new ImageDecodeException("truncated PNG pixel data");

        var line = new byte[stride];
        var prev = new byte[stride];
        for (int y = 0; y < height; y++)
        {
            int filter = raw[cursor++];
            Array.Copy(raw, cursor, line, 0, stride);
            cursor += stride;
            switch (filter)
            {
                case 0: break;
                case 1: // Sub
                    for (int x = filterStep; x < stride; x++)
                        line[x] = (byte)(line[x] + line[x - filterStep]);
                    break;
                case 2: // Up
                    for (int x = 0; x < stride; x++)
                        line[x] = (byte)(line[x] + prev[x]);
                    break;
                case 3: // Average
                    for (int x = 0; x < stride; x++)
                    {
                        int left = x >= filterStep ? line[x - filterStep] : 0;
                        line[x] = (byte)(line[x] + ((left + prev[x]) >> 1));
                    }
                    break;
                case 4: // Paeth
                    for (int x = 0; x < stride; x++)
                    {
                        int a = x >= filterStep ? line[x - filterStep] : 0;
                        int b = prev[x];
                        int c = x >= filterStep ? prev[x - filterStep] : 0;
                        line[x] = (byte)(line[x] + Paeth(a, b, c));
                    }
                    break;
                default:
                    throw new ImageDecodeException($"unknown PNG filter {filter}");
            }

            int mask = (1 << bitDepth) - 1;
            int max = mask; // sub-byte grayscale samples are scaled to 0..255
            for (int x = 0; x < width; x++)
            {
                byte r, g, b;
                switch (colorType)
                {
                    case 2:
                        r = Sample(line, x, 0, bitsPerPixel, bitDepth, mask, max);
                        g = Sample(line, x, 1, bitsPerPixel, bitDepth, mask, max);
                        b = Sample(line, x, 2, bitsPerPixel, bitDepth, mask, max);
                        break;
                    case 6:
                        r = Sample(line, x, 0, bitsPerPixel, bitDepth, mask, max);
                        g = Sample(line, x, 1, bitsPerPixel, bitDepth, mask, max);
                        b = Sample(line, x, 2, bitsPerPixel, bitDepth, mask, max);
                        break;
                    case 0:
                        r = g = b = Sample(line, x, 0, bitsPerPixel, bitDepth, mask, max);
                        break;
                    case 4:
                        r = g = b = Sample(line, x, 0, bitsPerPixel, bitDepth, mask, max);
                        break;
                    default: // palette: the sample is an index, never scaled
                        int index = Raw(line, x, 0, bitsPerPixel, bitDepth, mask);
                        if (palette is null || (index + 1) * 3 > palette.Length)
                            r = g = b = 0;
                        else
                        {
                            r = palette[3 * index]; g = palette[3 * index + 1]; b = palette[3 * index + 2];
                        }
                        break;
                }
                emit(x, y, r, g, b);
            }
            (line, prev) = (prev, line);
        }
        return cursor;
    }

    /// <summary>Channel <paramref name="channel"/> of pixel <paramref name="x"/>, scaled to 0..255.</summary>
    private static byte Sample(byte[] line, int x, int channel, int bitsPerPixel, int bitDepth, int mask, int max)
    {
        int value = Raw(line, x, channel, bitsPerPixel, bitDepth, mask);
        return bitDepth < 8 ? (byte)(value * 255 / max) : (byte)value;
    }

    /// <summary>The raw sample (high byte for 16-bit, unpacked bits below 8).</summary>
    private static int Raw(byte[] line, int x, int channel, int bitsPerPixel, int bitDepth, int mask)
    {
        if (bitDepth == 8) return line[x * bitsPerPixel / 8 + channel];
        if (bitDepth == 16) return line[(x * bitsPerPixel) / 8 + channel * 2];
        int bitPos = x * bitsPerPixel + channel * bitDepth;
        return (line[bitPos >> 3] >> (8 - bitDepth - (bitPos & 7))) & mask;
    }

    private static readonly (int X, int Y, int Dx, int Dy)[] Adam7 =
    [
        (0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4),
        (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2),
    ];

    // ------------------------------------------------------------------
    // Encoding
    // ------------------------------------------------------------------

    private static byte[] BuildIhdr(int width, int height)
    {
        var ihdr = new byte[13];
        WriteInt(ihdr, 0, width);
        WriteInt(ihdr, 4, height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 2;  // color type: truecolor RGB
        return ihdr;
    }

    /// <summary>Filtered scanlines: filter byte + pixels for every row.</summary>
    private static byte[] Scanlines(PixelBuffer image, bool adaptive)
    {
        int bpp = 3;
        int rowBytes = image.Width * bpp;
        var raw = new byte[(rowBytes + 1) * image.Height];
        var prev = new byte[rowBytes];
        var candidates = new byte[5][];
        for (int f = 0; f < candidates.Length; f++) candidates[f] = new byte[rowBytes];

        int o = 0;
        for (int y = 0; y < image.Height; y++)
        {
            var cur = new byte[rowBytes];
            Array.Copy(image.Rgb, y * rowBytes, cur, 0, rowBytes);

            int best = 0;
            if (adaptive)
            {
                // Minimum sum of absolute differences (treated as signed bytes)
                // is the standard heuristic for the filter that compresses best.
                long bestScore = long.MaxValue;
                for (int f = 0; f <= 4; f++)
                {
                    var filtered = candidates[f];
                    long score = 0;
                    for (int x = 0; x < rowBytes; x++)
                    {
                        int a = x >= bpp ? cur[x - bpp] : 0;
                        int b = prev[x];
                        int c = x >= bpp ? prev[x - bpp] : 0;
                        int predictor = f switch
                        {
                            1 => a,
                            2 => b,
                            3 => (a + b) >> 1,
                            4 => Paeth(a, b, c),
                            _ => 0,
                        };
                        int value = cur[x] - predictor;
                        filtered[x] = (byte)value;
                        int magnitude = (byte)value < 128 ? (byte)value : 256 - (byte)value;
                        score += magnitude;
                        if (score >= bestScore) break;
                    }
                    if (score < bestScore) { bestScore = score; best = f; }
                }
            }
            else
            {
                Array.Copy(cur, candidates[0], rowBytes);
            }

            raw[o++] = (byte)best;
            Array.Copy(candidates[best], 0, raw, o, rowBytes);
            o += rowBytes;
            prev = cur;
        }
        return raw;
    }

    private static byte[] Compress(byte[] raw)
    {
        using var outStream = new MemoryStream();
        // ZLibStream emits the zlib wrapper (header + adler32) for us.
        using (var deflate = new ZLibStream(outStream, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(raw);
        return outStream.ToArray();
    }

    private static byte[] Decompress(byte[] idat)
    {
        using var inStream = new MemoryStream(idat);
        using var deflate = new ZLibStream(inStream, CompressionMode.Decompress);
        using var outStream = new MemoryStream();
        deflate.CopyTo(outStream);
        return outStream.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] body)
    {
        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(Chunk(type, body));
    }

    private static byte[] Chunk(string type, byte[] body)
    {
        var typeBytes = Encoding.ASCII.GetBytes(type);
        var chunk = new byte[12 + body.Length];
        WriteInt(chunk, 0, body.Length);
        Array.Copy(typeBytes, 0, chunk, 4, 4);
        Array.Copy(body, 0, chunk, 8, body.Length);
        WriteInt(chunk, 8 + body.Length, Crc32(typeBytes, body));
        return chunk;
    }

    private static int ReadInt(byte[] b, int offset) =>
        (b[offset] << 24) | (b[offset + 1] << 16) | (b[offset + 2] << 8) | b[offset + 3];

    private static void WriteInt(byte[] b, int offset, int value)
    {
        b[offset] = (byte)(value >> 24);
        b[offset + 1] = (byte)(value >> 16);
        b[offset + 2] = (byte)(value >> 8);
        b[offset + 3] = (byte)value;
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        if (pb <= pc) return b;
        return c;
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static int Crc32(byte[] a, byte[] b)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (var t in new[] { a, b })
            foreach (var byteValue in t)
                crc = CrcTable[(crc ^ byteValue) & 0xFF] ^ (crc >> 8);
        return (int)(crc ^ 0xFFFFFFFFu);
    }
}
