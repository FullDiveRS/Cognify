using Cognify.Imaging;

namespace Cognify.Generation;

/// <summary>
/// Pixel-level statistics for a decoded clip: what a video "contains" in
/// terms a text-only mind can reason about — brightness, dominant colors,
/// how much moves between frames, and whether anything happens at all.
/// </summary>
public sealed class VideoStats
{
    /// <summary>Width of a frame.</summary>
    public int Width { get; init; }

    /// <summary>Height of a frame.</summary>
    public int Height { get; init; }

    /// <summary>Number of frames.</summary>
    public int FrameCount { get; init; }

    /// <summary>Playback rate in frames per second.</summary>
    public double FramesPerSecond { get; init; }

    /// <summary>Duration in seconds.</summary>
    public double DurationSeconds => FramesPerSecond > 0 ? FrameCount / FramesPerSecond : 0;

    /// <summary>Mean luma over all frames, 0..1.</summary>
    public double MeanBrightness { get; init; }

    /// <summary>Share of pixels that change noticeably between consecutive frames (0..1).</summary>
    public double MeanMotion { get; init; }

    /// <summary>Largest share of changing pixels between any two consecutive frames (0..1).</summary>
    public double PeakMotion { get; init; }

    /// <summary>Most common color names, most frequent first.</summary>
    public IReadOnlyList<string> DominantColors { get; init; } = [];

    /// <summary>True when the frames are (nearly) identical — a still image saved as a video.</summary>
    public bool IsStatic => FrameCount < 2 || MeanMotion < 0.001;

    /// <summary>One-line, human-readable summary.</summary>
    public string Describe()
    {
        string motion = FrameCount < 2 ? "a single frame"
            : IsStatic ? "no visible motion"
            : MeanMotion < 0.02 ? "very slight motion"
            : MeanMotion < 0.15 ? "gentle motion"
            : "strong motion";
        string brightness = MeanBrightness < 0.2 ? "dark" : MeanBrightness < 0.55 ? "moderately lit" : "bright";
        string colors = DominantColors.Count > 0 ? $"dominated by {string.Join(" and ", DominantColors.Take(2))}" : "of mixed colors";
        return $"{Width}x{Height}, {FrameCount} frame{(FrameCount == 1 ? "" : "s")} at {FramesPerSecond:0.##} fps " +
               $"({DurationSeconds:0.##} s), {brightness}, {colors}, {motion}";
    }

    /// <summary>Measures the frames of a clip.</summary>
    public static VideoStats Measure(IReadOnlyList<PixelBuffer> frames, double framesPerSecond)
    {
        if (frames is null || frames.Count == 0)
            throw new ArgumentException("need at least one frame", nameof(frames));
        int width = frames[0].Width, height = frames[0].Height;
        var colorCounts = new Dictionary<string, long>();
        double brightnessSum = 0;
        double motionSum = 0, peakMotion = 0;

        for (int f = 0; f < frames.Count; f++)
        {
            var rgb = frames[f].Rgb;
            long frameLuma = 0;
            for (int i = 0; i < rgb.Length; i += 3)
            {
                byte r = rgb[i], g = rgb[i + 1], b = rgb[i + 2];
                frameLuma += (r * 299 + g * 587 + b * 114) / 1000;
                string name = ColorName(r, g, b);
                colorCounts[name] = colorCounts.GetValueOrDefault(name) + 1;
            }
            brightnessSum += frameLuma / (double)(rgb.Length / 3) / 255.0;

            if (f > 0)
            {
                var previous = frames[f - 1].Rgb;
                long changed = 0;
                for (int i = 0; i < rgb.Length; i += 3)
                {
                    int diff = Math.Abs(rgb[i] - previous[i]) + Math.Abs(rgb[i + 1] - previous[i + 1]) + Math.Abs(rgb[i + 2] - previous[i + 2]);
                    if (diff > 48) changed++;
                }
                double share = changed / (double)(rgb.Length / 3);
                motionSum += share;
                peakMotion = Math.Max(peakMotion, share);
            }
        }

        return new VideoStats
        {
            Width = width,
            Height = height,
            FrameCount = frames.Count,
            FramesPerSecond = framesPerSecond,
            MeanBrightness = brightnessSum / frames.Count,
            MeanMotion = frames.Count > 1 ? motionSum / (frames.Count - 1) : 0,
            PeakMotion = peakMotion,
            DominantColors = colorCounts.OrderByDescending(c => c.Value).Take(2).Select(c => c.Key).ToList(),
        };
    }

    /// <summary>Names an RGB color after the nearest basic color term.</summary>
    public static string ColorName(byte r, byte g, byte b)
    {
        int max = Math.Max(r, Math.Max(g, b));
        int min = Math.Min(r, Math.Min(g, b));
        if (max < 48) return "black";
        if (min > 216) return "white";
        if (max - min < 28) return max < 128 ? "gray" : "light gray";
        // Chromatic: decide by the dominant channel and its runner-up.
        if (r >= g && r >= b)
        {
            if (g >= b && r - g < 60 && r - b < 110) return g > 150 ? "yellow" : "brown";
            if (b >= g && r - b < 60) return "pink";
            return "red";
        }
        if (g >= r && g >= b)
            return b > r && g - r < 70 ? "cyan" : "green";
        if (r > g && b - g < 90) return "purple";
        return "blue";
    }
}
