// FEATURES4 catalog: shared state for the stateful addons (round 28).
// Mirrors the python cognify/addons4 classes 1:1.
using System.Text.RegularExpressions;

namespace Cognify.Addons4;

/// <summary>Cast helpers for addon inputs coming from the sample table.</summary>
public static class A
{
    public static string S(object? o) => o?.ToString() ?? "";
    public static int I(object? o) => Convert.ToInt32(o);
    public static double D(object? o) => Convert.ToDouble(o);
    public static bool B(object? o) => Convert.ToBoolean(o);

    public static List<string> Ss(object? o) =>
        ((System.Collections.IEnumerable)o!).Cast<object?>().Select(x => x?.ToString() ?? "").ToList();

    public static List<double> Ds(object? o) =>
        ((System.Collections.IEnumerable)o!).Cast<object?>().Select(x => Convert.ToDouble(x)).ToList();

    public static List<int> Is(object? o) =>
        ((System.Collections.IEnumerable)o!).Cast<object?>().Select(x => Convert.ToInt32(x)).ToList();

    public static List<List<double>> Vectors(object? o) =>
        ((System.Collections.IEnumerable)o!).Cast<object?>().Select(v => Ds(v)).ToList();

    public static List<Dictionary<string, object>> Rows(object? o) =>
        ((System.Collections.IEnumerable)o!).Cast<object?>().Select(v => (Dictionary<string, object>)v!).ToList();

    public static Dictionary<string, object> Dict(object? o) =>
        (Dictionary<string, object>)o!;

    public static Dictionary<string, Dictionary<string, object>> DictDict(object? o) =>
        ((IEnumerable<KeyValuePair<string, object>>)o!).ToDictionary(
            kv => kv.Key, kv => (Dictionary<string, object>)kv.Value!);

    public static Dictionary<string, double> DictD(object? o) =>
        ((IEnumerable<KeyValuePair<string, object>>)o!).ToDictionary(
            kv => kv.Key, kv => Convert.ToDouble(kv.Value));

    public static double R(double x, int n = 4) => Math.Round(x, n);
}

// ---------------------------------------------------------------------------
// Stateful addon state (one class per stateful addon family)
// ---------------------------------------------------------------------------
public static class PatchMemoryState
{
    private static readonly Dictionary<string, List<double>> Store = new();
    public static Dictionary<string, object> Remember(string imageId, List<double> patches)
    {
        var key = Convert.ToHexString(
            System.Security.Cryptography.SHA1.HashData(
                System.Text.Encoding.UTF8.GetBytes(imageId)))[..12];
        Store[key] = patches;
        return new() { ["image_id"] = imageId, ["key"] = key, ["patches"] = patches.Count };
    }
    public static Dictionary<string, object> Lookup(List<double> patches)
    {
        string? best = null; double bestSim = -1;
        foreach (var (key, old) in Store)
        {
            int n = Math.Max(1, Math.Min(old.Count, patches.Count));
            double sim = 0;
            for (int i = 0; i < n; i++) sim += old[i] * patches[i];
            sim /= n;
            if (sim > bestSim) { best = key; bestSim = sim; }
        }
        bool seen = bestSim > 0.7;
        return new() { ["seen_before"] = seen, ["key"] = best,
            ["similarity"] = A.R(bestSim), ["where"] = seen ? best : null };
    }
}

public static class CaptionState
{
    private static readonly Dictionary<string, string> Anchors = new();
    public static Dictionary<string, object> Pin(string id, string caption)
    {
        Anchors[id] = caption;
        return new() { ["image_id"] = id, ["pinned"] = caption };
    }
    public static Dictionary<string, object> Reuse(string id) => Anchors.TryGetValue(id, out var cap)
        ? new() { ["image_id"] = id, ["caption"] = cap, ["re_used"] = true,
                  ["note"] = "reusing pinned caption, no re-read" }
        : new() { ["image_id"] = id, ["caption"] = null, ["re_used"] = false, ["note"] = "no anchor" };
}

public static class CentroidState
{
    private static readonly Dictionary<string, List<double>> Centroids = new();
    public static Dictionary<string, object> Fit(List<string> labels, List<List<double>> vectors)
    {
        var agg = new Dictionary<string, List<List<double>>>();
        for (int i = 0; i < labels.Count && i < vectors.Count; i++)
        {
            if (!agg.TryGetValue(labels[i], out var list)) agg[labels[i]] = list = new();
            list.Add(vectors[i]);
        }
        foreach (var (lab, vecs) in agg)
        {
            int dim = vecs[0].Count;
            Centroids[lab] = Enumerable.Range(0, dim)
                .Select(i => vecs.Select(v => v[i]).Average()).ToList();
        }
        return new() { ["classes"] = Centroids.Keys.OrderBy(k => k).ToList() };
    }
    public static Dictionary<string, object> Classify(List<double> vector)
    {
        string? best = null; double bestSim = -2;
        foreach (var (lab, cen) in Centroids)
        {
            double num = vector.Zip(cen, (a, b) => a * b).Sum();
            double den = Math.Sqrt(vector.Sum(a => a * a)) * Math.Sqrt(cen.Sum(b => b * b));
            double sim = num / (den == 0 ? 1 : den);
            if (sim > bestSim) { best = lab; bestSim = sim; }
        }
        return new() { ["class"] = best, ["cosine"] = A.R(bestSim), ["from_cache"] = true };
    }
}

public static class ThresholdState
{
    public static double Threshold = 0.8;
    public static int Relevant, NotRelevant;
    public static Dictionary<string, object> Feedback(double similarity, bool relevant)
    {
        if (relevant) { Relevant++; if (Relevant > 1) Threshold = Math.Min(Threshold, similarity); else Threshold = similarity; }
        else { NotRelevant++; Threshold = Math.Max(Threshold, similarity + 0.01); }
        return new() { ["threshold"] = A.R(Threshold, 2),
            ["relevant_seen"] = Relevant, ["not_relevant_seen"] = NotRelevant };
    }
}

public static class ResultState
{
    private static readonly Dictionary<string, object> Cache = new();
    public static Dictionary<string, object> GetOrCompute(Dictionary<string, object> args, Func<object> compute)
    {
        var key = string.Join("&", args.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"));
        if (Cache.TryGetValue(key, out var hit)) return new() { ["result"] = hit, ["cached"] = true };
        var value = compute();
        Cache[key] = value;
        return new() { ["result"] = value, ["cached"] = false };
    }
}

public static class SeedState
{
    private static readonly Dictionary<string, int> Locked = new();
    public static Dictionary<string, object> Lock(string prompt, int? seed = null)
    {
        int s = seed ?? Math.Abs(BitConverter.ToInt32(
            System.Security.Cryptography.SHA1.HashData(
                System.Text.Encoding.UTF8.GetBytes(prompt)), 0));
        Locked[prompt] = s;
        return new() { ["seed"] = s, ["reproducible"] = true,
            ["print"] = $"seed={s} — reuse it to re-run the exact same image" };
    }
    public static Dictionary<string, object> Get(string prompt) =>
        Locked.TryGetValue(prompt, out var s)
            ? new() { ["seed"] = s, ["known"] = true }
            : new() { ["seed"] = null, ["known"] = false };
}

public static class PaletteState
{
    private static List<string>? _palette;
    public static Dictionary<string, object> Pin(List<string> colors)
    {
        _palette = colors.ToList();
        return new() { ["palette"] = _palette, ["enforced"] = true };
    }
    public static Dictionary<string, object> CheckBatch(List<List<string>> renders)
    {
        if (_palette is null) return new() { ["enforced"] = false, ["note"] = "no palette pinned" };
        var lower = _palette.Select(p => p.ToLower()).ToHashSet();
        var off = renders.Select((r, i) => (r, i))
            .Where(t => t.r.Any(c => !lower.Contains(c.ToLower())))
            .Select(t => t.i).ToList();
        return new() { ["renders"] = renders.Count, ["off_palette"] = off,
            ["note"] = "batch enforces the pinned palette" };
    }
}

public static class QualityState
{
    public static List<string>? LastReject;
    public static Dictionary<string, object> Check(Dictionary<string, object> render)
    {
        var problems = new List<string>();
        if (render.TryGetValue("faces_expected", out var fe) &&
            render.TryGetValue("faces_found", out var ff) && !Equals(fe, ff))
            problems.Add("face count mismatch");
        if (render.TryGetValue("has_warped_text", out var wt) && A.B(wt))
            problems.Add("warped text");
        if (render.TryGetValue("has_artifacts", out var ar) && A.B(ar))
            problems.Add("artifacts");
        if (problems.Count == 0)
            return new() { ["accepted"] = true, ["problems"] = problems };
        bool retry = LastReject == null || !LastReject.SequenceEqual(problems);
        LastReject = problems.ToList();
        return new() { ["accepted"] = false, ["problems"] = problems,
            ["action"] = retry ? "auto-retry once" : "already retried once — reporting failure" };
    }
}

public static class GalleryState
{
    public static List<Dictionary<string, object>> Items = new();
    public static Dictionary<string, object> Index(string prompt, int seed, string asset, string day)
    {
        Items.Add(new() { ["prompt"] = prompt, ["seed"] = seed, ["asset"] = asset, ["day"] = day });
        return new() { ["indexed"] = Items.Count, ["asset"] = asset };
    }
    public static Dictionary<string, object> Resolve(string hint)
    {
        var h = hint.ToLowerInvariant();
        var hits = Items.Where(it =>
            A.S(it["prompt"]).ToLowerInvariant().Contains(h) ||
            A.S(it["seed"]) == h || h == A.S(it["day"])).ToList();
        return new() { ["matches"] = hits, ["resolved"] = hits.Count > 0 };
    }
}

public static class AclState
{
    private static readonly HashSet<string> Denied = new();
    public static Dictionary<string, object> Deny(string resource, string conversation)
    {
        Denied.Add($"{conversation}|{resource}");
        return new() { ["resource"] = resource, ["conversation"] = conversation,
            ["verdict"] = "denied and cached for this conversation" };
    }
    public static Dictionary<string, object> Check(string resource, string conversation)
    {
        bool denied = Denied.Contains($"{conversation}|{resource}");
        return new() { ["resource"] = resource, ["allowed"] = !denied, ["from_cache"] = true,
            ["verdict"] = denied ? "stays denied across turns" : "allowed" };
    }
}

public static class AuditState
{
    public static List<(string Action, string Prev, string Hash)> Chain = new();
    public static Dictionary<string, object> Append(string action)
    {
        var prev = Chain.Count > 0 ? Chain[^1].Hash : "GENESIS";
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{prev}|{action}")));
        Chain.Add((action, prev, hash));
        return new() { ["appended"] = action, ["position"] = Chain.Count - 1,
            ["hash"] = hash[..12] };
    }
    public static Dictionary<string, object> Verify()
    {
        var prev = "GENESIS";
        foreach (var e in Chain)
        {
            var expected = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(
                System.Text.Encoding.UTF8.GetBytes($"{prev}|{e.Action}")));
            if (e.Prev != prev || e.Hash != expected)
                return new() { ["tamper_evident_ok"] = false, ["entries"] = Chain.Count };
            prev = e.Hash;
        }
        return new() { ["tamper_evident_ok"] = true, ["entries"] = Chain.Count };
    }
}

public static class SignState
{
    private static readonly byte[] Key = System.Text.Encoding.UTF8.GetBytes("cognify-local-signing-key");
    public static Dictionary<string, object> Sign(string artifact)
    {
        using var h = new System.Security.Cryptography.HMACSHA256(Key);
        var sig = Convert.ToHexString(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(artifact)));
        return new() { ["artifact"] = artifact, ["signature"] = sig[..32] };
    }
    public static Dictionary<string, object> Verify(string artifact, string signature)
    {
        using var h = new System.Security.Cryptography.HMACSHA256(Key);
        var expected = Convert.ToHexString(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(artifact)));
        return new() { ["valid"] = expected.StartsWith(signature, StringComparison.Ordinal),
            ["rule"] = "verify before replaying any in-session artifact" };
    }
}

public static class MotifState
{
    private static readonly Dictionary<string, List<int>> Motifs = new();
    public static Dictionary<string, object> Remember(string name, List<int> pitches)
    {
        Motifs[name] = pitches;
        return new() { ["stored"] = name, ["pitches"] = pitches };
    }
    public static Dictionary<string, object> Reprise(string request)
    {
        if (request.ToLowerInvariant().Contains("opening") && Motifs.TryGetValue("opening_theme", out var p))
            return new() { ["reprise"] = "opening_theme", ["pitches"] = p };
        return new() { ["reprise"] = null, ["known"] = Motifs.Keys.OrderBy(k => k).ToList() };
    }
}

public static class PiiState
{
    private static readonly Regex Email = new(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}");
    private static readonly Regex Phone = new(@"\+?\d[\d\s().-]{7,}\d");
    private static readonly Regex Ssn = new(@"\b\d{3}-\d{2}-\d{4}\b");
    private static readonly Dictionary<string, string> Map = new();

    private static string Put(string value, string kind)
    {
        int n = Map.Values.Count(v => v.StartsWith($"[{kind}")) + 1;
        var token = $"[{kind}-{n}]";
        Map[token] = value;
        return token;
    }

    public static Dictionary<string, object> Redact(string text)
    {
        Map.Clear();
        var outp = Email.Replace(text, m => Put(m.Value, "EMAIL"));
        outp = Ssn.Replace(outp, m => Put(m.Value, "SSN"));
        outp = Phone.Replace(outp, m => Put(m.Value, "PHONE"));
        return new() { ["redacted"] = outp, ["map_size"] = Map.Count };
    }

    public static Dictionary<string, object> Restore(string text, string? token = null)
    {
        if (token is not null && Map.TryGetValue(token, out var value))
            return new() { ["restored"] = text.Replace(token, value) };
        var outp = text;
        foreach (var (t, v) in Map) outp = outp.Replace(t, v);
        return new() { ["restored"] = outp, ["on_demand_only"] = true };
    }
}

public static class GlossPinsState
{
    public static readonly Dictionary<string, string> Pinned = new();
    public static Dictionary<string, object> Pin(string term, string gloss)
    {
        Pinned[term] = gloss;
        return new() { ["pinned"] = term, ["gloss"] = gloss,
            ["rule"] = "untranslatable — keep as-is, gloss on first use" };
    }
    public static Dictionary<string, object> Annotate(string text)
    {
        var hits = Pinned.Where(kv => Regex.IsMatch(text, $@"\b{Regex.Escape(kv.Key)}\b"))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        return new() { ["glosses"] = hits };
    }
}

public static class GlossEnfState
{
    public static readonly Dictionary<string, string> Terms = new();
    public static Dictionary<string, object> Pin(string source, string target)
    {
        Terms[source] = target;
        return new() { ["pinned"] = new Dictionary<string, string> { [source] = target } };
    }
    public static Dictionary<string, object> Enforce(string translation)
    {
        var overrides = new List<string>();
        foreach (var (src, tgt) in Terms)
            if (translation.Contains(src) && !translation.Contains(tgt))
            {
                translation = translation.Replace(src, tgt);
                overrides.Add(src);
            }
        return new() { ["translation"] = translation, ["overridden_terms"] = overrides };
    }
}

public static class IdemState
{
    private static readonly HashSet<string> Seen = new();
    public static Dictionary<string, object> Execute(string key, string effect)
    {
        if (!Seen.Add(key))
            return new() { ["key"] = key, ["executed"] = false,
                ["reason"] = "duplicate idempotency key — side effect skipped" };
        return new() { ["key"] = key, ["executed"] = true, ["effect"] = effect };
    }
}
