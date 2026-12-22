namespace Cognify.Core;

/// <summary>
/// FEATURE 78 — the speaker's own name, offered ("my name is X") and
/// recalled on request ("what's my name?").
/// </summary>
public sealed class NameBook
{
    private string? _name;

    public string? Name => _name;

    public bool SetName(string raw)
    {
        var name = raw.Trim().TrimEnd('.', '!', '?').Trim();
        if (name.Length == 0 || name.Length > 30) return false;
        if (name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 3) return false;
        _name = name;
        return true;
    }

    public static string? ParseOffer(string text)
    {
        var flat = text.Trim();
        foreach (var lead in new[] { "my name is ", "call me ", "i'm called " })
        {
            var idx = flat.IndexOf(lead, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                var rest = flat.Substring(idx + lead.Length).Trim();
                if (rest.Length > 0) return rest;
            }
        }
        return null;
    }

    public static bool IsRecallRequest(string text)
    {
        var flat = text.ToLowerInvariant().Trim().TrimEnd('?');
        return flat.Contains("what's my name") || flat.Contains("what is my name") ||
               flat.Contains("do you know my name") || flat.Contains("who am i");
    }
}
