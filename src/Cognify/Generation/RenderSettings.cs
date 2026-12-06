namespace Cognify.Generation;

/// <summary>
/// Pixel-level knobs for <see cref="RenderingMediaBackend"/>: output sizes,
/// frame rate and the frame budget. Defaults reproduce the classic look
/// (320x240 stills, 160x120 animation frames); <see cref="FromOptions"/>
/// maps the public <c>GenerationOptions</c> onto these settings.
/// </summary>
public sealed class RenderSettings
{
    /// <summary>Width of generated still images.</summary>
    public int StillWidth { get; set; } = 320;

    /// <summary>Height of generated still images.</summary>
    public int StillHeight { get; set; } = 240;

    /// <summary>Width of animation and video frames.</summary>
    public int AnimationWidth { get; set; } = 160;

    /// <summary>Height of animation and video frames.</summary>
    public int AnimationHeight { get; set; } = 120;

    /// <summary>Frames per second for video; GIF delay is rounded to 1/100 s.</summary>
    public int FramesPerSecond { get; set; } = 10;

    /// <summary>Largest frame count a single video or animation may have.</summary>
    public int MaxVideoFrames { get; set; } = 1440;

    /// <summary>Shortest clip length in seconds.</summary>
    public double MinSeconds { get; set; } = 0.2;

    /// <summary>Longest clip length in seconds.</summary>
    public double MaxSeconds { get; set; } = 60;

    /// <summary>Smallest allowed output dimension.</summary>
    public int MinDimension { get; set; } = 16;

    /// <summary>Largest allowed output dimension (the pixel buffer caps at 8192).</summary>
    public int MaxDimension { get; set; } = 4096;

    /// <summary>Maps public generation options onto render settings (0 means "backend default").</summary>
    public static RenderSettings FromOptions(Cognify.Core.GenerationOptions options)
    {
        if (options is null) throw new ArgumentNullException(nameof(options));
        return new RenderSettings
        {
            StillWidth = options.ImageWidth > 0 ? options.ImageWidth : 320,
            StillHeight = options.ImageHeight > 0 ? options.ImageHeight : 240,
            AnimationWidth = options.AnimationWidth > 0 ? options.AnimationWidth : 160,
            AnimationHeight = options.AnimationHeight > 0 ? options.AnimationHeight : 120,
            FramesPerSecond = Math.Clamp(options.FramesPerSecond, 1, 60),
            MaxVideoFrames = Math.Clamp(options.MaxVideoFrames, 1, 7200),
        };
    }

    /// <summary>Clamps a requested dimension to the allowed range.</summary>
    public int Dimension(int value, int fallback) =>
        Math.Clamp(value > 0 ? value : fallback, MinDimension, MaxDimension);

    /// <summary>Frame count for a clip of the given length at the given rate.</summary>
    public int FrameCount(double seconds, double framesPerSecond)
    {
        double length = Math.Clamp(seconds, MinSeconds, MaxSeconds);
        return Math.Clamp((int)Math.Round(length * framesPerSecond), 1, MaxVideoFrames);
    }

    /// <summary>GIF frame delay (1/100 s) that best approximates the configured frame rate.</summary>
    public int GifDelayCentiseconds() => Math.Clamp((int)Math.Round(100.0 / Math.Clamp(FramesPerSecond, 1, 50)), 2, 65535);
}
