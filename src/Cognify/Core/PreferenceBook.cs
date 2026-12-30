namespace Cognify.Core;

/// <summary>
/// FEATURE 79 — preference learning: "I like/love/enjoy X" and
/// "I hate/dislike X" are remembered as the speaker's preferences so the
/// mind can acknowledge them on the spot and reuse them later.
/// </summary>
public sealed class PreferenceBook
{
    private readonly object _gate = new();
    private readonly List<string> _likes = new();
    private readonly List<string> _dislikes = new();

    public IReadOnlyList<string> Likes { get { lock (_gate) return _likes.ToList(); } }
    public IReadOnlyList<string> Dislikes { get { lock (_gate) return _dislikes.ToList(); } }

    /// <summary>Parses a preference statement. True when one was learned.</summary>
    public bool TryLearn(string text, out bool liked, out string thing)
    {
        liked = false;
        thing = "";
        if (string.IsNullOrWhiteSpace(text)) return false;
        var flat = text.Trim();
        var lower = flat.ToLowerInvariant();
        string[] likeStarts = { "i like ", "i love ", "i enjoy " };
        string[] dislikeStarts = { "i hate ", "i dislike ", "i don't like ", "i do not like " };
        foreach (var s in likeStarts)
        {
            if (lower.StartsWith(s, StringComparison.Ordinal))
            {
                liked = true;
                thing = Clean(flat.Substring(s.Length));
                break;
            }
        }
        if (thing.Length == 0)
        {
            foreach (var s in dislikeStarts)
            {
                if (lower.StartsWith(s, StringComparison.Ordinal))
                {
                    liked = false;
                    thing = Clean(flat.Substring(s.Length));
                    break;
                }
            }
        }
        if (thing.Length == 0) return false;
        lock (_gate)
        {
            var bucket = liked ? _likes : _dislikes;
            if (!bucket.Contains(thing, StringComparer.OrdinalIgnoreCase)) bucket.Add(thing);
        }
        return true;
    }

    private static string Clean(string raw)
    {
        var t = raw.Trim().TrimEnd('.', '!', '?').Trim();
        return t.Length > 40 ? t.Substring(0, 40).Trim() : t;
    }
}
