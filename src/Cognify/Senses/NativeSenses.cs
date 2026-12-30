namespace Cognify.Senses;

using Cognify.Audio;
using Cognify.Perception;

/// <summary>
/// The NATIVE backends — real signal understanding, replacing the
/// transcription/keyword simulators when installed:
///
/// <list type="bullet">
/// <item><description><see cref="NativeAudioBackend"/> parses the actual
/// waveform (WAV bytes, or any container via the ffmpeg pipe when
/// available), tokenizes it spectrally and DESCRIBES it from the mind's
/// trained <see cref="MediaSenseBook"/> bindings. <see cref="AudioFeatures.Transcription"/>
/// stays null ALWAYS — this backend never converts sound to text; what the
/// mind "hears" is the trained description of the signal itself.</description></item>
/// <item><description><see cref="NativeVisionBackend"/> consumes the pixel
/// stream (the ffmpeg pipe decodes any container; .rawvid always works),
/// tokenizes it temporally and describes it from the trained bindings.
/// No frame is ever written to disk and no image classifier runs.</description></item>
/// </list>
///
/// An unfamiliar signal is reported as such ("an unfamiliar sound/scene")
/// rather than hallucinated — the mind only claims to recognize what it
/// actually trained on.
/// </summary>
public static class NativeSenses
{
    /// <summary>Resolves a media path from an input: explicit metadata wins,
    /// then the content string itself when it names an existing file.</summary>
    internal static string? ResolvePath(string content, IReadOnlyDictionary<string, string>? metadata)
    {
        if (metadata is not null && metadata.TryGetValue("path", out var p) && File.Exists(p))
            return p;
        if (!string.IsNullOrWhiteSpace(content))
        {
            var trimmed = content.Trim().Trim('"');
            if (File.Exists(trimmed)) return trimmed;
        }
        return null;
    }
}

/// <summary>Native ears: waveform in, trained description out — no ASR.</summary>
public sealed class NativeAudioBackend : IAudioBackend
{
    private readonly MediaSenseBook _book;

    /// <summary>Creates the backend over a trained media-sense book.</summary>
    public NativeAudioBackend(MediaSenseBook book) => _book = book;

    /// <inheritdoc />
    public string Name => "native-audio";

    /// <inheritdoc />
    public AudioFeatures Analyze(AudioInput input)
    {
        var path = NativeSenses.ResolvePath(input.Content, input.Metadata);
        WavReader.MonoSignal? signal = null;

        if (path is not null && path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            signal = WavReader.Read(File.ReadAllBytes(path));
        if (signal is null && path is not null)
            signal = FfmpegAudioSource.Decode(path);
        if (signal is null && input.Metadata is not null &&
            input.Metadata.TryGetValue("wavBase64", out var b64))
        {
            try { signal = WavReader.Read(Convert.FromBase64String(b64)); }
            catch (FormatException) { /* bad base64 → fall through */ }
        }

        if (signal is null || signal.Samples.Length == 0)
            return new AudioFeatures
            {
                Description = "an audio clip the mind could not open (no readable waveform)",
                Transcription = null,
                Category = "unknown",
                DurationSeconds = 0,
                Loudness = 0,
            };

        var signature = AudioSignalTokenizer.Tokenize(signal);
        double loudness = signature.Vector[AudioSignalTokenizer.CodebookSize + AudioSignalTokenizer.Bands];
        var recognized = _book.Recognize("sound", signature.Vector);

        return new AudioFeatures
        {
            Description = recognized is null
                ? $"an unfamiliar sound ({signal.DurationSeconds:0.0}s, loudness {loudness:0.00}, {signature.FrameCount} frames)"
                : $"a sound the mind knows: {recognized.Value.Caption} (match {recognized.Value.Score:0.00})",
            Transcription = null,                      // the native contract: NO text conversion
            Category = recognized is null ? "unfamiliar" : "known",
            DurationSeconds = signal.DurationSeconds,
            Loudness = loudness,
            TempoBpm = null,
        };
    }
}

/// <summary>Native eyes: pixel stream in, trained description out — no
/// frame files, no image classifier.</summary>
public sealed class NativeVisionBackend : IVisionBackend
{
    private readonly MediaSenseBook _book;

    /// <summary>Creates the backend over a trained media-sense book.</summary>
    public NativeVisionBackend(MediaSenseBook book) => _book = book;

    /// <inheritdoc />
    public string Name => "native-vision";

    /// <inheritdoc />
    public VisualScene Analyze(VisualInput input)
    {
        var path = NativeSenses.ResolvePath(input.Description, input.Metadata);
        VideoSources.GrayVideo? video = null;

        if (path is not null)
        {
            try { video = VideoSources.Open(path); }
            catch (InvalidDataException) { video = null; }
            catch (FileNotFoundException) { video = null; }
        }

        if (video is null || video.Frames.Length == 0)
            return new VisualScene
            {
                Caption = "a video the mind could not open (no readable frames)",
                SceneType = "unknown",
                Brightness = 0,
            };

        var signature = VisualSignalTokenizer.Tokenize(video);
        var recognized = _book.Recognize("video", signature.Vector);

        return new VisualScene
        {
            Caption = recognized is null
                ? $"an unfamiliar scene ({video.Frames.Length} frames / {video.DurationSeconds:0.0}s, brightness {signature.Vector[VisualSignalTokenizer.CodebookSize + 2]:0.00})"
                : $"a scene the mind knows: {recognized.Value.Caption} (match {recognized.Value.Score:0.00})",
            Objects = Array.Empty<DetectedObject>(),   // no object classifier runs — native tokens only
            Colors = Array.Empty<string>(),
            Brightness = Math.Clamp(signature.Vector[VisualSignalTokenizer.CodebookSize + 2], 0, 1),
            SceneType = recognized is null ? "unfamiliar" : "known",
        };
    }
}
