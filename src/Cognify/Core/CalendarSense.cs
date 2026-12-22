using System.Globalization;

namespace Cognify.Core;

/// <summary>
/// FEATURE 49 — calendar awareness: the mind knows what day it is and can
/// say so. Deliberately small: a stamp renderer and a date-question test.
/// The clock is injectable (Mind.Clock) so tests and offline runs can pin
/// "today" deterministically.
/// </summary>
public static class CalendarSense
{
    /// <summary>"Friday, December 19, 2026" style stamp.</summary>
    public static string Describe(DateTime now) =>
        now.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture);

    /// <summary>True when the text asks for today's date or weekday.</summary>
    public static bool IsDateQuestion(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var flat = text.ToLowerInvariant();
        if (!flat.Contains('?') &&
            !flat.StartsWith("what day", StringComparison.Ordinal) &&
            !flat.StartsWith("what's the date", StringComparison.Ordinal) &&
            !flat.StartsWith("whats the date", StringComparison.Ordinal) &&
            !flat.StartsWith("what is the date", StringComparison.Ordinal))
            return false;
        return flat.Contains("what day") || flat.Contains("date") ||
               flat.Contains("today");
    }
}
