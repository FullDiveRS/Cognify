namespace Cognify.Senses;

/// <summary>
/// Native hearing, step 2 — turns a raw waveform into a compact SIGNATURE
/// the mind can train on and recognize, without any transcription:
///
/// 1. The clip is cut into ~25 ms frames (10 ms hop).
/// 2. Each frame yields: overall loudness (dB RMS), zero-crossing rate and
///    the log energy in 16 mel-spaced frequency bands (each band energy is
///    one Goertzel transform — a single-bin DFT, pure arithmetic).
/// 3. A deterministic k-means pass (fixed seeded init) quantizes the frame
///    features into a 24-word "sound vocabulary" — every frame becomes one
///    sound word.
/// 4. The clip's signature is the normalized histogram of those sound
///    words plus three scalars (mean loudness, loudness variation, mean
///    zero-crossing rate). Two clips that SOUND alike end up with nearby
///    signatures; that is what <see cref="MediaSenseBook"/> matches.
/// </summary>
public static class AudioSignalTokenizer
{
    /// <summary>Sound-vocabulary size (k-means centroids).</summary>
    public const int CodebookSize = 24;
    /// <summary>Feature bands per frame (mel-spaced Goertzel energies).</summary>
    public const int Bands = 16;
    /// <summary>Signature length: codebook histogram + mean spectral shape
    /// (Bands dims, max-normalized non-negative powers) + 3 scalars.</summary>
    public const int SignatureLength = CodebookSize + Bands + 3;

    /// <summary>The tokenized clip.</summary>
    public sealed record ClipSignature(double[] Vector, int FrameCount, double DurationSeconds);

    // The SHARED sound vocabulary: k-means over a fixed, deterministic set
    // of reference frames that spans the feature space (silence, every band
    // alone, broadband noise, loudness variants). Every clip's frames are
    // mapped onto THIS one codebook, so two clips' histograms live in the
    // same space and cosine similarity means "sounds alike". (Fitting a
    // codebook per clip would make cross-clip comparison meaningless.)
    private static readonly Lazy<double[][]> SharedCentroids = new(() =>
    {
        KMeans(ReferenceFrames(), CodebookSize, out var centroids);
        return centroids;
    });

    // Deterministic reference frames covering the feature space.
    // Layout per vector: [dB loudness, 16 band log-energies, zcr].
    private static List<double[]> ReferenceFrames()
    {
        var refs = new List<double[]>();
        double[] Make(double dB, double[] bands, double zcr)
        {
            var v = new double[Bands + 2];
            v[0] = dB;
            bands.CopyTo(v, 1);
            v[Bands + 1] = zcr;
            return v;
        }
        // Silence (loud and quiet variants).
        var silent = Enumerable.Repeat(-12.0, Bands).ToArray();
        refs.Add(Make(-60, silent, 0.0));
        refs.Add(Make(-45, silent, 0.0));
        // One band ringing alone (high and low loudness), zcr tracks pitch.
        for (int b = 0; b < Bands; b++)
        {
            var bands = Enumerable.Repeat(-12.0, Bands).ToArray();
            bands[b] = -2;
            if (b > 0) bands[b - 1] = -6;
            if (b < Bands - 1) bands[b + 1] = -6;
            double zcr = 0.05 + 0.9 * (b + 0.5) / Bands;
            refs.Add(Make(-6, bands, zcr));
            refs.Add(Make(-20, bands, zcr));
        }
        // Broadband noise + a mid-loudness variant.
        var broad = Enumerable.Repeat(-4.0, Bands).ToArray();
        refs.Add(Make(-6, broad, 0.5));
        refs.Add(Make(-18, broad, 0.5));
        return refs;
    }

    // Nearest shared centroid per frame (no fitting — assignment only).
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

    /// <summary>Tokenizes a mono signal into a recognition signature.</summary>
    public static ClipSignature Tokenize(WavReader.MonoSignal signal)
    {
        var frameFeatures = FrameFeatures(signal);
        var assignments = Assign(frameFeatures, SharedCentroids.Value);

        var hist = new double[CodebookSize];
        foreach (var a in assignments) hist[a] += 1;
        double norm = Math.Max(1, assignments.Length);
        for (int i = 0; i < CodebookSize; i++) hist[i] /= norm;

        // Scalars: loudness (0..1, from mean dB), its spread, mean zcr.
        double meanLoud = 0, meanLoud2 = 0, meanZcr = 0;
        int n = Math.Max(1, assignments.Length);
        foreach (var f in frameFeatures)   // one feature vector per frame
        {
            meanLoud += f[0]; meanLoud2 += f[0] * f[0]; meanZcr += f[Bands + 1];
        }
        meanLoud /= n; meanLoud2 /= n; meanZcr /= n;
        double loudVar = Math.Max(0, meanLoud2 - meanLoud * meanLoud);

        // Mean spectral shape: per-band mean POWER, max-normalized to 0..1.
        // These dims carry the actual spectral identity (a tone lights one
        // band, noise lights them all) — the histogram alone cannot tell
        // two single-sound clips apart, and raw dB values (negative) would
        // make every loud clip look alike to cosine.
        var meanPower = new double[Bands];
        foreach (var f in frameFeatures)
            for (int b = 0; b < Bands; b++)
                meanPower[b] += Math.Pow(10, f[1 + b]);
        double maxPower = 1e-12;
        for (int b = 0; b < Bands; b++)
        {
            meanPower[b] /= n;
            if (meanPower[b] > maxPower) maxPower = meanPower[b];
        }

        var vector = new double[SignatureLength];
        hist.CopyTo(vector, 0);
        for (int b = 0; b < Bands; b++)
            vector[CodebookSize + b] = meanPower[b] / maxPower;
        vector[CodebookSize + Bands] = Math.Clamp((meanLoud + 60) / 60, 0, 1);
        vector[CodebookSize + Bands + 1] = Math.Sqrt(loudVar);
        vector[CodebookSize + Bands + 2] = meanZcr;
        return new ClipSignature(vector, assignments.Length, signal.DurationSeconds);
    }

    /// <summary>Per-frame features: [dB loudness, 16 band log-energies, zcr].</summary>
    public static List<double[]> FrameFeatures(WavReader.MonoSignal signal)
    {
        int rate = signal.SampleRate;
        int frameLen = Math.Max(1, rate / 40);            // 25 ms
        int hop = Math.Max(1, rate / 100);                // 10 ms
        var s = signal.Samples;
        var (centers, _, _) = MelBandEdges(rate);
        int stride = Math.Max(1, frameLen / 32);          // Goertzel subsampling

        var features = new List<double[]>();
        if (s.Length < frameLen) return features;
        for (int start = 0; start + frameLen <= s.Length; start += hop)
        {
            double sumSq = 0; int zc = 0;
            for (int i = 0; i < frameLen; i++)
            {
                double v = s[start + i];
                sumSq += v * v;
                if (i > 0 && ((s[start + i - 1] < 0) != (v < 0))) zc++;
            }
            double rms = Math.Sqrt(sumSq / frameLen);

            var vec = new double[Bands + 2];
            vec[0] = 20 * Math.Log10(Math.Max(rms, 1e-6));
            for (int b = 0; b < Bands; b++)
            {
                // One Goertzel transform per band per frame (single-bin DFT,
                // subsampled to ≤ 32 taps for speed).
                double k = 2 * Math.Cos(2 * Math.PI * centers[b] / rate);
                double s1 = 0, s2 = 0;
                for (int j = 0; j < frameLen; j += stride)
                {
                    double s0 = s[start + j] + k * s1 - s2;
                    s2 = s1; s1 = s0;
                }
                vec[1 + b] = Math.Log10(Math.Max(s1 * s1 + s2 * s2 - k * s1 * s2, 1e-12));
            }
            vec[Bands + 1] = zc / (double)frameLen;
            features.Add(vec);
        }
        return features;
    }

    // 16 mel-spaced band centers between minF and maxF (mel scale, pure math).
    private static (double[] Centers, double MinF, double MaxF) MelBandEdges(int rate)
    {
        double minF = 80, maxF = Math.Min(4000, rate / 2.0 - 100);
        if (maxF <= minF) maxF = minF + 100;
        static double HzToMel(double hz) => 2595 * Math.Log10(1 + hz / 700.0);
        static double MelToHz(double m) => 700 * (Math.Pow(10, m / 2595.0) - 1);
        double m0 = HzToMel(minF), m1 = HzToMel(maxF);
        var centers = new double[Bands];
        for (int b = 0; b < Bands; b++)
            centers[b] = MelToHz(m0 + (m1 - m0) * (b + 0.5) / Bands);
        return (centers, minF, maxF);
    }

    // Deterministic k-means: seeded spread init, 12 fixed iterations.
    internal static int[] KMeans(List<double[]> points, int k, out double[][] centroids)
    {
        int dim = points.Count > 0 ? points[0].Length : 0;
        centroids = new double[k][];
        if (points.Count == 0 || dim == 0)
        {
            for (int c = 0; c < k; c++) centroids[c] = new double[Math.Max(1, dim)];
            return [];
        }
        var rng = new Random(20261215);
        // Init: spread centroids over the point list (seeded stride).
        for (int c = 0; c < k; c++)
            centroids[c] = (double[])points[(c * 7919 + 13) % points.Count].Clone();

        var assignment = new int[points.Count];
        for (int iter = 0; iter < 12; iter++)
        {
            // Assign.
            for (int p = 0; p < points.Count; p++)
            {
                int best = 0; double bestD = double.MaxValue;
                for (int c = 0; c < k; c++)
                {
                    double d = 0;
                    for (int i = 0; i < dim; i++)
                    {
                        var diff = points[p][i] - centroids[c][i];
                        d += diff * diff;
                    }
                    if (d < bestD) { bestD = d; best = c; }
                }
                assignment[p] = best;
            }
            // Update.
            var sums = new double[k][];
            var counts = new int[k];
            for (int c = 0; c < k; c++) sums[c] = new double[dim];
            for (int p = 0; p < points.Count; p++)
            {
                int c = assignment[p];
                counts[c]++;
                for (int i = 0; i < dim; i++) sums[c][i] += points[p][i];
            }
            for (int c = 0; c < k; c++)
            {
                if (counts[c] == 0) continue;
                for (int i = 0; i < dim; i++) centroids[c][i] = sums[c][i] / counts[c];
            }
        }
        return assignment;
    }

    /// <summary>Cosine similarity between two signature vectors.</summary>
    public static double Cosine(double[] a, double[] b)
    {
        double dot = 0, na = 0, nb = 0;
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        return na == 0 || nb == 0 ? 0 : dot / Math.Sqrt(na * nb);
    }
}
