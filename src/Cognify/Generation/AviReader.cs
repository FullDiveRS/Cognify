using Cognify.Imaging;
using System.Text;

namespace Cognify.Generation;

/// <summary>A decoded AVI clip: its frames plus the timing they were written with.</summary>
public sealed class AviVideo
{
    internal AviVideo(IReadOnlyList<PixelBuffer> frames, double framesPerSecond)
    {
        Frames = frames;
        FramesPerSecond = framesPerSecond;
    }

    /// <summary>The decoded frames, in playback order.</summary>
    public IReadOnlyList<PixelBuffer> Frames { get; }

    /// <summary>Playback rate in frames per second (from the stream header).</summary>
    public double FramesPerSecond { get; }

    /// <summary>Width in pixels.</summary>
    public int Width => Frames.Count > 0 ? Frames[0].Width : 0;

    /// <summary>Height in pixels.</summary>
    public int Height => Frames.Count > 0 ? Frames[0].Height : 0;

    /// <summary>Duration in seconds.</summary>
    public double DurationSeconds => FramesPerSecond > 0 ? Frames.Count / FramesPerSecond : 0;
}

/// <summary>
/// Pure-C# reader for uncompressed AVI files ('00db' DIB frames, 24- or
/// 32-bit, bottom-up or top-down) — the profile <see cref="AviWriter"/>
/// writes, so every video the mind renders can be read back frame by frame.
/// Compressed codecs are refused with a clear message instead of garbage.
/// </summary>
public static class AviReader
{
    /// <summary>True when the bytes carry the RIFF/AVI signature.</summary>
    public static bool LooksLikeAvi(byte[] data) =>
        data.Length >= 12 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F'
        && data[8] == 'A' && data[9] == 'V' && data[10] == 'I' && data[11] == ' ';

    /// <summary>Decodes an AVI byte stream.</summary>
    public static AviVideo Decode(byte[] data)
    {
        if (!LooksLikeAvi(data))
            throw new InvalidDataException("not a RIFF/AVI stream");

        var state = new ParseState();
        Walk(data, 12, data.Length, state);

        if (state.Compression != 0)
            throw new InvalidDataException(
                $"compressed AVI (codec '{Fourcc(state.Compression)}') cannot be read; only uncompressed DIB video is supported");
        if (state.Frames.Count == 0)
            throw new InvalidDataException("AVI contains no uncompressed DIB frames");

        double fps = state.Rate > 0 && state.Scale > 0
            ? (double)state.Rate / state.Scale
            : state.UsecPerFrame > 0 ? 1_000_000.0 / state.UsecPerFrame : 10;
        return new AviVideo(state.Frames, fps);
    }

    /// <summary>Loads and decodes an AVI file.</summary>
    public static AviVideo Load(string path) => Decode(File.ReadAllBytes(path));

    // ------------------------------------------------------------------

    private sealed class ParseState
    {
        public readonly List<PixelBuffer> Frames = new();
        public int Width, ImageHeight, BitCount, Compression;
        public int Scale, Rate, UsecPerFrame;
        public int VideoStream = -1;
        public int StreamIndex = -1;
        public bool FormatSeen;

        public void OnChunk(string id, byte[] body)
        {
            switch (id)
            {
                case "avih" when body.Length >= 20:
                    UsecPerFrame = Int(body, 0);
                    break;
                case "strh" when body.Length >= 28:
                    StreamIndex++;
                    if (Text(body, 0, 4) == "vids")
                    {
                        VideoStream = StreamIndex;
                        Scale = Int(body, 20);
                        Rate = Int(body, 24);
                    }
                    break;
                case "strf" when body.Length >= 40 && VideoStream == StreamIndex && VideoStream >= 0:
                    Width = Int(body, 4);
                    ImageHeight = Int(body, 8);
                    BitCount = body[14] | (body[15] << 8);
                    Compression = Int(body, 16);
                    FormatSeen = true;
                    break;
            }
        }

        public void OnFrame(byte[] body)
        {
            if (!FormatSeen)
                throw new InvalidDataException("AVI frame appeared before the video stream format");
            if (Compression != 0)
                throw new InvalidDataException(
                    $"compressed AVI (codec '{Fourcc(Compression)}') cannot be read; only uncompressed DIB video is supported");
            int height = Math.Abs(ImageHeight);
            if (Width <= 0 || height <= 0)
                throw new InvalidDataException("AVI stream format has no frame size");
            Frames.Add(DecodeDib(body, Width, height, BitCount, ImageHeight > 0));
        }
    }

    private static void Walk(byte[] data, int start, int end, ParseState state)
    {
        int pos = start;
        while (pos + 8 <= end)
        {
            string id = Text(data, pos, 4);
            int size = Int(data, pos + 4);
            if (size < 0 || pos + 8L + size > end)
                break; // truncated or corrupt tail: keep what was read so far
            int body = pos + 8;
            if (id is "RIFF" or "LIST")
                Walk(data, body + 4, body + size, state);
            else if (id.Length == 4 && id[2] == 'd' && (id[3] == 'b' || id[3] == 'c')
                     && char.IsAsciiDigit(id[0]) && char.IsAsciiDigit(id[1]))
                state.OnFrame(data.AsSpan(body, size).ToArray());
            else
                state.OnChunk(id, data.AsSpan(body, size).ToArray());
            pos = body + size + (size & 1);
        }
    }

    private static PixelBuffer DecodeDib(byte[] dib, int width, int height, int bitCount, bool bottomUp)
    {
        int bytesPerPixel = bitCount switch
        {
            24 => 3,
            32 => 4,
            _ => throw new InvalidDataException($"unsupported AVI DIB bit depth {bitCount} (only 24/32-bit)"),
        };
        int stride = (width * bytesPerPixel + 3) & ~3;
        if (dib.Length < stride * height)
            throw new InvalidDataException("truncated AVI frame");

        var frame = new PixelBuffer(width, height);
        for (int y = 0; y < height; y++)
        {
            int s = (bottomUp ? height - 1 - y : y) * stride;
            int d = y * width * 3;
            for (int x = 0; x < width; x++, s += bytesPerPixel, d += 3)
            {
                frame.Rgb[d] = dib[s + 2];
                frame.Rgb[d + 1] = dib[s + 1];
                frame.Rgb[d + 2] = dib[s];
            }
        }
        return frame;
    }

    private static string Fourcc(int value) =>
        Encoding.ASCII.GetString([(byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24)]);

    private static int Int(byte[] b, int o) => b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);

    private static string Text(byte[] b, int o, int n) => Encoding.ASCII.GetString(b, o, n);
}
