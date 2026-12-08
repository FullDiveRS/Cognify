namespace Cognify.Imaging;

/// <summary>One decoded GIF frame: its RGB pixels and render timing.</summary>
public sealed class GifFrame
{
    /// <summary>Creates a frame record.</summary>
    public GifFrame(PixelBuffer pixels, int delayCentiseconds)
    {
        Pixels = pixels;
        DelayCentiseconds = delayCentiseconds;
    }

    /// <summary>The frame's pixels (the full logical screen, already composited).</summary>
    public PixelBuffer Pixels { get; }

    /// <summary>
    /// How long the frame is shown, in 1/100 s (GIF units), as stored in the
    /// file. 0 means "unspecified" (browsers then show it for about 1/10 s).
    /// </summary>
    public int DelayCentiseconds { get; }
}

/// <summary>
/// Pure-C# GIF codec. Encoding: animated GIF89a over a palette that is
/// fitted to the actual colors of the frames (exact when they need 256
/// colors or fewer, median-cut otherwise) with the NETSCAPE looping
/// extension — plays everywhere without external libraries. Decoding: every
/// frame of any standard GIF (global or local color tables, sub-rectangle
/// frames, interlacing, transparency and all three disposal methods),
/// composited the way a browser would show it.
/// </summary>
public static class GifCodec
{
    private const int MaxCodes = 4096;

    /// <summary>True when the bytes look like a GIF.</summary>
    public static bool LooksLikeGif(byte[] data) =>
        data.Length > 6 && data[0] == 'G' && data[1] == 'I' && data[2] == 'F';

    /// <summary>
    /// Encodes frames into a looping animated GIF. All frames must share one
    /// size; the delay is in 1/100 s per frame.
    /// </summary>
    public static byte[] EncodeAnimation(IReadOnlyList<PixelBuffer> frames, int delayCentiseconds = 5)
    {
        if (frames.Count == 0)
            throw new ArgumentException("need at least one frame", nameof(frames));
        var width = frames[0].Width;
        var height = frames[0].Height;
        if (frames.Any(f => f.Width != width || f.Height != height))
            throw new ArgumentException("all frames must share the same size", nameof(frames));

        // One palette for the whole animation, sized to the colors actually used.
        var palette = PaletteBuilder.Build(frames);
        byte[] table = palette.Table;          // 3 * (1 << bits) bytes, zero padded
        int minCodeSize = palette.Bits;        // 2..8
        var lookup = palette.Lookup;           // 15-bit color -> palette index

        using var gif = new MemoryStream();
        gif.Write("GIF89a"u8);
        WriteShort(gif, width);
        WriteShort(gif, height);
        gif.WriteByte((byte)(0x80 | 0x70 | (minCodeSize - 1))); // GCT present, 8-bit color resolution
        gif.WriteByte(0);      // background color index
        gif.WriteByte(0);      // aspect
        gif.Write(table);
        WriteNetscapeLoop(gif);

        foreach (var frame in frames)
        {
            // Graphic Control Extension: disposal "keep", per-frame delay.
            gif.WriteByte(0x21);
            gif.WriteByte(0xF9);
            gif.WriteByte(0x04);
            gif.WriteByte(0x04);
            WriteShort(gif, Math.Clamp(delayCentiseconds, 1, 65535));
            gif.WriteByte(0);
            gif.WriteByte(0x00);
            // Image Descriptor
            gif.WriteByte(0x2C);
            WriteShort(gif, 0);
            WriteShort(gif, 0);
            WriteShort(gif, width);
            WriteShort(gif, height);
            gif.WriteByte(0x00); // no local color table, no interlace
            LzwCompressFrame(gif, frame, lookup, minCodeSize);
        }
        gif.WriteByte(0x3B);   // trailer
        return gif.ToArray();
    }

    /// <summary>
    /// Encodes a single still image as a one-frame GIF.
    /// </summary>
    public static byte[] Encode(PixelBuffer image) => EncodeAnimation([image]);

    /// <summary>Decodes the first frame of a GIF (the composited logical screen) into RGB.</summary>
    public static GifFrame DecodeFirstFrame(byte[] data)
    {
        var frames = DecodeFrames(data);
        return frames.Count > 0 ? frames[0] : throw new ImageDecodeException("GIF ended before any image data");
    }

    /// <summary>
    /// Decodes every frame of a GIF in playback order. Each frame is the
    /// complete logical screen after compositing (frame placement,
    /// transparency, disposal), so callers never see GIF internals.
    /// </summary>
    public static IReadOnlyList<GifFrame> DecodeFrames(byte[] data)
    {
        if (!LooksLikeGif(data))
            throw new ImageDecodeException("not a GIF stream");
        int pos = 6;
        if (pos + 7 > data.Length) throw new ImageDecodeException("truncated GIF header");
        int width = data[pos] | (data[pos + 1] << 8);
        int height = data[pos + 2] | (data[pos + 3] << 8);
        int packed = data[pos + 4];
        int backgroundIndex = data[pos + 5];
        pos += 7;
        byte[]? globalTable = null;
        if ((packed & 0x80) != 0)
        {
            int tableSize = 2 << (packed & 0x07);
            globalTable = Slice(data, pos, tableSize * 3, "color table");
            pos += tableSize * 3;
        }

        PixelBuffer canvas;
        try
        {
            canvas = new PixelBuffer(width, height);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new ImageDecodeException($"GIF logical screen {width}x{height} is out of range", ex);
        }

        var frames = new List<GifFrame>();
        int delay = 0, transparentIndex = -1, disposal = 0;

        while (pos < data.Length)
        {
            int block = data[pos++];
            if (block == 0x3B) break;   // trailer
            if (block == 0x21)          // extension
            {
                int label = data[pos++];
                byte[] body = ReadDataBlocks(data, ref pos);
                if (label == 0xF9 && body.Length >= 4)
                {
                    disposal = (body[0] >> 2) & 0x07;
                    transparentIndex = (body[0] & 1) != 0 ? body[3] : -1;
                    delay = body[1] | (body[2] << 8);
                }
                continue;
            }
            if (block == 0x2C)          // image descriptor
            {
                if (pos + 9 > data.Length) throw new ImageDecodeException("truncated GIF image descriptor");
                int left = data[pos] | (data[pos + 1] << 8);
                int top = data[pos + 2] | (data[pos + 3] << 8);
                int fw = data[pos + 4] | (data[pos + 5] << 8);
                int fh = data[pos + 6] | (data[pos + 7] << 8);
                int fp = data[pos + 8];
                pos += 9;
                byte[]? localTable = null;
                if ((fp & 0x80) != 0)
                {
                    int tableSize = 2 << (fp & 0x07);
                    localTable = Slice(data, pos, tableSize * 3, "color table");
                    pos += tableSize * 3;
                }
                if (pos >= data.Length) throw new ImageDecodeException("truncated GIF image data");
                int minCodeSize = data[pos++];
                byte[] lzw = ReadDataBlocks(data, ref pos);
                byte[] indices = LzwDecompress(lzw, fw * fh, minCodeSize);
                byte[]? table = localTable ?? globalTable
                    ?? throw new ImageDecodeException("GIF has no color table");

                // "Restore to previous" needs the canvas from before this frame was drawn.
                PixelBuffer? saved = disposal == 3 ? Copy(canvas) : null;

                bool interlaced = (fp & 0x40) != 0;
                for (int row = 0; row < fh; row++)
                {
                    int y = top + (interlaced ? InterlacedRow(row, fh) : row);
                    if (y < 0 || y >= height) continue;
                    for (int col = 0; col < fw; col++)
                    {
                        int x = left + col;
                        if (x < 0 || x >= width) continue;
                        int index = indices[row * fw + col];
                        if (index == transparentIndex) continue;
                        int p = index * 3;
                        if (p + 2 >= table.Length) continue;
                        canvas.SetPixel(x, y, table[p], table[p + 1], table[p + 2]);
                    }
                }
                frames.Add(new GifFrame(Copy(canvas), delay));

                switch (disposal)
                {
                    case 2: // restore to background: clear the frame's rectangle
                        var (br, bg, bb) = Background(globalTable, backgroundIndex);
                        for (int y = Math.Max(0, top); y < Math.Min(height, top + fh); y++)
                            for (int x = Math.Max(0, left); x < Math.Min(width, left + fw); x++)
                                canvas.SetPixel(x, y, br, bg, bb);
                        break;
                    case 3 when saved is not null: // restore to previous
                        Array.Copy(saved.Rgb, canvas.Rgb, canvas.Rgb.Length);
                        break;
                }
                delay = 0;
                transparentIndex = -1;
                disposal = 0;
                continue;
            }
            throw new ImageDecodeException($"unknown GIF block 0x{block:X2}");
        }

        if (frames.Count == 0)
            throw new ImageDecodeException("GIF ended before any image data");
        return frames;
    }

    /// <summary>Decodes every frame as plain RGB buffers (pixels only).</summary>
    public static IReadOnlyList<PixelBuffer> DecodeAllFrames(byte[] data) =>
        DecodeFrames(data).Select(f => f.Pixels).ToList();

    // ------------------------------------------------------------------
    // LZW encode (one frame)
    // ------------------------------------------------------------------

    private static void LzwCompressFrame(Stream gif, PixelBuffer frame, byte[] lookup, int minCodeSize)
    {
        // 1. Map pixels to palette indices through the 15-bit lookup.
        int count = frame.Width * frame.Height;
        var indices = new byte[count];
        var rgb = frame.Rgb;
        for (int i = 0, o = 0; i < count; i++, o += 3)
            indices[i] = lookup[(rgb[o] >> 3) << 10 | (rgb[o + 1] >> 3) << 5 | (rgb[o + 2] >> 3)];

        // 2. LZW-compress the index stream (GIF variant, LSB-first).
        int clearCode = 1 << minCodeSize;
        int endCode = clearCode + 1;
        var bits = new List<byte>(count / 2 + 16);
        int bitBuffer = 0, bitCount = 0;
        int codeSize = minCodeSize + 1;
        var dictionary = new Dictionary<int, int>(4096);

        void Emit(int code)
        {
            bitBuffer |= code << bitCount;
            bitCount += codeSize;
            while (bitCount >= 8)
            {
                bits.Add((byte)(bitBuffer & 0xFF));
                bitBuffer >>= 8;
                bitCount -= 8;
            }
        }

        Emit(clearCode);
        int prefix = indices[0];
        int next = endCode + 1;
        for (int i = 1; i < count; i++)
        {
            int b = indices[i];
            int key = (prefix << 8) | b;
            if (dictionary.TryGetValue(key, out var existing))
            {
                prefix = existing;
                continue;
            }
            Emit(prefix);
            if (next < MaxCodes)
            {
                dictionary[key] = next;
                next++;
                // GIF grows the code width as soon as an assigned code no
                // longer fits: decoders bump when their (one-behind) table
                // reaches (1 << codeSize), which lands exactly here.
                if (next - 1 == (1 << codeSize) && codeSize < 12)
                    codeSize++;
            }
            if (next >= MaxCodes)
            {
                Emit(clearCode);
                dictionary.Clear();
                codeSize = minCodeSize + 1;
                next = endCode + 1;
            }
            prefix = b;
        }
        Emit(prefix);
        Emit(endCode);
        if (bitCount > 0)
            bits.Add((byte)(bitBuffer & 0xFF));

        // 3. Pack into GIF sub-blocks.
        gif.WriteByte((byte)minCodeSize);
        int offset = 0;
        while (offset < bits.Count)
        {
            int take = Math.Min(255, bits.Count - offset);
            gif.WriteByte((byte)take);
            gif.Write(bits.GetRange(offset, take).ToArray());
            offset += take;
        }
        gif.WriteByte(0x00);
    }

    // ------------------------------------------------------------------
    // LZW decode
    // ------------------------------------------------------------------

    /// <summary>Decodes a GIF LZW stream (the concatenated sub-blocks) into palette indices.</summary>
    private static byte[] LzwDecompress(byte[] lzw, int pixelCount, int minCodeSize)
    {
        if (minCodeSize < 2 || minCodeSize > 11)
            throw new ImageDecodeException($"invalid GIF LZW minimum code size {minCodeSize}");
        int clearCode = 1 << minCodeSize;
        int endCode = clearCode + 1;
        var prefix = new int[MaxCodes];
        var suffix = new byte[MaxCodes];
        var length = new int[MaxCodes];
        int next, codeSize;

        void ResetTable()
        {
            for (int i = 0; i < clearCode; i++)
            {
                prefix[i] = -1;
                suffix[i] = (byte)i;
                length[i] = 1;
            }
            next = endCode + 1;
            codeSize = minCodeSize + 1;
        }
        ResetTable();

        int FirstChar(int code)
        {
            while (prefix[code] >= 0) code = prefix[code];
            return suffix[code];
        }

        var output = new byte[pixelCount];
        int written = 0;
        int bitPos = 0;
        int totalBits = lzw.Length * 8;
        int prev = -1;
        var stack = new byte[MaxCodes];

        while (written < pixelCount)
        {
            if (bitPos + codeSize > totalBits)
                throw new ImageDecodeException("truncated GIF LZW data");
            int bytePos = bitPos >> 3;
            int shift = bitPos & 7;
            int chunk = lzw[bytePos]
                        | (bytePos + 1 < lzw.Length ? lzw[bytePos + 1] << 8 : 0)
                        | (bytePos + 2 < lzw.Length ? lzw[bytePos + 2] << 16 : 0);
            int code = (chunk >> shift) & ((1 << codeSize) - 1);
            bitPos += codeSize;

            if (code == clearCode)
            {
                ResetTable();
                prev = -1;
                continue;
            }
            if (code == endCode)
                break;

            int entry;
            bool kwkwk = code == next && prev >= 0;
            if (code < clearCode || (code > endCode && code < next))
                entry = code;
            else if (kwkwk)
                entry = -1; // the code names the entry we are about to add
            else
                throw new ImageDecodeException($"corrupt GIF LZW code {code}");

            if (prev >= 0 && next < MaxCodes)
            {
                // The decoder's dictionary is one code behind the encoder's.
                int first = FirstChar(entry >= 0 ? entry : prev);
                prefix[next] = prev;
                suffix[next] = (byte)first;
                length[next] = length[prev] + 1;
                if (kwkwk) entry = next;
                next++;
                if (next == (1 << codeSize) && codeSize < 12)
                    codeSize++;
            }
            else if (kwkwk)
                throw new ImageDecodeException($"corrupt GIF LZW code {code}");

            // Emit the entry's characters: walk to the root, then unwind.
            int depth = 0, c = entry;
            while (c >= 0)
            {
                stack[depth++] = suffix[c];
                c = prefix[c];
            }
            while (depth > 0 && written < pixelCount)
                output[written++] = stack[--depth];
            prev = entry;
        }
        return output;
    }

    // ------------------------------------------------------------------
    // Shared bits
    // ------------------------------------------------------------------

    /// <summary>Row of the interlaced image that holds logical row <paramref name="row"/>.</summary>
    internal static int InterlacedRow(int row, int rows)
    {
        // Passes: every 8th row from 0, every 8th from 4, every 4th from 2, every 2nd from 1.
        int[] starts = [0, 4, 2, 1];
        int[] steps = [8, 8, 4, 2];
        for (int pass = 0; pass < 4; pass++)
        {
            int passRows = (rows - starts[pass] + steps[pass] - 1) / steps[pass];
            if (passRows <= 0) continue;
            if (row < passRows)
                return starts[pass] + row * steps[pass];
            row -= passRows;
        }
        return rows - 1; // beyond the last pass (malformed); clamp
    }

    private static void WriteNetscapeLoop(Stream gif)
    {
        gif.WriteByte(0x21);
        gif.WriteByte(0xFF);
        gif.WriteByte(0x0B);
        gif.Write("NETSCAPE2.0"u8);
        gif.WriteByte(0x03);
        gif.WriteByte(0x01);
        WriteShort(gif, 0);      // loop forever
        gif.WriteByte(0x00);
    }

    private static void WriteShort(Stream s, int value)
    {
        s.WriteByte((byte)value);
        s.WriteByte((byte)(value >> 8));
    }

    /// <summary>Reads a chain of data sub-blocks up to the 0 terminator.</summary>
    private static byte[] ReadDataBlocks(byte[] data, ref int pos)
    {
        using var buffer = new MemoryStream();
        while (true)
        {
            if (pos >= data.Length) throw new ImageDecodeException("truncated GIF data block");
            int length = data[pos++];
            if (length == 0) break;
            if (pos + length > data.Length) throw new ImageDecodeException("truncated GIF sub-block");
            buffer.Write(data, pos, length);
            pos += length;
        }
        return buffer.ToArray();
    }

    private static (byte, byte, byte) Background(byte[]? table, int index)
    {
        if (table is null || index * 3 + 2 >= table.Length) return (0, 0, 0);
        return (table[index * 3], table[index * 3 + 1], table[index * 3 + 2]);
    }

    private static PixelBuffer Copy(PixelBuffer source) =>
        new(source.Width, source.Height, (byte[])source.Rgb.Clone());

    private static byte[] Slice(byte[] data, int start, int length, string what)
    {
        if (start + length > data.Length)
            throw new ImageDecodeException($"truncated GIF {what}");
        var slice = new byte[length];
        Array.Copy(data, start, slice, 0, length);
        return slice;
    }

    // ------------------------------------------------------------------
    // Palette fitting
    // ------------------------------------------------------------------

    /// <summary>The color table plus the lookup that maps 8-bit RGB to its indices.</summary>
    private sealed class BuiltPalette
    {
        /// <summary>The color table: 3 bytes (R, G, B) per palette entry, zero padded.</summary>
        public required byte[] Table { get; init; }
        /// <summary>15-bit quantized RGB color → palette index for every possible color.</summary>
        public required byte[] Lookup { get; init; }
        /// <summary>Color-table bit width (2..8); the LZW minimum code size.</summary>
        public required int Bits { get; init; }
    }

    /// <summary>Builds a GIF color table that fits the frames' actual colors.</summary>
    private static class PaletteBuilder
    {
        private const int Bins = 32768; // 5 bits per channel

        /// <summary>Histograms the frames' colors and returns the exact table
        /// (≤ 256 distinct colors) or a median-cut approximation.</summary>
        public static BuiltPalette Build(IReadOnlyList<PixelBuffer> frames)
        {
            // Histogram over quantized colors, with exact sums for the means.
            var counts = new int[Bins];
            var sums = new long[Bins * 3];
            foreach (var frame in frames)
            {
                var rgb = frame.Rgb;
                for (int o = 0; o < rgb.Length; o += 3)
                {
                    int key = (rgb[o] >> 3) << 10 | (rgb[o + 1] >> 3) << 5 | (rgb[o + 2] >> 3);
                    counts[key]++;
                    sums[key * 3] += rgb[o];
                    sums[key * 3 + 1] += rgb[o + 1];
                    sums[key * 3 + 2] += rgb[o + 2];
                }
            }

            var colors = new List<(int Key, int Count, double R, double G, double B)>(256);
            for (int key = 0; key < Bins; key++)
            {
                if (counts[key] == 0) continue;
                colors.Add((key, counts[key],
                    (double)sums[key * 3] / counts[key],
                    (double)sums[key * 3 + 1] / counts[key],
                    (double)sums[key * 3 + 2] / counts[key]));
            }
            // Most frequent first, ties by color: deterministic for a given animation.
            colors.Sort((a, b) => a.Count != b.Count ? b.Count.CompareTo(a.Count) : a.Key.CompareTo(b.Key));

            var palette = new List<(double R, double G, double B)>();
            if (colors.Count <= 256)
            {
                palette.AddRange(colors.Select(c => (c.R, c.G, c.B)));
            }
            else
            {
                palette.AddRange(MedianCut(colors, 256));
            }

            int bits = Math.Max(2, BitWidth(palette.Count));
            int tableSize = 1 << bits;
            var table = new byte[tableSize * 3];
            for (int i = 0; i < palette.Count; i++)
            {
                table[i * 3] = (byte)Math.Round(Math.Clamp(palette[i].R, 0, 255));
                table[i * 3 + 1] = (byte)Math.Round(Math.Clamp(palette[i].G, 0, 255));
                table[i * 3 + 2] = (byte)Math.Round(Math.Clamp(palette[i].B, 0, 255));
            }
            return new BuiltPalette { Table = table, Lookup = BuildLookup(palette), Bits = bits };
        }

        /// <summary>Smallest power-of-two width (2..8) that holds <paramref name="count"/> entries.</summary>
        private static int BitWidth(int count)
        {
            int bits = 1;
            while ((1 << bits) < count && bits < 8) bits++;
            return bits;
        }

        /// <summary>Maps every quantized color to the nearest palette entry (squared distance).</summary>
        private static byte[] BuildLookup(List<(double R, double G, double B)> palette)
        {
            var lookup = new byte[Bins];
            int count = palette.Count;
            var pr = new double[count];
            var pg = new double[count];
            var pb = new double[count];
            for (int i = 0; i < count; i++)
            {
                pr[i] = palette[i].R; pg[i] = palette[i].G; pb[i] = palette[i].B;
            }
            for (int key = 0; key < Bins; key++)
            {
                int r = (((key >> 10) & 31) << 3) | 4;
                int g = (((key >> 5) & 31) << 3) | 4;
                int b = ((key & 31) << 3) | 4;
                int best = 0;
                long bestDistance = long.MaxValue;
                for (int i = 0; i < count; i++)
                {
                    long dr = (long)r - (long)Math.Round(pr[i]);
                    long dg = (long)g - (long)Math.Round(pg[i]);
                    long db = (long)b - (long)Math.Round(pb[i]);
                    long distance = dr * dr + dg * dg + db * db;
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = i;
                        if (distance == 0) break;
                    }
                }
                lookup[key] = (byte)best;
            }
            return lookup;
        }

        /// <summary>Splits the color population until <paramref name="target"/> boxes exist.</summary>
        private static IEnumerable<(double R, double G, double B)> MedianCut(
            List<(int Key, int Count, double R, double G, double B)> colors, int target)
        {
            var boxes = new List<List<(int Key, int Count, double R, double G, double B)>> { new(colors) };
            while (boxes.Count < target)
            {
                // Split the box with the largest count-weighted extent along its widest channel.
                int pick = -1;
                double bestScore = 0;
                for (int i = 0; i < boxes.Count; i++)
                {
                    if (boxes[i].Count < 2) continue;
                    double score = boxes[i].Sum(c => c.Count) * WidestRange(boxes[i]);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        pick = i;
                    }
                }
                if (pick < 0) break; // every box is a single color already
                var box = boxes[pick];
                int axis = WidestAxis(box);
                var sorted = box.OrderBy(c => Axis(c, axis)).ThenBy(c => c.Key).ToList();
                long total = sorted.Sum(c => (long)c.Count);
                long running = 0;
                int split = 0;
                for (int i = 0; i < sorted.Count - 1; i++)
                {
                    running += sorted[i].Count;
                    split = i + 1;
                    if (running * 2 >= total) break;
                }
                boxes.RemoveAt(pick);
                boxes.Add(sorted.GetRange(0, split));
                boxes.Add(sorted.GetRange(split, sorted.Count - split));
            }
            foreach (var box in boxes)
            {
                long weight = box.Sum(c => (long)c.Count);
                yield return (
                    box.Sum(c => c.R * c.Count) / weight,
                    box.Sum(c => c.G * c.Count) / weight,
                    box.Sum(c => c.B * c.Count) / weight);
            }
        }

        private static int WidestAxis(List<(int Key, int Count, double R, double G, double B)> box)
        {
            double rr = Range(box, 0), rg = Range(box, 1), rb = Range(box, 2);
            return rr >= rg && rr >= rb ? 0 : rg >= rb ? 1 : 2;
        }

        private static double WidestRange(List<(int Key, int Count, double R, double G, double B)> box)
        {
            int axis = WidestAxis(box);
            return Range(box, axis);
        }

        private static double Range(List<(int Key, int Count, double R, double G, double B)> box, int axis) =>
            box.Max(c => Axis(c, axis)) - box.Min(c => Axis(c, axis));

        private static double Axis((int Key, int Count, double R, double G, double B) c, int axis) => axis switch
        {
            0 => c.R,
            1 => c.G,
            _ => c.B,
        };
    }
}
