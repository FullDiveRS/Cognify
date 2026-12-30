namespace Cognify.Senses;

/// <summary>
/// Native watching, step 2 — turns a gray frame stream into a compact
/// SIGNATURE, without cutting the video into frame files:
///
/// 1. Each frame is summarized in-place (8×8 block means, an 8-bin luma
///    histogram) and compared with the previous frame (motion energy).
/// 2. Per-second pooling averages those frame summaries into one vector
///    per second of video.
/// 3. A deterministic k-means pass quantizes the per-second vectors into a
///    16-word "scene vocabulary" — every second becomes one scene word.
/// 4. The clip's signature is the normalized histogram of scene words plus
///    three scalars (mean motion, motion variation, mean brightness).
/// Two videos that LOOK alike (same rhythm of motion, same palette) end up
/// with nearby signatures; that is what <see cref="MediaSenseBook"/> matches.
/// </summary>
public static class VisualSignalTokenizer
{
    /// <summary>Scene-vocabulary size (k-means centroids).</summary>
    public const int CodebookSize = 16;
    /// <summary>Feature blocks per frame (8×8 spatial means).</summary>
    public const int Blocks = 64;
    /// <summary>Signature length: CodebookSize histogram + 3 scalars.</summary>
    public const int SignatureLength = CodebookSize + 3;

    /// <summary>The tokenized clip.</summary>
    public sealed record ClipSignature(double[] Vector, int SecondCount, double DurationSeconds);

    // The SHARED scene vocabulary (same argument as the audio one): k-means
    // over deterministic reference per-second vectors spanning the space —
    // flat brightness levels, checkerboards, moving bars, flicker. Every
    // video's seconds map onto THIS codebook so signatures are comparable.
    private static readonly Lazy<double[][]> SharedCentroids = new(() =>
    {
        AudioSignalTokenizer.KMeans(ReferenceSeconds(), CodebookSize, out var centroids);
        return centroids;
    });

    private static double[] MakeSecond(double[] blocks, double motion, double brightness)
    {
        var v = new double[Blocks + 2];
        blocks.CopyTo(v, 0);
        v[Blocks] = motion;
        v[Blocks + 1] = brightness;
        return v;
    }

    private static List<double[]> ReferenceSeconds()
    {
        var refs = new List<double[]>();
        // Flat brightness levels (no motion).
        foreach (var level in new[] { 0.05, 0.3, 0.6, 0.95 })
        {
            var flat = Enumerable.Repeat(level, Blocks).ToArray();
            refs.Add(MakeSecond(flat, 0.0, level));
        }
        // Checkerboard phases (static, high internal contrast).
        for (int phase = 0; phase < 2; phase++)
        {
            var checker = new double[Blocks];
            for (int by = 0; by < 8; by++)
                for (int bx = 0; bx < 8; bx++)
                    checker[by * 8 + bx] = ((bx + by + phase) % 2 == 0) ? 0.85 : 0.15;
            refs.Add(MakeSecond(checker, 0.0, checker.Average()));
        }
        // Moving bars at several positions (moderate motion, local bright).
        for (int pos = 0; pos < 4; pos++)
        {
            var frame = new double[Blocks];
            for (int by = 0; by < 8; by++)
                for (int bx = pos; bx < pos + 2; bx++)
                    frame[by * 8 + Math.Min(bx, 7)] = 0.95;
            refs.Add(MakeSecond(frame, 0.12 + 0.08 * pos, 0.1));
        }
        // Flicker + gradient sweep.
        refs.Add(MakeSecond(Enumerable.Repeat(0.5, Blocks).ToArray(), 0.25, 0.5));
        refs.Add(MakeSecond(Enumerable.Repeat(0.35, Blocks).ToArray(), 0.05, 0.35));
        var grad = new double[Blocks];
        for (int by = 0; by < 8; by++)
            for (int bx = 0; bx < 8; bx++)
                grad[by * 8 + bx] = (bx + 1) / 8.0;
        refs.Add(MakeSecond(grad, 0.0, grad.Average()));
        return refs;
    }

    // Nearest shared centroid per second (no fitting — assignment only).
    private static int[] Assign(List<double[]> points, double[][] centroids)
    {
        var assignment = new int[points.Count];
        for (int p = 0; p < points.Count; p++)
        {
            int best = 0; double bestD = double.MaxValue;
            for (int c = 0; c < centroids.Length; c++)
            {
                double d = 0;
                for (int i = 0; i < points[p].Length; i++)
                {
                    var diff = points[p][i] - centroids[c][i];
                    d += diff * diff;
                }
                if (d < bestD) { bestD = d; best = c; }
            }
            assignment[p] = best;
        }
        return assignment;
    }

    /// <summary>Tokenizes a decoded gray video into a recognition signature.</summary>
    public static ClipSignature Tokenize(VideoSources.GrayVideo video)
    {
        var secondVectors = PerSecondVectors(video);
        var assignments = Assign(secondVectors, SharedCentroids.Value);

        var hist = new double[CodebookSize];
        foreach (var a in assignments) hist[a] += 1;
        double norm = Math.Max(1, assignments.Length);
        for (int i = 0; i < CodebookSize; i++) hist[i] /= norm;

        double meanMotion = 0, meanMotion2 = 0, meanBright = 0;
        int n = Math.Max(1, secondVectors.Count);
        foreach (var v in secondVectors)
        {
            meanMotion += v[Blocks]; meanMotion2 += v[Blocks] * v[Blocks];
            meanBright += v[Blocks + 1];
        }
        meanMotion /= n; meanMotion2 /= n; meanBright /= n;
        double motionVar = Math.Max(0, meanMotion2 - meanMotion * meanMotion);

        var vector = new double[SignatureLength];
        hist.CopyTo(vector, 0);
        vector[CodebookSize] = meanMotion;
        vector[CodebookSize + 1] = Math.Sqrt(motionVar);
        vector[CodebookSize + 2] = meanBright;
        return new ClipSignature(vector, assignments.Length, video.DurationSeconds);
    }

    /// <summary>Per-second pooled vectors: [64 block means, motion, brightness].</summary>
    public static List<double[]> PerSecondVectors(VideoSources.GrayVideo video)
    {
        var frameVectors = FrameVectors(video);
        var seconds = new List<double[]>();
        int fps = Math.Max(1, (int)Math.Round(video.Fps));
        for (int start = 0; start < frameVectors.Count; start += fps)
        {
            int end = Math.Min(frameVectors.Count, start + fps);
            var acc = new double[Blocks + 2];
            for (int f = start; f < end; f++)
                for (int i = 0; i < acc.Length; i++)
                    acc[i] += frameVectors[f][i];
            for (int i = 0; i < acc.Length; i++) acc[i] /= end - start;
            seconds.Add(acc);
        }
        return seconds;
    }

    /// <summary>Per-frame summaries: [64 block means, motion, brightness].</summary>
    public static List<double[]> FrameVectors(VideoSources.GrayVideo video)
    {
        int w = video.Width, h = video.Height;
        var vectors = new List<double[]>(video.Frames.Length);
        double[] prevBlocks = null!;
        foreach (var frame in video.Frames)
        {
            var blocks = new double[Blocks];
            for (int by = 0; by < 8; by++)
            {
                for (int bx = 0; bx < 8; bx++)
                {
                    int x0 = bx * w / 8, x1 = (bx + 1) * w / 8;
                    int y0 = by * h / 8, y1 = (by + 1) * h / 8;
                    double acc = 0; int count = 0;
                    for (int y = y0; y < Math.Max(y1, y0 + 1); y++)
                        for (int x = x0; x < Math.Max(x1, x0 + 1); x++)
                        { acc += frame[y * w + x]; count++; }
                    blocks[by * 8 + bx] = count > 0 ? acc / count / 255.0 : 0;
                }
            }

            double brightness = 0;
            for (int i = 0; i < Blocks; i++) brightness += blocks[i];
            brightness /= Blocks;

            double motion = 0;
            if (prevBlocks is not null)
            {
                double m = 0;
                for (int i = 0; i < Blocks; i++) m += Math.Abs(blocks[i] - prevBlocks[i]);
                motion = m / Blocks;
            }

            var vec = new double[Blocks + 2];
            blocks.CopyTo(vec, 0);
            vec[Blocks] = motion;
            vec[Blocks + 1] = brightness;
            vectors.Add(vec);
            prevBlocks = blocks;
        }
        return vectors;
    }
}
