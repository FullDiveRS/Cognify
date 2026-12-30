// FEATURES4 core families (100 addons): vision, audio, embeddings,
// multilingual, tools, generation, data_analytics, music, security,
// translation. Deterministic, offline. Each method takes the sample
// args and returns an honest dictionary.
using System.Text.RegularExpressions;

namespace Cognify.Addons4;

public static partial class Addons
{
    private static readonly string[] Cues =
        { "area", "perimeter", "circumference", "circle", "triangle", "hypotenuse",
          "angle", "distance between", "volume", "sphere", "cylinder", "polygon" };

    // ---------------------------------------------------------------- vision
    public static Dictionary<string, object> SalienceMap(object[] a)
    {
        var tiles = A.Rows(a[0]).OrderByDescending(t => Convert.ToDouble(t.GetValueOrDefault("attention", 0.0))).ToList();
        var top = tiles.Take(3).Select((t, i) => new Dictionary<string, object>
        {
            ["tile"] = t.TryGetValue("id", out var id) ? id : i,
            ["attention"] = A.R(Convert.ToDouble(t.GetValueOrDefault("attention", 0.0))),
        }).ToList();
        return new() { ["top3"] = top, ["total_tiles"] = tiles.Count };
    }

    public static Dictionary<string, object> GazePrior(object[] a)
    {
        var regions = A.Ss(a[0]);
        var order = new Dictionary<string, int> { ["faces"] = 0, ["motion"] = 1, ["text"] = 2 };
        var first = regions.Where(r => order.ContainsKey(r)).OrderBy(r => order[r]).ToList();
        return new() { ["reading_order"] = first.Concat(regions.Where(r => !order.ContainsKey(r))).ToList(),
            ["prior"] = "faces > motion > text" };
    }

    public static Dictionary<string, object> TileRouter(object[] a)
    {
        int width = A.I(a[0]), height = A.I(a[1]), tile = 512;
        int cols = (int)Math.Ceiling(width / (double)tile), rows = (int)Math.Ceiling(height / (double)tile);
        return new() { ["cols"] = cols, ["rows"] = rows, ["tiles"] = cols * rows,
            ["tile_px"] = tile, ["stitch"] = "top-left to bottom-right, row-major",
            ["needs_routing"] = width > tile || height > tile };
    }

    public static Dictionary<string, object> PatchMemory(object[] a)
    {
        PatchMemoryState.Remember(A.S(a[0]), new List<double> { 1.0, 0.5, 0.25 });
        return PatchMemoryState.Lookup(new List<double> { 1.0, 0.6, 0.3 });
    }

    public static Dictionary<string, object> OcrVerify(object[] a)
    {
        var chars = A.Rows(a[0]);
        var flagged = chars.Select((c, i) => (c, i))
            .Where(t => Convert.ToDouble(t.c["confidence"]) < 0.8)
            .Select(t => (Dictionary<string, object>)new Dictionary<string, object>
            {
                ["char"] = A.S(t.c["char"]), ["confidence"] = A.R(Convert.ToDouble(t.c["confidence"])),
                ["index"] = t.i,
            }).ToList();
        return new() { ["text"] = string.Join("", chars.Select(c => A.S(c["char"]))),
            ["flagged_glyphs"] = flagged,
            ["note"] = $"{flagged.Count} low-confidence glyph(s) below 0.8" };
    }

    private static readonly (int Limit, string Name)[] HueNames =
    { (15, "red"), (45, "orange"), (70, "gold"), (160, "green"),
      (200, "teal"), (260, "blue"), (320, "violet"), (360, "red") };

    private static string HueName(double h)
    {
        foreach (var (limit, name) in HueNames) if (h <= limit) return name;
        return "red";
    }

    public static Dictionary<string, object> PaletteExtract(object[] a)
    {
        var pixels = A.Ss(a[0]);
        var centers = new List<(int R, int G, int B)>();
        foreach (var hex in pixels)
        {
            var (r, g, b) = HexRgb(hex);
            if (centers.All(c => Math.Abs(c.R - r) + Math.Abs(c.G - g) + Math.Abs(c.B - b) > 60))
                centers.Add((r, g, b));
            if (centers.Count >= 5) break;
        }
        var palette = centers.Select(c =>
        {
            int mx = Math.Max(c.R, Math.Max(c.G, c.B)), mn = Math.Min(c.R, Math.Min(c.G, c.B));
            double h = mx == mn ? 0 :
                mx == c.R ? 60 * (((c.G - c.B) / (double)(mx - mn) + 6) % 6) :
                mx == c.G ? 60 * ((c.B - c.R) / (double)(mx - mn) + 2) :
                            60 * ((c.R - c.G) / (double)(mx - mn) + 4);
            double sat = mx == 0 ? 0 : (mx - mn) / (double)mx;
            var tone = mx > 200 ? "pale " : mx < 90 ? "deep " : "";
            var muted = sat < 0.3 ? " muted" : "";
            return (Dictionary<string, object>)new Dictionary<string, object>
            {
                ["hex"] = RgbHex(c.R, c.G, c.B),
                ["name"] = $"{tone}{HueName(h)}{muted}".Trim(),
            };
        }).ToList();
        return new() { ["palette"] = palette, ["count"] = palette.Count };
    }

    public static Dictionary<string, object> DepthHint(object[] a)
    {
        var bands = new Dictionary<string, List<string>>
        { ["near"] = new(), ["mid"] = new(), ["far"] = new() };
        foreach (var o in A.Rows(a[0]))
        {
            double d = Convert.ToDouble(o.GetValueOrDefault("depth", 5.0));
            var band = d < 3 ? "near" : d < 8 ? "mid" : "far";
            bands[band].Add(A.S(o.GetValueOrDefault("name", "?")));
        }
        string sent(string k) => bands[k].Count > 0 ? string.Join(", ", bands[k]) : "—";
        return new() { ["layout"] = bands,
            ["sentence"] = $"near: {sent("near")}; mid: {sent("mid")}; far: {sent("far")}" };
    }

    public static Dictionary<string, object> MotionVectors(object[] a)
    {
        var vectors = A.Rows(a[0]).Select(r => (Convert.ToDouble(r["x"]), Convert.ToDouble(r["y"]))).ToList();
        if (vectors.Count == 0) return new() { ["dominant"] = null, ["note"] = "no motion" };
        double dx = vectors.Average(v => v.Item1), dy = vectors.Average(v => v.Item2);
        double ang = (Math.Atan2(dy, dx) * 180 / Math.PI + 360) % 360;
        string[] compass = { "east", "south-east", "south", "south-west", "west", "north-west", "north", "north-east" };
        return new() { ["dominant_direction"] = compass[(int)((ang + 22.5) % 360 / 45)],
            ["angle_deg"] = A.R(ang), ["mean_speed_px_per_frame"] = A.R(Math.Sqrt(dx * dx + dy * dy)) };
    }

    public static Dictionary<string, object> FrameDiff(object[] a)
    {
        var objA = A.Ss(a[0]); var objB = A.Ss(a[1]);
        static Dictionary<string, (double X, double Y)> AsPos(object? o)
        {
            var result = new Dictionary<string, (double X, double Y)>();
            if (o is Dictionary<string, object> table)
                foreach (var (name, pt) in table)
                {
                    var row = A.Dict(pt);
                    result[name] = (Convert.ToDouble(row.GetValueOrDefault("x", 0.0)),
                                    Convert.ToDouble(row.GetValueOrDefault("y", 0.0)));
                }
            return result;
        }
        var posA = AsPos(a.Length > 2 ? a[2] : null);
        var posB = AsPos(a.Length > 3 ? a[3] : null);
        var added = objB.Where(o => !objA.Contains(o)).ToList();
        var removed = objA.Where(o => !objB.Contains(o)).ToList();
        var moved = objA.Where(objB.Contains).Where(o =>
            posA.TryGetValue(o, out var pa) && posB.TryGetValue(o, out var pb) &&
            Math.Sqrt(Math.Pow(pb.Item1 - pa.Item1, 2) + Math.Pow(pb.Item2 - pa.Item2, 2)) > 0.05).ToList();
        return new() { ["added"] = added, ["removed"] = removed, ["moved"] = moved };
    }

    public static Dictionary<string, object> CaptionAnchor(object[] a)
    {
        var id = A.S(a[0]);
        CaptionState.Pin(id, "a mountain ridge at dusk");
        return CaptionState.Reuse(id);
    }


    // ----------------------------------------------------------------- audio
    public static Dictionary<string, object> VadGate(object[] a)
    {
        var rms = A.Ds(a[0]);
        var active = rms.Select((r, i) => (r, i)).Where(t => t.r >= 0.02).Select(t => t.i).ToList();
        return new() { ["active_frames"] = active, ["kept"] = active.Count,
            ["dropped"] = rms.Count - active.Count,
            ["saving_pct"] = A.R(100 * (1 - active.Count / (double)Math.Max(1, rms.Count)), 1) };
    }

    public static Dictionary<string, object> DenoiseLadder(object[] a)
    {
        var conf = A.DictD(a[0]);
        var best = conf.MaxBy(kv => kv.Value);
        return new() { ["chosen_level"] = best.Key, ["confidence"] = A.R(best.Value),
            ["levels_tried"] = conf.Keys.OrderBy(k => k).ToList() };
    }

    public static Dictionary<string, object> SpeakerTurn(object[] a)
    {
        var times = A.Ds(a[0]);
        var turns = new List<Dictionary<string, object>>();
        string label = "A";
        double segStart = times.FirstOrDefault(), prev = -1;
        foreach (var t in times)
        {
            if (prev >= 0 && t - prev > 1.5)
            {
                turns.Add(new() { ["speaker"] = label, ["start"] = A.R(segStart, 2), ["end"] = A.R(prev, 2) });
                label = label == "A" ? "B" : "A";
                segStart = t;
            }
            prev = t;
        }
        if (prev >= 0)
            turns.Add(new() { ["speaker"] = label, ["start"] = A.R(segStart, 2), ["end"] = A.R(prev, 2) });
        return new() { ["turns"] = turns };
    }

    public static Dictionary<string, object> PitchTrack(object[] a)
    {
        var hz = A.Ds(a[0]);
        if (hz.Count < 2) return new() { ["intonation"] = "unknown" };
        double delta = hz[^1] - hz[0];
        double span = hz.Max() - hz.Min();
        if (span == 0) span = 1;
        string tone = delta > 0.06 * span + 20 ? "rising (question)" :
            delta < -0.06 * span - 20 ? "falling (statement)" : "flat";
        return new() { ["intonation"] = tone, ["start_hz"] = A.R(hz[0], 1),
            ["end_hz"] = A.R(hz[^1], 1), ["range_hz"] = A.R(span, 1) };
    }

    public static Dictionary<string, object> OnsetDetect(object[] a)
    {
        var energy = A.Ds(a[0]);
        double mean = energy.DefaultIfEmpty(0).Average();
        var onsets = new List<int>();
        for (int i = 0; i < energy.Count; i++)
            if (energy[i] > mean * 1.6 && (i == 0 || energy[i - 1] <= mean * 1.6))
                onsets.Add(i);
        double? tempo = null;
        if (onsets.Count >= 3)
        {
            var gaps = onsets.Skip(1).Zip(onsets, (b, f) => b - f).ToList();
            double beat = gaps.Average();
            tempo = beat > 0 ? A.R(60.0 / beat, 1) : null;
        }
        return new() { ["onsets"] = onsets, ["tempo_bpm"] = tempo,
            ["regular"] = onsets.Count >= 3 && tempo is not null };
    }

    private static readonly Dictionary<string, List<double>> HumLibrary = new()
    {
        ["twinkle"] = new() { 262, 262, 392, 392, 440, 440, 392 },
        ["ode-to-joy"] = new() { 330, 330, 349, 392, 392, 349, 330, 294 },
        ["happy-birthday"] = new() { 262, 262, 294, 262, 349, 330 },
    };

    public static Dictionary<string, object> HumId(object[] a)
    {
        var hummed = A.Ds(a[0]);
        string? best = null; double bestScore = 0;
        foreach (var (song, seq) in HumLibrary)
        {
            int n = Math.Min(seq.Count, hummed.Count);
            if (n == 0) continue;
            int up = 0;
            for (int i = 0; i + 1 < n; i++)
                if ((seq[i + 1] - seq[i]) * (hummed[i + 1] - hummed[i]) > 0) up++;
            double score = up / (double)Math.Max(1, n - 1);
            if (score > bestScore) { best = song; bestScore = score; }
        }
        return new() { ["guess"] = best, ["confidence"] = A.R(bestScore, 2),
            ["library"] = HumLibrary.Keys.OrderBy(k => k).ToList() };
    }

    public static Dictionary<string, object> RoomImpulse(object[] a)
    {
        double tail = A.D(a[0]);
        var (verdict, warn) = tail < 300 ? ("small room", false) :
            tail < 800 ? ("medium room", false) : ("large hall", true);
        return new() { ["reverb_tail_ms"] = tail, ["room"] = verdict,
            ["asr_warning"] = warn ? "expect lower ASR accuracy in large halls — speak closer to the mic" : null };
    }

    public static Dictionary<string, object> LoudnessMatch(object[] a)
    {
        var samples = A.Ds(a[0]);
        double rms = Math.Sqrt(samples.Sum(s => s * s) / Math.Max(1, samples.Count));
        double gain = rms > 0 ? 0.1 / rms : 1.0;
        return new() { ["original_rms"] = A.R(rms), ["gain"] = A.R(gain, 3),
            ["normalized_rms"] = A.R(rms * gain),
            ["note"] = "analysis on normalized audio; volume no longer biases confidence" };
    }

    public static Dictionary<string, object> TranscriptAlign(object[] a)
    {
        var words = A.Ss(a[0]); var times = A.Ds(a[1]);
        var aligned = words.Zip(times, (w, t) => (Dictionary<string, object>)new Dictionary<string, object>
        {
            ["word"] = w, ["t"] = A.R(t, 2),
            ["at"] = $"{(int)(t / 60):00}:{(int)(t % 60):00}",
        }).ToList();
        return new() { ["aligned"] = aligned };
    }

    public static Dictionary<string, object> SilenceSummarizer(object[] a)
    {
        var gaps = A.Ds(a[0]); double span = A.D(a[1]);
        double total = gaps.Sum();
        return new() { ["silence_ratio"] = A.R(total / Math.Max(0.001, span), 2),
            ["long_gaps_over_10s"] = gaps.Count(g => g > 10),
            ["longest_gap_s"] = A.R(gaps.DefaultIfEmpty(0).Max(), 1) };
    }

    // ------------------------------------------------------------ embeddings
    public static Dictionary<string, object> CentroidCache(object[] a)
    {
        var fit = CentroidState.Fit(A.Ss(a[0]), A.Vectors(a[1]));
        var hit = CentroidState.Classify(new List<double> { 1.0, 0.05 });
        return new() { ["fit"] = fit, ["classify"] = hit };
    }

    public static Dictionary<string, object> AnnHint(object[] a)
    {
        var query = A.Ds(a[0]); var pool = A.Vectors(a[1]);
        if (pool.Count == 0) return new() { ["nearest"] = null, ["caveat"] = "empty pool" };
        int dim = query.Count;
        var means = Enumerable.Range(0, dim).Select(i => pool.Average(v => v[i])).ToList();
        double width = Math.Max(1, pool.SelectMany(v => v.Select((x, i) => Math.Abs(x - means[i]))).Max()) / 4;
        bool Buck(List<double> v) => Enumerable.Range(0, dim)
            .All(i => Math.Floor((v[i] - means[i]) / width) == Math.Floor((query[i] - means[i]) / width));
        var cand = pool.Where(Buck).ToList();
        if (cand.Count == 0) cand = pool;
        int bestIdx = 0; double bestSim = -2;
        for (int i = 0; i < cand.Count; i++)
        {
            double num = query.Zip(cand[i], (x, y) => x * y).Sum();
            double den = Math.Sqrt(query.Sum(x => x * x)) * Math.Sqrt(cand[i].Sum(y => y * y));
            if (num / (den == 0 ? 1 : den) > bestSim) { bestIdx = i; bestSim = num / (den == 0 ? 1 : den); }
        }
        return new() { ["nearest_index"] = pool.IndexOf(cand[bestIdx]),
            ["cosine"] = A.R(bestSim), ["approx"] = true,
            ["caveat"] = "ANN shortcut — recall not guaranteed, exact scan skipped" };
    }

    public static Dictionary<string, object> HardNegativeMiner(object[] a)
    {
        var labels = A.Ss(a[0]); var vectors = A.Vectors(a[1]);
        var pairs = new List<(double Sim, int I, int J)>();
        for (int i = 0; i < vectors.Count; i++)
            for (int j = i + 1; j < vectors.Count; j++)
                if (labels[i] != labels[j])
                {
                    double num = vectors[i].Zip(vectors[j], (x, y) => x * y).Sum();
                    double den = Math.Sqrt(vectors[i].Sum(x => x * x)) * Math.Sqrt(vectors[j].Sum(y => y * y));
                    pairs.Add((num / (den == 0 ? 1 : den), i, j));
                }
        var outp = pairs.OrderByDescending(p => p.Sim).Take(1)
            .Select(p => (Dictionary<string, object>)new Dictionary<string, object>
            { ["cosine"] = A.R(p.Sim), ["pair"] = $"{labels[p.I]}/{labels[p.J]}" }).ToList();
        return new() { ["hard_negatives"] = outp,
            ["note"] = "these look similar but differ in label — train on them" };
    }

    public static Dictionary<string, object> EmbedDrift(object[] a)
    {
        var mean = A.Ds(a[0]); var newVectors = A.Vectors(a[1]);
        var sims = newVectors.Select(v =>
        {
            double num = mean.Zip(v, (x, y) => x * y).Sum();
            double den = Math.Sqrt(mean.Sum(x => x * x)) * Math.Sqrt(v.Sum(y => y * y));
            return num / (den == 0 ? 1 : den);
        }).ToList();
        double meanSim = sims.DefaultIfEmpty(0).Average();
        bool drifted = meanSim < 0.6;
        return new() { ["mean_cosine_to_index"] = A.R(meanSim), ["drifted"] = drifted,
            ["warning"] = drifted ? "new content drifts from the indexed distribution — retrieval quality may fall; consider re-indexing" : null };
    }

    public static Dictionary<string, object> ClusterNamer(object[] a)
    {
        var stops = new HashSet<string> { "the", "a", "an", "of", "and", "to", "in", "for", "on", "with" };
        var counts = new Dictionary<string, int>();
        foreach (var m in A.Ss(a[0]))
            foreach (var tok in Regex.Matches(m.ToLowerInvariant(), "[a-z]{3,}").Select(mt => mt.Value))
                if (!stops.Contains(tok))
                    counts[tok] = counts.GetValueOrDefault(tok) + 1;
        var top = counts.OrderByDescending(kv => kv.Value).Take(2).Select(kv => kv.Key).ToList();
        return new() { ["cluster_name"] = top.Count > 0 ? string.Join(" / ", top) : "misc",
            ["dominant_tokens"] = top };
    }

    public static Dictionary<string, object> DimReductor(object[] a)
    {
        var vectors = A.Vectors(a[0]);
        int dim = vectors[0].Count;
        var variances = Enumerable.Range(0, dim).Select(i =>
        {
            var col = vectors.Select(v => v[i]).ToList();
            double m = col.Average();
            return (V: col.Sum(x => (x - m) * (x - m)) / col.Count, I: i);
        }).OrderByDescending(t => t.V).ToList();
        int ax1 = variances[0].I, ax2 = variances[1].I;
        var pts = vectors.Select(v => (Dictionary<string, object>)new Dictionary<string, object>
        { ["x"] = A.R(v[ax1]), ["y"] = A.R(v[ax2]) }).ToList();
        double meanX = pts.Average(p => Convert.ToDouble(p["x"]));
        double maxDev = pts.Max(p => Math.Abs(Convert.ToDouble(p["x"]) - meanX));
        if (maxDev == 0) maxDev = 1;
        var outliers = pts.Select((p, i) => (p, i))
            .Where(t => Math.Abs(Convert.ToDouble(t.p["x"]) - meanX) > 2 * maxDev)
            .Select(t => t.i).ToList();
        return new() { ["points"] = pts, ["axes"] = new List<int> { ax1, ax2 },
            ["axis_labels"] = new List<string> { $"component {ax1}", $"component {ax2}" },
            ["outlier_ring"] = outliers };
    }

    public static Dictionary<string, object> SimThresholdTuner(object[] a) =>
        ThresholdState.Feedback(A.D(a[0]), A.B(a[1]));

    public static Dictionary<string, object> CrossModalBridge(object[] a)
    {
        var text = A.Ds(a[0]); var image = A.Ds(a[1]);
        double tn = Math.Sqrt(text.Sum(x => x * x)), inet = Math.Sqrt(image.Sum(y => y * y));
        if (tn == 0) tn = 1; if (inet == 0) inet = 1;
        var aligned = text.Select(x => x / tn).ToList();
        var alignedImg = image.Select(y => y / inet).ToList();
        double cos = 0;
        int n = Math.Min(aligned.Count, alignedImg.Count);
        for (int i = 0; i < n; i++) cos += aligned[i] * alignedImg[i];
        double scale = image.Count / (double)Math.Max(1, text.Count);
        return new() { ["normalized_cosine"] = A.R(cos),
            ["dim_scale_note"] = $"text dim {text.Count} vs image dim {image.Count}; scale factor {scale:0.###}",
            ["usable"] = true };
    }

    public static Dictionary<string, object> DedupFinder(object[] a)
    {
        var docs = A.Ss(a[0]); var vectors = A.Vectors(a[1]);
        var dupes = new List<Dictionary<string, object>>();
        for (int i = 0; i < vectors.Count; i++)
            for (int j = i + 1; j < vectors.Count; j++)
            {
                double num = vectors[i].Zip(vectors[j], (x, y) => x * y).Sum();
                double den = Math.Sqrt(vectors[i].Sum(x => x * x)) * Math.Sqrt(vectors[j].Sum(y => y * y));
                double sim = num / (den == 0 ? 1 : den);
                if (sim >= 0.98)
                    dupes.Add(new() { ["docs"] = $"{docs[i]}/{docs[j]}", ["cosine"] = A.R(sim) });
            }
        return new() { ["duplicates"] = dupes,
            ["action"] = dupes.Count > 0 ? $"merge {dupes.Count} pair(s) in the index" : "none" };
    }

    public static Dictionary<string, object> QueryExpander(object[] a)
    {
        var query = A.Ds(a[0]); var pool = A.Vectors(a[1]);
        var sims = pool.Select((v, i) =>
        {
            double num = query.Zip(v, (x, y) => x * y).Sum();
            double den = Math.Sqrt(query.Sum(x => x * x)) * Math.Sqrt(v.Sum(y => y * y));
            return (Sim: num / (den == 0 ? 1 : den), I: i);
        }).OrderByDescending(t => t.Sim).Take(2).Select(t => t.I).ToList();
        var expanded = query.Select((q, j) =>
            q + pool.Where((_, i) => sims.Contains(i)).Sum(v => v[j]) * 0.3).ToList();
        return new() { ["expanded_from_indices"] = sims, ["expanded"] = expanded,
            ["note"] = $"query expanded with {sims.Count} neighbor(s) at weight 0.3" };
    }

    public static (int R, int G, int B) HexRgb(string hex)
    {
        hex = hex.TrimStart('#');
        return (Convert.ToInt32(hex[0..2], 16), Convert.ToInt32(hex[2..4], 16), Convert.ToInt32(hex[4..6], 16));
    }

    public static string RgbHex(int r, int g, int b) =>
        $"#{Math.Clamp(r, 0, 255):x2}{Math.Clamp(g, 0, 255):x2}{Math.Clamp(b, 0, 255):x2}";
}
