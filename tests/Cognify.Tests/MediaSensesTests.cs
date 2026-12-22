using Cognify.Core;
using Cognify.Senses;

namespace Cognify.Tests;

/// <summary>
/// Round 9 — native media senses: the mind hears real waveforms (parsed
/// WAV, spectral tokens, NO transcription) and watches real videos (frames
/// streamed in memory, temporal tokens, NO frame files), binding both to
/// captions through trained MediaSenseBook entries.
/// </summary>
public class MediaSensesTests : IDisposable
{
    private readonly string _dir;

    public MediaSensesTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "cognify-media-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    // ---- synthetic media generators ---------------------------------------

    private static string WriteSineWav(string path, double hz, double seconds = 1.0)
    {
        int rate = 8000;
        int n = (int)(rate * seconds);
        var s = new double[n];
        for (int i = 0; i < n; i++) s[i] = 0.5 * Math.Sin(2 * Math.PI * hz * i / rate);
        File.WriteAllBytes(path, WavReader.Write(s, rate));
        return path;
    }

    private static string WriteNoiseWav(string path, int seed, double seconds = 1.0)
    {
        int rate = 8000;
        int n = (int)(rate * seconds);
        var s = new double[n];
        var rng = new Random(seed);
        for (int i = 0; i < n; i++) s[i] = rng.NextDouble() * 1.6 - 0.8;  // loud noise
        File.WriteAllBytes(path, WavReader.Write(s, rate));
        return path;
    }

    private static string WriteRawVid(string path, int width, int height, double fps,
        bool movingBar, int frames = 8)
    {
        var fs = new byte[frames][];
        for (int f = 0; f < frames; f++)
        {
            var frame = new byte[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    if (movingBar)
                    {
                        int barX = (f * 4 + (f * 4) / width * width) % (width + 8) - 4;
                        frame[y * width + x] = x >= barX && x < barX + 4 ? (byte)240 : (byte)20;
                    }
                    else
                    {
                        // static checkerboard — same every frame (no motion)
                        frame[y * width + x] = ((x / 4 + y / 4) % 2 == 0) ? (byte)220 : (byte)40;
                    }
                }
            fs[f] = frame;
        }
        File.WriteAllBytes(path, VideoSources.WriteRawVid(fs, width, height, fps));
        return path;
    }

    // ---- WAV round trip ----------------------------------------------------

    [Fact]
    public void WavReader_RoundTrips_Synthetic_PCM()
    {
        var path = WriteSineWav(Path.Combine(_dir, "sine.wav"), 440, 0.5);
        var sig = WavReader.Read(File.ReadAllBytes(path));
        Assert.Equal(8000, sig.SampleRate);
        Assert.Equal(4000, sig.Samples.Length);       // 0.5 s at 8 kHz
        Assert.InRange(sig.Samples.Max(), 0.4, 0.6);  // amplitude survives
        Assert.Equal(0.5, sig.DurationSeconds, 3);
    }

    [Fact]
    public void WavReader_Rejects_Garbage()
    {
        Assert.Throws<InvalidDataException>(() => WavReader.Read(new byte[] { 1, 2, 3 }));
    }

    // ---- native hearing (no transcription) ----------------------------------

    [Fact]
    public void Mind_Learns_A_Sound_And_Recognizes_It_Natively()
    {
        var beep = WriteSineWav(Path.Combine(_dir, "beep.wav"), 440);
        var static_ = WriteNoiseWav(Path.Combine(_dir, "static.wav"), 7);

        var mind = MindBuilder.Create("Ears")
            .WithMemory().WithReasoning().WithEmotions().Build();
        mind.MediaDirectory = _dir;
        mind.TrainAll(new[]
        {
            "#sound beep.wav = a clear repeating beep tone",
            "#sound static.wav = harsh white noise static",
        });
        Assert.Equal(2, mind.Senses.Count);

        // Hearing the SAME signal again recognizes the taught binding.
        string heard = mind.HearFile(beep);
        Assert.NotNull(heard);
        Assert.Contains("beep", heard!);
        Assert.Contains("knows", heard);

        string heardNoise = mind.HearFile(static_);
        Assert.NotNull(heardNoise);
        Assert.Contains("static", heardNoise!);

        // A DIFFERENT untrained tone stays unfamiliar — no hallucination.
        var chirp = WriteSineWav(Path.Combine(_dir, "chirp.wav"), 2500);
        string heardChirp = mind.HearFile(chirp);
        Assert.NotNull(heardChirp);
        Assert.Contains("unfamiliar", heardChirp!);
    }

    [Fact]
    public void Native_Audio_Never_Produces_A_Transcription()
    {
        var beep = WriteSineWav(Path.Combine(_dir, "beep2.wav"), 600);
        var mind = MindBuilder.Create("Ears2")
            .WithMemory().WithReasoning().WithEmotions().Build();
        mind.MediaDirectory = _dir;
        mind.TrainAll(new[] { "#sound beep2.wav = a soft tone" });

        var backend = new NativeAudioBackend(mind.Senses);
        var features = backend.Analyze(new Cognify.Audio.AudioInput(beep));
        Assert.Null(features.Transcription);       // THE native contract
        Assert.Contains("tone", features.Description);
    }

    // ---- native watching (no frame files) -----------------------------------

    [Fact]
    public void Mind_Learns_A_Video_And_Recognizes_It_Natively()
    {
        var walk = WriteRawVid(Path.Combine(_dir, "walk.rawvid"), 32, 24, 2, movingBar: true);
        var still = WriteRawVid(Path.Combine(_dir, "still.rawvid"), 32, 24, 2, movingBar: false);

        var mind = MindBuilder.Create("Eyes")
            .WithMemory().WithReasoning().WithEmotions().Build();
        mind.MediaDirectory = _dir;
        mind.TrainAll(new[]
        {
            "#video walk.rawvid = a bright bar walking across the frame",
            "#video still.rawvid = a motionless checkerboard wall",
        });
        Assert.Equal(2, mind.Senses.Count);

        string saw = mind.WatchFile(walk);
        Assert.NotNull(saw);
        Assert.Contains("walking", saw!);

        string sawStill = mind.WatchFile(still);
        Assert.NotNull(sawStill);
        Assert.Contains("checkerboard", sawStill!);
    }

    [Fact]
    public void Unfamiliar_Video_Is_Reported_As_Unfamiliar()
    {
        var flicker = WriteRawVid(Path.Combine(_dir, "flicker.rawvid"), 32, 24, 2, movingBar: true);
        var mind = MindBuilder.Create("Eyes2")
            .WithMemory().WithReasoning().WithEmotions().Build();
        mind.MediaDirectory = _dir;
        mind.TrainAll(new[] { "#video other.rawvid = a motionless checkerboard wall" });
        string saw = mind.WatchFile(flicker);
        Assert.NotNull(saw);
        // The moving bar was never trained — the mind must not claim it knows.
        Assert.Contains("unfamiliar", saw!);
    }

    // ---- persistence ----------------------------------------------------------

    [Fact]
    public void Sense_Book_Snapshot_Round_Trips()
    {
        var book = new MediaSenseBook();
        book.Add("sound", "a chime", new double[] { 0.1, 0.9, 0.5, 0.2, 0.3 });
        var lines = book.Snapshot();

        var restored = new MediaSenseBook();
        restored.Restore(lines);
        Assert.Equal(1, restored.Count);
        var hit = restored.Recognize("sound", new double[] { 0.1, 0.9, 0.5, 0.2, 0.31 });
        Assert.NotNull(hit);
        Assert.Equal("a chime", hit!.Value.Caption);
    }
}