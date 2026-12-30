using System.Text;
using Cognify.Core;
using Cognify.Generation;
using Cognify.Imaging;

namespace Cognify.Tests;

/// <summary>
/// Compatibility tests for the media stack: the bytes Cognify writes must be
/// structurally exact (checked with a strict RIFF walker and by reading them
/// back with the library's own decoders), the intent parser must keep the
/// user's casing, and the file store must survive restarts.
/// </summary>
public class MediaCompatibilityTests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cognify-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static PixelBuffer Solid(int width, int height, byte r, byte g, byte b)
    {
        var image = new PixelBuffer(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                image.SetPixel(x, y, r, g, b);
        return image;
    }

    private static PixelBuffer Flat(int width, int height, int frame)
    {
        var image = new PixelBuffer(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int index = (x / 10 + y / 10 * 4 + frame) % 16;
                image.SetPixel(x, y, (byte)(index % 4 * 60 + 10), (byte)(index / 4 * 60 + 10), (byte)(frame * 60 + 10));
            }
        return image;
    }

    private static PixelBuffer Gradient(int width, int height, int frame)
    {
        var image = new PixelBuffer(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                image.SetPixel(x, y, (byte)((x * 7 + frame * 3) & 0xFF), (byte)(y * 5 & 0xFF), (byte)((x + y + frame) & 0xFF));
        return image;
    }

    // ---- AVI -----------------------------------------------------------------

    [Fact]
    public void Avi_ChunkSizesMatchWhatIsWritten()
    {
        var frames = Enumerable.Range(0, 5).Select(i => Gradient(101, 70, i)).ToList();
        byte[] avi = AviWriter.Encode(frames, framesPerSecond: 12);

        Assert.Equal("RIFF", Encoding.ASCII.GetString(avi, 0, 4));
        Assert.Equal("AVI ", Encoding.ASCII.GetString(avi, 8, 4));
        int riffSize = BitConverter.ToInt32(avi, 4);
        Assert.Equal(avi.Length - 8, riffSize); // the declared size covers the whole file

        var problems = new List<string>();
        Walk(avi, 12, 8 + riffSize, 0, problems);
        Assert.Empty(problems);

        int strh = IndexOf(avi, "strh"u8);
        int strf = IndexOf(avi, "strf"u8);
        Assert.Equal(56, BitConverter.ToInt32(avi, strh + 4));  // AVISTREAMHEADER
        Assert.Equal(strf, strh + 8 + 56);                      // strf follows immediately
        Assert.Equal(40, BitConverter.ToInt32(avi, strf + 4));  // BITMAPINFOHEADER
        Assert.Equal(40, BitConverter.ToInt32(avi, strf + 8));  // biSize
        Assert.Equal(101, BitConverter.ToInt32(avi, strf + 12));
        Assert.Equal(70, BitConverter.ToInt32(avi, strf + 16));
        Assert.Equal(12, BitConverter.ToInt32(avi, strh + 8 + 24)); // dwRate == dwScale * fps
    }

    [Fact]
    public void Avi_RoundTripsPixelsThroughTheReader()
    {
        var frames = Enumerable.Range(0, 4).Select(i => Gradient(101, 70, i)).ToList();
        var video = AviReader.Decode(AviWriter.Encode(frames, framesPerSecond: 15));

        Assert.Equal(4, video.Frames.Count);
        Assert.Equal(15, video.FramesPerSecond);
        Assert.Equal(101, video.Width);
        Assert.Equal(70, video.Height);
        Assert.Equal(4 / 15.0, video.DurationSeconds, precision: 6);
        for (int i = 0; i < frames.Count; i++)
            Assert.Equal(frames[i].Rgb, video.Frames[i].Rgb);
    }

    [Fact]
    public void Avi_ReaderRejectsCompressedAndGarbage()
    {
        Assert.Throws<InvalidDataException>(() => AviReader.Decode("hello world, not a video"u8.ToArray()));
        // A 'vids' stream whose format says MJPEG must be refused by name.
        byte[] avi = AviWriter.Encode([Solid(64, 64, 1, 2, 3)], 10);
        int strf = IndexOf(avi, "strf"u8);
        Encoding.ASCII.GetBytes("MJPG").CopyTo(avi, strf + 8 + 16);
        var ex = Assert.Throws<InvalidDataException>(() => AviReader.Decode(avi));
        Assert.Contains("MJPG", ex.Message);
    }

    // ---- GIF -----------------------------------------------------------------

    [Fact]
    public void Gif_DecodeHonoursFrameOffsetTransparencyAndDelay()
    {
        // Logical screen 20x20; a 4x3 image at (5,7), index 1 transparent, delay 7.
        var gif = new GifBuilder(20, 20, (10, 20, 30), (99, 99, 99), (200, 0, 0), (0, 200, 0));
        byte[] indices = [0, 1, 2, 3, 0, 1, 2, 3, 0, 1, 2, 3];
        gif.Frame(left: 5, top: 7, width: 4, height: 3, indices, delayCentiseconds: 7, transparentIndex: 1);

        var frame = GifCodec.DecodeFirstFrame(gif.ToArray());

        Assert.Equal(20, frame.Pixels.Width);   // the canvas, not the sub-rectangle
        Assert.Equal(20, frame.Pixels.Height);
        Assert.Equal(7, frame.DelayCentiseconds);
        Assert.Equal((10, 20, 30), frame.Pixels.GetPixel(5, 7));
        Assert.Equal((0, 0, 0), frame.Pixels.GetPixel(6, 7));     // transparent: untouched canvas
        Assert.Equal((200, 0, 0), frame.Pixels.GetPixel(7, 7));
        Assert.Equal((0, 200, 0), frame.Pixels.GetPixel(8, 7));
        Assert.Equal((10, 20, 30), frame.Pixels.GetPixel(5, 8));   // next row starts over
        Assert.Equal((0, 0, 0), frame.Pixels.GetPixel(9, 7));     // just past the image
        Assert.Equal((0, 0, 0), frame.Pixels.GetPixel(5, 6));     // just above the image
    }

    [Fact]
    public void Gif_DecodeFramesAppliesDisposalMethods()
    {
        // Frame 1: all red. Frame 2: 2x2 blue at (0,0) with disposal 2 (restore to
        // background = green). Frame 3: single white pixel at (7,7).
        var gif = new GifBuilder(8, 8, (200, 0, 0), (0, 0, 255), (0, 200, 0), (255, 255, 255));
        gif.Frame(0, 0, 8, 8, Enumerable.Repeat((byte)0, 64).ToArray(), 5);
        gif.Frame(0, 0, 2, 2, Enumerable.Repeat((byte)1, 4).ToArray(), 5, disposal: 2);
        gif.Frame(7, 7, 1, 1, [3], 5);
        var frames = GifCodec.DecodeFrames(gif.ToArray());

        Assert.Equal(3, frames.Count);
        Assert.Equal((0, 0, 255), frames[1].Pixels.GetPixel(0, 0));
        Assert.Equal((0, 200, 0), frames[2].Pixels.GetPixel(1, 1)); // background restored
        Assert.Equal((200, 0, 0), frames[2].Pixels.GetPixel(2, 2)); // rest untouched
        Assert.Equal((255, 255, 255), frames[2].Pixels.GetPixel(7, 7));

        // Disposal 3 (restore to previous): the blue patch vanishes again.
        var restore = new GifBuilder(8, 8, (200, 0, 0), (0, 0, 255), (0, 200, 0), (255, 255, 255));
        restore.Frame(0, 0, 8, 8, Enumerable.Repeat((byte)0, 64).ToArray(), 5);
        restore.Frame(0, 0, 2, 2, Enumerable.Repeat((byte)1, 4).ToArray(), 5, disposal: 3);
        restore.Frame(7, 7, 1, 1, [3], 5);
        var restored = GifCodec.DecodeFrames(restore.ToArray());
        Assert.Equal((200, 0, 0), restored[2].Pixels.GetPixel(0, 0));
    }

    [Fact]
    public void Gif_DecodeDeInterlaces()
    {
        // One column, eight rows, gray level = row number; rows arrive in pass order.
        var colors = Enumerable.Range(0, 8).Select(i => ((byte)(i * 30), (byte)(i * 30), (byte)(i * 30))).ToArray();
        var gif = new GifBuilder(1, 8, colors);
        gif.Frame(0, 0, 1, 8, [0, 4, 2, 6, 1, 3, 5, 7], 3, interlaced: true);

        var frame = GifCodec.DecodeFirstFrame(gif.ToArray());
        for (int y = 0; y < 8; y++)
            Assert.Equal((byte)(y * 30), frame.Pixels.GetPixel(0, y).R);
    }

    [Fact]
    public void Gif_EncodeAdaptivePalette_IsLosslessForFlatColors_AndReadsBack()
    {
        // Sixteen well-separated colors per frame: the fitted palette holds every one.
        var frames = Enumerable.Range(0, 3).Select(i => Flat(40, 30, i)).ToList();
        byte[] bytes = GifCodec.EncodeAnimation(frames, delayCentiseconds: 4);

        // The palette is exact, so the round trip is pixel-perfect.
        var decoded = GifCodec.DecodeFrames(bytes);
        Assert.Equal(3, decoded.Count);
        Assert.Equal(4, decoded[0].DelayCentiseconds);
        for (int i = 0; i < frames.Count; i++)
            Assert.Equal(frames[i].Rgb, decoded[i].Pixels.Rgb);
    }

    [Fact]
    public void Gif_EncodeManyColors_StaysCloseToTheOriginal()
    {
        // 64x64 with three channels varying independently: > 256 colors, so the
        // palette is a median-cut approximation.
        var image = new PixelBuffer(64, 64);
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
                image.SetPixel(x, y, (byte)(x * 4), (byte)(y * 4), (byte)((x + y) * 2));
        byte[] bytes = GifCodec.EncodeAnimation([image], 5);
        var decoded = GifCodec.DecodeFirstFrame(bytes).Pixels;

        long error = 0;
        for (int i = 0; i < image.Rgb.Length; i++)
            error += Math.Abs(image.Rgb[i] - decoded.Rgb[i]);
        double meanError = error / (double)image.Rgb.Length;
        Assert.True(meanError < 12, $"mean channel error {meanError:0.00} is too high for a 256-color palette");
    }

    // ---- WAV -----------------------------------------------------------------

    [Fact]
    public void Wav_DecodesExtensiblePcmHeader()
    {
        // WAVE_FORMAT_EXTENSIBLE (40-byte fmt), PCM sub-format, 8000 Hz mono 16-bit.
        byte[] data = [0x01, 0x00, 0xFF, 0x7F, 0x00, 0x80]; // 1, 32767, -32768
        byte[] wav = BuildWav(formatTag: 0xFFFE, channels: 1, rate: 8000, bits: 16, data, extensible: true);
        var clip = WavCodec.Decode(wav);

        Assert.Equal(8000, clip.SampleRate);
        Assert.Equal(3, clip.Samples.Length);
        Assert.Equal(1.0 / 32768.0, clip.Samples[0], precision: 9);
        Assert.Equal(32767 / 32768.0, clip.Samples[1], precision: 9);
        Assert.Equal(-1.0, clip.Samples[2], precision: 9);
    }

    [Fact]
    public void Wav_DecodesG711()
    {
        var alaw = WavCodec.Decode(BuildWav(6, 1, 8000, 8, [0xD5, 0x55, 0xAA]));
        Assert.Equal(0, alaw.Samples[0], precision: 3);
        Assert.Equal(0, alaw.Samples[1], precision: 3);
        Assert.True(alaw.Samples[2] > 0.97 && alaw.Samples[2] <= 1.0);

        var mulaw = WavCodec.Decode(BuildWav(7, 1, 8000, 8, [0xFF, 0x00, 0x80]));
        Assert.Equal(0, mulaw.Samples[0], precision: 3);
        Assert.True(mulaw.Samples[1] < -0.97);
        Assert.True(mulaw.Samples[2] > 0.97);
    }

    [Fact]
    public void Wav_RejectsCorruptHeadersQuickly()
    {
        // fmt chunk with an insane size must not loop forever or index out of range.
        byte[] wav = BuildWav(1, 1, 8000, 16, [0, 0]);
        wav[16] = 0xFF; wav[17] = 0xFF; wav[18] = 0xFF; wav[19] = 0x7F; // fmt size = int.MaxValue
        Assert.Throws<InvalidDataException>(() => WavCodec.Decode(wav));

        Assert.Throws<InvalidDataException>(() => WavCodec.Decode("RIFFxxxxWAVEjunk"u8.ToArray()));
    }

    [Fact]
    public void Wav_RoundTrips()
    {
        double[] samples = [0, 0.25, -0.5, 0.99, -1];
        var clip = WavCodec.Decode(WavCodec.Encode(samples, 16000));
        Assert.Equal(16000, clip.SampleRate);
        for (int i = 0; i < samples.Length; i++)
            Assert.Equal(samples[i], clip.Samples[i], precision: 3);
    }

    // ---- Rendering settings ------------------------------------------------------

    [Fact]
    public void Rendering_HonoursFrameRateAndSizes()
    {
        var backend = new RenderingMediaBackend(TempDir(), 16000, saveFiles: false, new RenderSettings
        {
            FramesPerSecond = 12,
            StillWidth = 64,
            StillHeight = 48,
            AnimationWidth = 33, // deliberately not a multiple of 4
            AnimationHeight = 24,
        });

        var image = backend.Generate(new GenerationRequest("a calm lake", MediaType.Image));
        Assert.Equal((64, 48), (image.Width, image.Height));

        var video = backend.Generate(new GenerationRequest("waves", MediaType.Video, 1.5));
        Assert.Equal(12, video.FramesPerSecond);
        Assert.Equal(18, video.FrameCount);       // 1.5 s * 12 fps, no truncation
        Assert.Equal(1.5, video.DurationSeconds, precision: 6);
        var decoded = AviReader.Decode(video.Data!);
        Assert.Equal(18, decoded.Frames.Count);
        Assert.Equal((33, 24), (decoded.Width, decoded.Height));

        var gif = backend.Generate(new GenerationRequest("bouncing ball", MediaType.Gif, 1));
        // 12 fps cannot be stored exactly (delays are 1/100 s): 8 cs → 12.5 fps.
        Assert.Equal(13, gif.FramesPerSecond);    // reported rate, rounded
        Assert.Equal(12, gif.FrameCount);         // 1 s * 12.5 fps
        Assert.Equal(0.96, gif.DurationSeconds, precision: 6);
        Assert.Equal(12, GifCodec.DecodeFrames(gif.Data!).Count);
    }

    [Fact]
    public void Module_PassesOptionsToTheBackend()
    {
        using var mind = MindBuilder.Create("Artist")
            .WithMediaGeneration(g => g.Fps(6).VideoSeconds(2).ImageSize(48, 32).EnableFileOutput = false)
            .Build();

        var image = mind.GenerateMedia("a red sports car", MediaType.Image)!;
        Assert.Equal((48, 32), (image.Width, image.Height));

        var video = mind.GenerateMedia("ocean waves", MediaType.Video, 2)!;
        Assert.Equal(6, video.FramesPerSecond);
        Assert.Equal(12, video.FrameCount);
        Assert.Equal(2, video.DurationSeconds, precision: 6);
    }

    [Fact]
    public void Module_HonoursSizeWrittenInThePrompt()
    {
        using var mind = MindBuilder.Create("Artist")
            .WithMediaGeneration(g => g.EnableFileOutput = false)
            .Build();

        var intent = MediaGenerationModule.MatchIntent("Generate an image of a lighthouse at 800x600 please");
        Assert.NotNull(intent);
        Assert.Equal(MediaType.Image, intent!.Value.type);
        Assert.Equal("lighthouse at 800x600 please", intent.Value.prompt);

        var artifact = mind.GenerateMedia(new GenerationRequest(
            MediaGenerationModule.WithoutSizeHint(intent.Value.prompt), MediaType.Image, 0, "", 800, 600))!;
        Assert.Equal("lighthouse please", artifact.Prompt);
        Assert.Equal((800, 600), (artifact.Width, artifact.Height));
    }

    [Fact]
    public void IntentParser_KeepsCasing_AndUnderstandsMoreRequests()
    {
        var image = MediaGenerationModule.MatchIntent("Generate an Image of a Red Sports Car");
        Assert.Equal("Red Sports Car", image!.Value.prompt);

        Assert.Equal(MediaType.Audio, MediaGenerationModule.MatchIntent("sing happy birthday")!.Value.type);
        Assert.Equal("music", MediaGenerationModule.MatchIntent("sing happy birthday")!.Value.style);
        Assert.Equal(MediaType.Audio, MediaGenerationModule.MatchIntent("make a sound")!.Value.type);
        Assert.Equal(MediaType.Audio, MediaGenerationModule.MatchIntent("synthesize rain on a tin roof")!.Value.type);
        Assert.Equal(MediaType.Gif, MediaGenerationModule.MatchIntent("animate a bouncing ball for 2 seconds")!.Value.type);
        Assert.Equal(2, MediaGenerationModule.MatchIntent("animate a bouncing ball for 2 seconds")!.Value.seconds);
        Assert.Equal(MediaType.Video, MediaGenerationModule.MatchIntent("make a clip of waves for 3.5 seconds")!.Value.type);
        Assert.Equal(3.5, MediaGenerationModule.MatchIntent("make a clip of waves for 3.5 seconds")!.Value.seconds);
        Assert.Equal(MediaType.Image, MediaGenerationModule.MatchIntent("draw a cat")!.Value.type);
        Assert.Equal("cat", MediaGenerationModule.MatchIntent("draw a cat")!.Value.prompt);

        var speech = MediaGenerationModule.MatchIntent("Yume, say Hello There My Friend", "Yume");
        Assert.Equal(MediaType.Speech, speech!.Value.type);
        Assert.Equal("Hello There My Friend", speech.Value.prompt);

        var quoted = MediaGenerationModule.MatchIntent("say \"Good Morning\" warmly");
        Assert.Equal("Good Morning", quoted!.Value.prompt);

        Assert.Equal(MediaType.Speech, MediaGenerationModule.MatchIntent("say \"good morning\" warmly")!.Value.type);
        Assert.Null(MediaGenerationModule.MatchIntent("do you know what memories are, if so say yes and if not say no"));
        Assert.Null(MediaGenerationModule.MatchIntent("where would you say the line is"));
        Assert.Null(MediaGenerationModule.MatchIntent("what is the weather like?"));
    }

    // ---- File store ----------------------------------------------------------------

    [Fact]
    public void FileStore_ResumesNumberingAfterRestart()
    {
        string dir = TempDir();
        var first = new MediaFileStore(dir);
        string one = first.Save("image", ".png", [1, 2, 3]);

        var second = new MediaFileStore(dir);   // a new mind over the same directory
        string two = second.Save("image", ".png", [4, 5, 6]);

        Assert.Equal("image-0001.png", Path.GetFileName(one));
        Assert.Equal("image-0002.png", Path.GetFileName(two));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(one)); // never overwritten
        Assert.Equal(new[] { "image-0002.png (0 KB)", "image-0001.png (0 KB)" }, second.ListFiles());
        Assert.Equal(6, second.TotalBytes());
        Assert.Equal(one, second.Resolve("image-0001.png"));
        Assert.Throws<FileNotFoundException>(() => second.Resolve("../" + Path.GetFileName(dir)));
        Assert.Throws<FileNotFoundException>(() => second.Resolve("missing.png"));
    }

    [Fact]
    public void FileStore_SaveImageUsesTheSameCounter()
    {
        string dir = TempDir();
        var store = new MediaFileStore(dir);
        store.Save("image", ".png", [1]);
        string path = store.SaveImage("image", Solid(4, 4, 9, 9, 9), ImageFormat.Png);
        Assert.Equal("image-0002.png", Path.GetFileName(path));
        Assert.Equal((4, 4), (ImageIO.Load(path).Width, ImageIO.Load(path).Height));
    }

    // ---- Watching a video -------------------------------------------------------------

    [Fact]
    public void LookAtVideo_DescribesGeneratedAviAndGif()
    {
        string dir = TempDir();
        using var mind = MindBuilder.Create("Watcher")
            .WithMediaGeneration(g => g.MediaDir(dir).VideoSeconds(1).Fps(10))
            .Build();

        var video = mind.GenerateMedia("waves rolling onto a shore", MediaType.Video, 1)!;
        string aviReport = mind.LookAtVideo(video.FileName);
        Assert.Contains("160x120, 10 frames at 10 fps (1 s)", aviReport);
        Assert.Contains("motion", aviReport);

        var gif = mind.GenerateMedia("a bouncing red ball", MediaType.Gif, 1)!;
        string gifReport = mind.LookAtVideo(gif.FileName);
        Assert.Contains("frames at 10 fps", gifReport);

        Assert.Throws<InvalidDataException>(() => mind.LookAtVideo(WriteText(dir)));
    }

    [Fact]
    public void VideoStats_TellStillFromMotion()
    {
        var still = VideoStats.Measure([Solid(16, 16, 10, 10, 10), Solid(16, 16, 10, 10, 10)], 10);
        Assert.True(still.IsStatic);
        Assert.Equal(0, still.MeanMotion);
        Assert.Equal("black", still.DominantColors[0]);
        Assert.Contains("no visible motion", still.Describe());

        var moving = VideoStats.Measure([Solid(16, 16, 255, 0, 0), Solid(16, 16, 0, 0, 255)], 10);
        Assert.False(moving.IsStatic);
        Assert.Equal(1.0, moving.MeanMotion, precision: 6);
        Assert.Contains("strong motion", moving.Describe());
    }

    // ---- helpers ----------------------------------------------------------------------

    private static string WriteText(string dir)
    {
        string path = Path.Combine(dir, "notes.txt");
        File.WriteAllText(path, "not a video");
        return path;
    }

    private static void Walk(byte[] data, int start, int end, int depth, List<string> problems)
    {
        int pos = start;
        while (pos + 8 <= end)
        {
            string id = Encoding.ASCII.GetString(data, pos, 4);
            int size = BitConverter.ToInt32(data, pos + 4);
            int bodyEnd = pos + 8 + size + (size & 1);
            if (bodyEnd > end)
            {
                problems.Add($"{id} overruns its parent by {bodyEnd - end}");
                return;
            }
            if (id is "RIFF" or "LIST")
            {
                Walk(data, pos + 12, pos + 8 + size, depth + 1, problems);
                if (pos + 12 > end) problems.Add($"{id} too small");
            }
            pos = bodyEnd;
        }
        if (pos != end) problems.Add($"{end - pos} unparsed bytes");
    }

    private static int IndexOf(byte[] haystack, ReadOnlySpan<byte> needle)
    {
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle)) return i;
        return -1;
    }

    /// <summary>Builds a canonical 44-byte WAV, or a 40-byte extensible fmt when asked.</summary>
    private static byte[] BuildWav(ushort formatTag, ushort channels, int rate, ushort bits, byte[] data, bool extensible = false)
    {
        using var s = new MemoryStream();
        using var w = new BinaryWriter(s, Encoding.UTF8, leaveOpen: true);
        int blockAlign = channels * bits / 8;
        int fmtSize = extensible ? 40 : 16;
        w.Write("RIFF"u8);
        w.Write(4 + (8 + fmtSize) + (8 + data.Length));
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(fmtSize);
        w.Write(formatTag);
        w.Write(channels);
        w.Write(rate);
        w.Write(rate * blockAlign);
        w.Write((ushort)blockAlign);
        w.Write(bits);
        if (extensible)
        {
            w.Write((ushort)22);
            w.Write((ushort)bits);
            w.Write((uint)4);
            w.Write(new byte[] { 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71 });
        }
        w.Write("data"u8);
        w.Write(data.Length);
        w.Write(data);
        w.Flush();
        return s.ToArray();
    }

    /// <summary>Hand-builds GIF bytes so decoder features can be exercised precisely.</summary>
    private sealed class GifBuilder
    {
        private readonly MemoryStream _s = new();
        private readonly int _bits;

        public GifBuilder(int width, int height, params (byte R, byte G, byte B)[] colors)
        {
            int bits = 2;
            while ((1 << bits) < colors.Length && bits < 8) bits++;
            _bits = bits;
            _s.Write("GIF89a"u8);
            WriteShort(width);
            WriteShort(height);
            _s.WriteByte((byte)(0x80 | 0x70 | (bits - 1))); // global table, color resolution 8
            _s.WriteByte(2);                                // background = color 2
            _s.WriteByte(0);
            var table = new byte[(1 << bits) * 3];
            for (int i = 0; i < colors.Length; i++)
            {
                table[i * 3] = colors[i].R;
                table[i * 3 + 1] = colors[i].G;
                table[i * 3 + 2] = colors[i].B;
            }
            _s.Write(table);
        }

        public void Frame(int left, int top, int width, int height, byte[] indices, int delayCentiseconds,
            int transparentIndex = -1, int disposal = 0, bool interlaced = false)
        {
            _s.WriteByte(0x21);
            _s.WriteByte(0xF9);
            _s.WriteByte(0x04);
            _s.WriteByte((byte)((disposal << 2) | (transparentIndex >= 0 ? 1 : 0)));
            WriteShort(delayCentiseconds);
            _s.WriteByte((byte)Math.Max(0, transparentIndex));
            _s.WriteByte(0x00);
            _s.WriteByte(0x2C);
            WriteShort(left);
            WriteShort(top);
            WriteShort(width);
            WriteShort(height);
            _s.WriteByte((byte)(interlaced ? 0x40 : 0x00));
            _s.WriteByte((byte)_bits);
            byte[] lzw = UncompressedLzw(indices, _bits);
            for (int offset = 0; offset < lzw.Length; offset += 255)
            {
                int take = Math.Min(255, lzw.Length - offset);
                _s.WriteByte((byte)take);
                _s.Write(lzw, offset, take);
            }
            _s.WriteByte(0x00);
        }

        public byte[] ToArray()
        {
            _s.WriteByte(0x3B);
            return _s.ToArray();
        }

        /// <summary>Literal codes separated by CLEAR codes: valid LZW that never grows the table.</summary>
        private static byte[] UncompressedLzw(byte[] indices, int bits)
        {
            int codeSize = bits + 1;
            int clear = 1 << bits, end = clear + 1;
            var codes = new List<int>(indices.Length * 2 + 2) { clear };
            foreach (byte index in indices)
            {
                codes.Add(index);
                codes.Add(clear);
            }
            codes.Add(end);
            var output = new List<byte>();
            int buffer = 0, count = 0;
            foreach (int code in codes)
            {
                buffer |= code << count;
                count += codeSize;
                while (count >= 8)
                {
                    output.Add((byte)(buffer & 0xFF));
                    buffer >>= 8;
                    count -= 8;
                }
            }
            if (count > 0) output.Add((byte)(buffer & 0xFF));
            return output.ToArray();
        }

        private void WriteShort(int value)
        {
            _s.WriteByte((byte)value);
            _s.WriteByte((byte)(value >> 8));
        }
    }
}
