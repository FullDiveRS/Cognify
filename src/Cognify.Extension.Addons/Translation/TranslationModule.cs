using System.Text.RegularExpressions;
using Cognify.Core;

namespace Cognify.Translation;

/// <summary>
/// Real-time translation &amp; transcription — the offline toolkit. Text side:
/// a built-in phrasebook + word dictionary (EN ↔ ES/FR/DE/ZH) with
/// phrase-first lookup, word-by-word fallback ([unknown] words marked), and
/// an incremental <see cref="StreamTranslator"/> that translates sentence by
/// sentence as chunks arrive. Speech side: honest small-vocabulary command
/// recognition over raw PCM — frame features (energy, zero-crossing rate, 8
/// log-spaced Goertzel tone bins), energy VAD segmentation, and
/// band-constrained DTW against enrolled templates (no cloud, no large-model
/// claims — command spotting, not open dictation).
/// </summary>
public sealed class TranslationModule : CognitiveModuleBase
{
    private static readonly Regex TextTriggers = new(
        @"\b(translate|translation|in (spanish|french|german|chinese|english)|transcribe|transcription|speech|recognize)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Dictionary<string, string> TargetAliases = new()
    {
        ["spanish"] = "es", ["español"] = "es", ["es"] = "es",
        ["french"] = "fr", ["français"] = "fr", ["fr"] = "fr",
        ["german"] = "de", ["deutsch"] = "de", ["de"] = "de",
        ["chinese"] = "zh", ["mandarin"] = "zh", ["zh"] = "zh",
        ["english"] = "en", ["en"] = "en",
    };

    private static readonly Dictionary<string, string> LanguageNames = new()
    {
        ["es"] = "Spanish", ["fr"] = "French", ["de"] = "German",
        ["zh"] = "Chinese", ["en"] = "English",
    };

    /// <summary>The speech recognizer backing audio transcription (optional).</summary>
    public SpeechRecognizer? Recognizer { get; set; }

    /// <inheritdoc />
    public override string Name => "translation";

    /// <inheritdoc />
    public override int Order => 14;   // perception band, near multilingual

    /// <inheritdoc />
    public override void Process(CognitiveContext context)
    {
        string text = context.Stimulus.Content ?? "";
        if (text.Length == 0 || !TextTriggers.IsMatch(text)) return;
        string? target = ParseTarget(text);
        if (target is null || !Regex.IsMatch(text, @"\btranslate\b", RegexOptions.IgnoreCase)) return;

        var quoted = Regex.Match(text, "[\"“'](.+?)[\"”']")
                   ?? Regex.Match(text, @"(?:translate)\s+(.+?)(?:\s+(?:to|into|in)\s+\w+|$)", RegexOptions.IgnoreCase);
        string payload = quoted.Success ? quoted.Groups[1].Value : text;
        var result = Phrasebook.TranslateText(payload, target);
        string language = LanguageNames.GetValueOrDefault(target, target);
        double confidence = result.Coverage >= 0.99 ? 0.9 : 0.5 + result.Coverage / 2;
        string note = result.Coverage >= 0.99
            ? ""
            : $" (coverage {result.Coverage:P0}; [bracketed] words are unknown)";
        context.Bag["translation.result"] = result;
        context.Response = new ResponseDraft(
            $"Translation to {language}: {result.Translation}{note}", confidence, 870, "translation");
    }

    /// <summary>Detects the requested target language from the request text.</summary>
    public static string? ParseTarget(string text)
    {
        var lowered = (text ?? "").ToLowerInvariant();
        var match = Regex.Match(lowered, @"\b(?:to|into|in)\s+([a-z]+)\b");
        if (match.Success && TargetAliases.TryGetValue(match.Groups[1].Value, out var code)) return code;
        return TargetAliases
            .Where(kv => kv.Key is not ("en" or "english") && lowered.Contains(kv.Key))
            .Select(kv => kv.Value)
            .FirstOrDefault();
    }
}

/// <summary>Phrase-first, then word-by-word offline translation tables
/// (EN ↔ ES/FR/DE/ZH). Extend via <see cref="Phrases"/>/custom entries.</summary>
public static class Phrasebook
{
    /// <summary>Whole-phrase translations (checked first, longest match wins).</summary>
    public static Dictionary<string, Dictionary<string, string>> Phrases { get; } = new()
    {
        ["hello"] = new() { ["es"] = "hola", ["fr"] = "bonjour", ["de"] = "hallo", ["zh"] = "你好" },
        ["good morning"] = new() { ["es"] = "buenos días", ["fr"] = "bonjour", ["de"] = "guten Morgen", ["zh"] = "早上好" },
        ["good evening"] = new() { ["es"] = "buenas noches", ["fr"] = "bonsoir", ["de"] = "guten Abend", ["zh"] = "晚上好" },
        ["thank you"] = new() { ["es"] = "gracias", ["fr"] = "merci", ["de"] = "danke", ["zh"] = "谢谢" },
        ["thank you very much"] = new() { ["es"] = "muchas gracias", ["fr"] = "merci beaucoup", ["de"] = "vielen dank", ["zh"] = "非常感谢" },
        ["how are you"] = new() { ["es"] = "¿cómo estás?", ["fr"] = "comment ça va ?", ["de"] = "wie geht's?", ["zh"] = "你好吗" },
        ["please"] = new() { ["es"] = "por favor", ["fr"] = "s'il vous plaît", ["de"] = "bitte", ["zh"] = "请" },
        ["excuse me"] = new() { ["es"] = "disculpe", ["fr"] = "excusez-moi", ["de"] = "entschuldigung", ["zh"] = "打扰一下" },
        ["goodbye"] = new() { ["es"] = "adiós", ["fr"] = "au revoir", ["de"] = "auf wiedersehen", ["zh"] = "再见" },
        ["yes"] = new() { ["es"] = "sí", ["fr"] = "oui", ["de"] = "ja", ["zh"] = "是" },
        ["no"] = new() { ["es"] = "no", ["fr"] = "non", ["de"] = "nein", ["zh"] = "不" },
        ["i don't understand"] = new() { ["es"] = "no entiendo", ["fr"] = "je ne comprends pas", ["de"] = "ich verstehe nicht", ["zh"] = "我不明白" },
        ["where is the station"] = new() { ["es"] = "¿dónde está la estación?", ["fr"] = "où est la gare ?", ["de"] = "wo ist der bahnhof?", ["zh"] = "车站在哪里" },
        ["how much does it cost"] = new() { ["es"] = "¿cuánto cuesta?", ["fr"] = "combien ça coûte ?", ["de"] = "wie viel kostet das?", ["zh"] = "这个多少钱" },
        ["my name is"] = new() { ["es"] = "me llamo", ["fr"] = "je m'appelle", ["de"] = "ich heiße", ["zh"] = "我叫" },
        ["i need help"] = new() { ["es"] = "necesito ayuda", ["fr"] = "j'ai besoin d'aide", ["de"] = "ich brauche hilfe", ["zh"] = "我需要帮助" },
    };

    /// <summary>Word-level dictionary used when no phrase matches.</summary>
    public static Dictionary<string, Dictionary<string, string>> Words { get; } = new()
    {
        ["hello"] = new() { ["es"] = "hola", ["fr"] = "bonjour", ["de"] = "hallo", ["zh"] = "你好" },
        ["goodbye"] = new() { ["es"] = "adiós", ["fr"] = "au revoir", ["de"] = "auf wiedersehen", ["zh"] = "再见" },
        ["thanks"] = new() { ["es"] = "gracias", ["fr"] = "merci", ["de"] = "danke", ["zh"] = "谢谢" },
        ["water"] = new() { ["es"] = "agua", ["fr"] = "eau", ["de"] = "wasser", ["zh"] = "水" },
        ["food"] = new() { ["es"] = "comida", ["fr"] = "nourriture", ["de"] = "essen", ["zh"] = "食物" },
        ["friend"] = new() { ["es"] = "amigo", ["fr"] = "ami", ["de"] = "freund", ["zh"] = "朋友" },
        ["cat"] = new() { ["es"] = "gato", ["fr"] = "chat", ["de"] = "katze", ["zh"] = "猫" },
        ["dog"] = new() { ["es"] = "perro", ["fr"] = "chien", ["de"] = "hund", ["zh"] = "狗" },
        ["house"] = new() { ["es"] = "casa", ["fr"] = "maison", ["de"] = "haus", ["zh"] = "房子" },
        ["book"] = new() { ["es"] = "libro", ["fr"] = "livre", ["de"] = "buch", ["zh"] = "书" },
        ["today"] = new() { ["es"] = "hoy", ["fr"] = "aujourd'hui", ["de"] = "heute", ["zh"] = "今天" },
        ["tomorrow"] = new() { ["es"] = "mañana", ["fr"] = "demain", ["de"] = "morgen", ["zh"] = "明天" },
        ["yes"] = new() { ["es"] = "sí", ["fr"] = "oui", ["de"] = "ja", ["zh"] = "是" },
        ["no"] = new() { ["es"] = "no", ["fr"] = "non", ["de"] = "nein", ["zh"] = "不" },
        ["and"] = new() { ["es"] = "y", ["fr"] = "et", ["de"] = "und", ["zh"] = "和" },
        ["the"] = new() { ["es"] = "el", ["fr"] = "le", ["de"] = "der", ["zh"] = "" },
        ["is"] = new() { ["es"] = "es", ["fr"] = "est", ["de"] = "ist", ["zh"] = "是" },
        ["please"] = new() { ["es"] = "por favor", ["fr"] = "s'il vous plaît", ["de"] = "bitte", ["zh"] = "请" },
        ["my"] = new() { ["es"] = "mi", ["fr"] = "mon", ["de"] = "mein", ["zh"] = "我的" },
        ["name"] = new() { ["es"] = "nombre", ["fr"] = "nom", ["de"] = "name", ["zh"] = "名字" },
    };

    /// <summary>Translates a text: phrase-first, then word-by-word; unknown
    /// words pass through marked [word]. Coverage = matched words / words.</summary>
    public static TranslationResult TranslateText(string text, string target)
    {
        if (target is not ("es" or "fr" or "de" or "zh" or "en"))
            throw new ArgumentException($"unsupported target language '{target}' (es/fr/de/zh/en supported)");
        string source = text.Trim();
        string lowered = source.ToLowerInvariant().Trim(' ', '.', '!', '?');
        if (target == "en")
        {
            string? reverse = ReverseLookup(lowered);
            if (reverse is not null)
                return new TranslationResult(Recase(source, reverse), 1.0, source);
            return new TranslationResult(ReverseWordTranslate(source), 0.6, source);
        }
        if (Phrases.TryGetValue(lowered, out var entry))
            return new TranslationResult(Recase(source, entry[target]), 1.0, source);

        var pieces = new List<string>();
        int matched = 0, total = 0;
        foreach (Match word in Regex.Matches(source, @"[\w']+|[^\w\s]"))
        {
            string piece = word.Value;
            if (!Regex.IsMatch(piece, @"[\w']"))
            {
                pieces.Add(piece);
                continue;
            }
            total++;
            string key = piece.ToLowerInvariant();
            Words.TryGetValue(key, out var dict);
            if (dict is null && key.EndsWith("s")) Words.TryGetValue(key[..^1], out dict);
            string translated = dict is not null && dict.TryGetValue(target, out var value) && value.Length > 0
                ? value : $"[{piece}]";
            if (dict is not null && dict.TryGetValue(target, out var check) && check.Length > 0) matched++;
            if (char.IsUpper(piece[0]) && translated.Length > 0 && !translated.StartsWith("["))
                translated = char.ToUpper(translated[0]) + translated[1..];
            pieces.Add(translated);
        }
        return new TranslationResult(string.Join(" ", pieces),
            total == 0 ? 0 : Math.Round((double)matched / total, 2), source);
    }

    private static string? ReverseLookup(string lowered)
    {
        foreach (var (_, targets) in Phrases)
        foreach (var translated in targets.Values)
            if (translated.ToLowerInvariant().Trim('¿', '?', '¡', '.', '!') == lowered.Trim('¿', '?', '¡', '.', '!'))
                return translated;
        return null;
    }

    private static string ReverseWordTranslate(string text)
    {
        var pieces = new List<string>();
        foreach (Match word in Regex.Matches(text, @"[\w']+|[^\w\s]"))
        {
            string piece = word.Value;
            if (!Regex.IsMatch(piece, @"[\w']"))
            {
                pieces.Add(piece);
                continue;
            }
            string? found = null;
            foreach (var (en, targets) in Words)
            {
                if (targets.Values.Any(v => v.ToLowerInvariant() == piece.ToLowerInvariant()))
                {
                    found = en;
                    break;
                }
            }
            pieces.Add(found ?? $"[{piece}]");
        }
        return string.Join(" ", pieces);
    }

    private static string Recase(string original, string translated) =>
        original.Length > 0 && char.IsUpper(original[0])
            ? char.ToUpper(translated[0]) + translated[1..]
            : translated;
}

/// <summary>A translation with its coverage report.</summary>
public sealed record TranslationResult(string Translation, double Coverage, string SourceText);

/// <summary>
/// Incremental translation over a text stream: feed chunks, get a sentence
/// translated as soon as its terminator arrives.
/// </summary>
public sealed class StreamTranslator
{
    private readonly string _target;
    private string _buffer = "";

    /// <summary>Creates a stream translator for the target language.</summary>
    public StreamTranslator(string target) => _target = target;

    /// <summary>Feeds a chunk; returns translations of any completed sentences.</summary>
    public List<string> Feed(string chunk)
    {
        _buffer += chunk;
        var output = new List<string>();
        while (true)
        {
            var match = Regex.Match(_buffer, @"[.!?。！？]");
            if (!match.Success) break;
            int sentenceEnd = match.Index + match.Length;
            string sentence = _buffer.Substring(0, sentenceEnd);
            _buffer = _buffer.Substring(sentenceEnd);
            if (sentence.Trim().Length > 0)
                output.Add(Phrasebook.TranslateText(sentence, _target).Translation);
        }
        return output;
    }

    /// <summary>Flushes any remaining text (no terminator required).</summary>
    public string Flush()
    {
        string remainder = _buffer;
        _buffer = "";
        return remainder.Trim().Length > 0 ? Phrasebook.TranslateText(remainder, _target).Translation : "";
    }
}

/// <summary>
/// One recognized span of audio: start/end seconds, the matched label
/// ("" = unknown) and the DTW distance.
/// </summary>
public sealed record Utterance(double Start, double End, string Label, double Distance);

/// <summary>
/// Small-vocabulary command recognizer over raw mono PCM: enroll templates,
/// transcribe utterances via energy-VAD segmentation + nearest-template
/// band-constrained DTW. Features per frame: [energy, ZCR, 8 log-spaced
/// Goertzel tone bins], peak-normalized per dimension.
/// </summary>
public sealed class SpeechRecognizer
{
    private const int FrameSizeMs = 25, FrameHopMs = 10, MaxFrames = 60, DtwBand = 12;
    private readonly Dictionary<string, List<double[][]>> _templates = new();

    /// <summary>DTW distance above which an utterance counts as unknown.</summary>
    public double Threshold { get; set; } = 0.55;

    /// <summary>Enrolls a clip as one or more templates for a label (the clip
    /// runs through the same VAD segmentation transcription uses).</summary>
    public int Enroll(string label, double[] samples, int rate)
    {
        int added = 0;
        foreach (var (start, end, chunk) in VadSplit(samples, rate))
        {
            var features = Normalize(FrameFeatures(chunk, rate));
            if (features.Length > 0)
            {
                if (!_templates.TryGetValue(label, out var list))
                    _templates[label] = list = [];
                list.Add(features);
                added++;
            }
        }
        if (added == 0)
        {
            var features = Normalize(FrameFeatures(samples, rate));
            if (features.Length == 0)
                throw new ArgumentException($"enroll('{label}'): clip too short for features");
            if (!_templates.TryGetValue(label, out var list))
                _templates[label] = list = [];
            list.Add(features);
            added = 1;
        }
        return _templates[label].Count;
    }

    /// <summary>Enrolled labels, sorted.</summary>
    public List<string> Labels() => _templates.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    /// <summary>Segments the clip and labels each utterance ("" = unknown).</summary>
    public List<Utterance> Transcribe(double[] samples, int rate)
    {
        var output = new List<Utterance>();
        foreach (var (startS, endS, chunk) in VadSplit(samples, rate))
        {
            var features = Normalize(FrameFeatures(chunk, rate));
            string bestLabel = "";
            double bestDistance = double.PositiveInfinity;
            foreach (var (label, temps) in _templates)
            foreach (var template in temps)
            {
                double distance = DtwDistance(features, template);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestLabel = label;
                }
            }
            if (bestDistance > Threshold) bestLabel = "";
            output.Add(new Utterance(Math.Round(startS, 2), Math.Round(endS, 2), bestLabel, Math.Round(bestDistance, 3)));
        }
        return output;
    }

    /// <summary>Utterances joined as a text transcript (unknown spans as [?]).</summary>
    public string Transcript(double[] samples, int rate) =>
        string.Join(" ", Transcribe(samples, rate).Select(u => u.Label.Length > 0 ? u.Label : "[?]"));

    private static IEnumerable<(double Start, double End, double[] Samples)> VadSplit(double[] samples, int rate)
    {
        int frame = Math.Max(1, rate * FrameSizeMs / 1000);
        int hop = Math.Max(1, rate * FrameHopMs / 1000);
        if (samples.Length < frame) yield break;
        var energies = new List<double>();
        for (int start = 0; start + frame <= samples.Length; start += hop)
        {
            double sum = 0;
            for (int i = 0; i < frame; i++) sum += samples[start + i] * samples[start + i];
            energies.Add(Math.Sqrt(sum / frame));
        }
        double floor = 0.35 * (energies.Count > 0 ? energies.Max() : 0);
        int? segStart = null;
        for (int i = 0; i < energies.Count; i++)
        {
            if (energies[i] >= floor && segStart is null) segStart = i;
            else if (energies[i] < floor && segStart is not null)
            {
                int from = segStart.Value;
                segStart = null;
                if ((i - from) * FrameHopMs / 1000.0 < 0.08) continue;
                int startI = from * hop;
                int endI = Math.Min(samples.Length, i * hop + frame);
                var chunk = new double[endI - startI];
                Array.Copy(samples, startI, chunk, 0, chunk.Length);
                yield return (from * FrameHopMs / 1000.0, i * FrameHopMs / 1000.0, chunk);
            }
        }
        if (segStart is not null)
        {
            int startI = segStart.Value * hop;
            var chunk = new double[samples.Length - startI];
            Array.Copy(samples, startI, chunk, 0, chunk.Length);
            yield return (segStart.Value * FrameHopMs / 1000.0, samples.Length / (double)rate, chunk);
        }
    }

    private static double[][] FrameFeatures(double[] samples, int rate)
    {
        int frame = Math.Max(1, rate * FrameSizeMs / 1000);
        int hop = Math.Max(1, rate * FrameHopMs / 1000);
        var bins = Enumerable.Range(0, 8)
            .Select(i => 55.0 * Math.Pow(2200.0 / 55.0, i / 7.0)).ToArray();
        var features = new List<double[]>();
        for (int start = 0; start + frame <= samples.Length; start += hop)
        {
            var chunk = new ArraySegment<double>(samples, start, frame);
            double energy = 0;
            int zcr = 0;
            for (int i = 0; i < frame; i++)
            {
                energy += chunk[i] * chunk[i];
                if (i > 0 && (chunk[i - 1] >= 0) != (chunk[i] >= 0)) zcr++;
            }
            energy = Math.Sqrt(energy / frame);
            var tones = bins.Select(f => Math.Sqrt(Math.Max(0, Goertzel(chunk, rate, f)))).ToArray();
            var vector = new double[2 + tones.Length];
            vector[0] = energy;
            vector[1] = zcr / (double)frame;
            tones.CopyTo(vector, 2);
            features.Add(vector);
        }
        if (features.Count > MaxFrames)
        {
            double step = features.Count / (double)MaxFrames;
            features = Enumerable.Range(0, MaxFrames).Select(i => features[(int)(i * step)]).ToList();
        }
        return features.ToArray();
    }

    private static double[][] Normalize(double[][] vector)
    {
        if (vector.Length == 0) return vector;
        int dims = vector[0].Length;
        var scales = new double[dims];
        for (int d = 0; d < dims; d++)
            scales[d] = Math.Max(1e-9, vector.Max(frame => Math.Abs(frame[d])));
        foreach (var frame in vector)
            for (int d = 0; d < dims; d++)
                frame[d] /= scales[d];
        return vector;
    }

    private static double Goertzel(ReadOnlySpan<double> samples, int rate, double freq)
    {
        double w = 2.0 * Math.PI * freq / rate;
        double coeff = 2.0 * Math.Cos(w);
        double s1 = 0, s2 = 0;
        foreach (var x in samples)
        {
            double s0 = x + coeff * s1 - s2;
            s2 = s1;
            s1 = s0;
        }
        return s1 * s1 + s2 * s2 - coeff * s1 * s2;
    }

    private static double DtwDistance(double[][] a, double[][] b)
    {
        int n = a.Length, m = b.Length;
        if (n == 0 || m == 0) return double.PositiveInfinity;
        double inf = double.PositiveInfinity;
        var prev = new double[m + 1];
        Array.Fill(prev, inf);
        prev[0] = 0;
        int dims = Math.Min(a[0].Length, b[0].Length);
        for (int i = 1; i <= n; i++)
        {
            var cur = new double[m + 1];
            Array.Fill(cur, inf);
            int lo = Math.Max(1, i - DtwBand), hi = Math.Min(m, i + DtwBand);
            for (int j = lo; j <= hi; j++)
            {
                double cost = 0;
                for (int d = 0; d < dims; d++)
                {
                    double diff = a[i - 1][d] - b[j - 1][d];
                    cost += diff * diff;
                }
                cost = Math.Sqrt(cost);
                cur[j] = cost + Math.Min(Math.Min(prev[j], prev[j - 1]), cur[j - 1]);
            }
            prev = cur;
        }
        return prev[m] / (n + m);
    }
}
