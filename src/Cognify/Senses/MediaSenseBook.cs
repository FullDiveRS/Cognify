namespace Cognify.Senses;

/// <summary>
/// The mind's TRAINED media memory — the "learn and pick" layer for the
/// native senses. Each entry binds a signal signature (from
/// <see cref="AudioSignalTokenizer"/> or <see cref="VisualSignalTokenizer"/>)
/// to a caption in the mind's own words, taught through the corpus
/// directives <c>#sound file = caption</c> and <c>#video file = caption</c>
/// or the Hear/Watch training paths. Recognition is cosine similarity over
/// signatures: a clip the mind trained ONCE is recognized even when it is
/// re-heard with different loudness or re-watched at a different
/// resolution, because the signature is scale/level normalized.
///
/// The book is a small-data feature by design: like the dialogue book, a
/// handful of taught examples is enough — nothing here needs thousands of
/// clips, and the whole table persists in the mind snapshot.
/// </summary>
public sealed class MediaSenseBook
{
    /// <summary>Minimum cosine similarity for a recognition (0..1).</summary>
    public const double DefaultMinScore = 0.72;

    private sealed record Entry(string Kind, string Caption, double[] Signature);

    private readonly object _gate = new();
    private readonly List<Entry> _entries = [];

    /// <summary>How many trained bindings the book holds.</summary>
    public int Count { get { lock (_gate) return _entries.Count; } }

    /// <summary>Trains one binding. Returns true when it was new.</summary>
    public bool Add(string kind, string caption, double[] signature)
    {
        if (string.IsNullOrWhiteSpace(caption) || signature is null || signature.Length == 0)
            return false;
        lock (_gate)
        {
            foreach (var e in _entries)
                if (e.Kind == kind && e.Caption == caption &&
                    Math.Abs(AudioSignalTokenizer.Cosine(e.Signature, signature) - 1) < 1e-9)
                    return false;
            _entries.Add(new Entry(kind, caption.Trim(), (double[])signature.Clone()));
            return true;
        }
    }

    /// <summary>
    /// Recognizes a signature: the best cosine match among entries of the
    /// same kind, ties preferring the EARLIEST trained binding (the
    /// corpus's canonical description). Null when nothing reaches
    /// <paramref name="minScore"/> — an unfamiliar sound/scene.
    /// </summary>
    public (string Caption, double Score)? Recognize(string kind, double[] signature,
        double minScore = DefaultMinScore)
    {
        if (signature is null || signature.Length == 0) return null;
        lock (_gate)
        {
            (string, double) best = ("", 0);
            foreach (var e in _entries)
            {
                if (e.Kind != kind) continue;
                double score = AudioSignalTokenizer.Cosine(e.Signature, signature);
                if (score > best.Item2) best = (e.Caption, score);
            }
            return best.Item2 >= minScore && best.Item1.Length > 0
                ? (best.Item1, best.Item2)
                : null;
        }
    }

    /// <summary>Serializes the book: "kind|v1,v2,…|caption" lines.</summary>
    public List<string> Snapshot()
    {
        lock (_gate)
        {
            var lines = new List<string>(_entries.Count);
            foreach (var e in _entries)
            {
                var sig = string.Join(",", e.Signature.Select(v => v.ToString("G6", System.Globalization.CultureInfo.InvariantCulture)));
                lines.Add($"{e.Kind}|{sig}|{e.Caption.Replace('|', '/')}");
            }
            return lines;
        }
    }

    /// <summary>Restores the book from a snapshot.</summary>
    public void Restore(IEnumerable<string> lines)
    {
        lock (_gate)
        {
            _entries.Clear();
            foreach (var line in lines)
            {
                var parts = line.Split('|');
                if (parts.Length != 3) continue;
                try
                {
                    var sig = parts[1].Split(',')
                        .Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture))
                        .ToArray();
                    _entries.Add(new Entry(parts[0], parts[2], sig));
                }
                catch (FormatException) { /* skip corrupt line */ }
            }
        }
    }
}
