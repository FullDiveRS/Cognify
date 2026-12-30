namespace Cognify.Senses;

using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

/// <summary>
/// Native watching, step 1 — getting the pixels. A video is NEVER cut into
/// frame image files: frames arrive as raw gray bytes streamed in memory.
/// Two sources feed <see cref="VisualSignalTokenizer"/>:
///
/// <list type="bullet">
/// <item><description><b>.rawvid</b> — the toolkit's own minimal container:
/// a one-line ASCII header ("COGNIFY-RAWVID width height fps") followed by
/// raw gray bytes, width×height per frame. Deterministic and dependency-free
/// — the workshop and tests use it.</description></item>
/// <item><description><b>any ffmpeg-readable container (mp4/mkv/avi…)</b> —
/// the <see cref="FfmpegVideoSource"/> pipes the file through a stock ffmpeg
/// process that outputs raw gray pixels on stdout; Cognify reads the stream
/// directly and understands the signal itself. ffmpeg only DEMUXES/decodes
/// — every bit of visual understanding happens in Cognify's own code —
/// and no frame is ever written to disk.</description></item>
/// </list>
/// </summary>
public static class VideoSources
{
    /// <summary>A decoded video: gray frames (row-major, 0..255) at fixed size.</summary>
    public sealed record GrayVideo(byte[][] Frames, int Width, int Height, double Fps)
    {
        /// <summary>Clip length in seconds.</summary>
        public double DurationSeconds => Fps > 0 ? Frames.Length / Fps : 0;
    }

    private const string Magic = "COGNIFY-RAWVID";

    /// <summary>Reads a .rawvid container (or falls back to ffmpeg for any
    /// other extension). Throws InvalidDataException with a plain reason.</summary>
    public static GrayVideo Open(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"no such media file: {path}");
        if (path.EndsWith(".rawvid", StringComparison.OrdinalIgnoreCase))
            return ReadRawVid(File.ReadAllBytes(path));
        return FfmpegVideoSource.Decode(path)
               ?? throw new InvalidDataException(
                   $"cannot decode '{Path.GetFileName(path)}': ffmpeg not found and not a .rawvid");
    }

    /// <summary>Parses .rawvid bytes: header line + raw gray frames.</summary>
    public static GrayVideo ReadRawVid(byte[] bytes)
    {
        int nl = Array.IndexOf(bytes, (byte)'\n');
        if (nl <= 0) throw new InvalidDataException("not a .rawvid: missing header line");
        string header = Encoding.ASCII.GetString(bytes, 0, nl).Trim();
        var parts = header.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4 || parts[0] != Magic)
            throw new InvalidDataException($"not a .rawvid: header must be '{Magic} width height fps'");
        if (!int.TryParse(parts[1], out int w) || !int.TryParse(parts[2], out int h)
            || w <= 0 || h <= 0 || !double.TryParse(parts[3], System.Globalization.CultureInfo.InvariantCulture, out double fps))
            throw new InvalidDataException("not a .rawvid: bad width/height/fps");

        int frameBytes = w * h;
        int count = (bytes.Length - nl - 1) / frameBytes;
        if (count <= 0) throw new InvalidDataException("not a .rawvid: no complete frames");
        var frames = new byte[count][];
        for (int f = 0; f < count; f++)
        {
            var frame = new byte[frameBytes];
            Buffer.BlockCopy(bytes, nl + 1 + f * frameBytes, frame, 0, frameBytes);
            frames[f] = frame;
        }
        return new GrayVideo(frames, w, h, fps);
    }

    /// <summary>Writes a .rawvid container — the deterministic test-asset and
    /// workshop generator.</summary>
    public static byte[] WriteRawVid(byte[][] frames, int width, int height, double fps)
    {
        using var ms = new MemoryStream();
        var header = Encoding.ASCII.GetBytes($"{Magic} {width} {height} {fps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}\n");
        ms.Write(header);
        foreach (var f in frames)
        {
            if (f.Length != width * height)
                throw new ArgumentException("every frame must be width×height gray bytes");
            ms.Write(f);
        }
        return ms.ToArray();
    }
}

/// <summary>
/// Piping demuxer for real video/audio containers: shells out to a stock
/// ffmpeg binary (PATH) that converts the container to raw samples/bytes on
/// stdout. Cognify consumes the raw stream directly — frames are never
/// written as image files, and audio is never transcribed; ffmpeg only
/// decodes, all understanding stays in Cognify's own signal code. Returns
/// null when ffmpeg is not installed (callers fall back to .rawvid/.wav).
/// </summary>
public static class FfmpegMediaSource
{
    /// <summary>True when an ffmpeg binary is on PATH.</summary>
    public static bool Available => FindFfmpeg() is not null;

    internal static string? FindFfmpeg()
    {
        var probe = new string[] { "ffmpeg", "/usr/bin/ffmpeg", "/usr/local/bin/ffmpeg" };
        foreach (var p in probe)
        {
            try
            {
                var psi = new ProcessStartInfo(p, "-version")
                { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                using var proc = Process.Start(psi);
                if (proc is null) continue;
                string first = proc.StandardOutput.ReadLine() ?? "";
                proc.WaitForExit(3000);
                if (proc.ExitCode == 0 && first.Contains("ffmpeg", StringComparison.OrdinalIgnoreCase))
                    return p;
            }
            catch { /* not installed */ }
        }
        return null;
    }

    /// <summary>Runs ffmpeg with the given args and returns stdout bytes.</summary>
    internal static byte[]? Run(string ffmpeg, string args, long limitBytes)
    {
        try
        {
            var psi = new ProcessStartInfo(ffmpeg, args)
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            using var ms = new MemoryStream();
            var buf = new byte[65536];
            while (true)
            {
                int read = proc.StandardOutput.BaseStream.Read(buf, 0, buf.Length);
                if (read <= 0) break;
                ms.Write(buf, 0, read);
                if (ms.Length > limitBytes) break;
            }
            proc.WaitForExit(20000);
            return ms.Length > 0 ? ms.ToArray() : null;
        }
        catch { return null; }
    }
}

/// <summary>Video-side piping demuxer: any container → gray frames.</summary>
public static class FfmpegVideoSource
{
    /// <summary>Decodes any ffmpeg-readable video into 32×32 gray frames at
    /// 2 fps (the tokenizer's input size). Null when ffmpeg is unavailable.</summary>
    public static VideoSources.GrayVideo? Decode(string path)
    {
        var ffmpeg = FfmpegMediaSource.FindFfmpeg();
        if (ffmpeg is null) return null;
        string args = $"-hide_banner -loglevel error -i \"{path}\" " +
                      "-vf \"scale=32:32,format=gray,fps=2\" -frames:v 128 " +
                      "-f rawvideo -";
        var bytes = FfmpegMediaSource.Run(ffmpeg, args, 32 * 32 * 128);
        if (bytes is null || bytes.Length < 32 * 32) return null;
        int frameBytes = 32 * 32;
        int count = bytes.Length / frameBytes;
        var frames = new byte[count][];
        for (int f = 0; f < count; f++)
        {
            var frame = new byte[frameBytes];
            Buffer.BlockCopy(bytes, f * frameBytes, frame, 0, frameBytes);
            frames[f] = frame;
        }
        return new VideoSources.GrayVideo(frames, 32, 32, 2);
    }
}

/// <summary>Audio-side piping demuxer: any container → 16 kHz mono PCM.</summary>
public static class FfmpegAudioSource
{
    /// <summary>Decodes any ffmpeg-readable media's audio into PCM for
    /// <see cref="WavReader"/>-style analysis. Null when ffmpeg is unavailable.</summary>
    public static WavReader.MonoSignal? Decode(string path)
    {
        var ffmpeg = FfmpegMediaSource.FindFfmpeg();
        if (ffmpeg is null) return null;
        string args = $"-hide_banner -loglevel error -i \"{path}\" " +
                      "-vn -f s16le -acodec pcm_s16le -ac 1 -ar 16000 -";
        var bytes = FfmpegMediaSource.Run(ffmpeg, args, 16000 * 2 * 60);
        if (bytes is null || bytes.Length < 4) return null;
        var samples = new double[bytes.Length / 2];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i * 2)) / 32768.0;
        return new WavReader.MonoSignal(samples, 16000);
    }
}
