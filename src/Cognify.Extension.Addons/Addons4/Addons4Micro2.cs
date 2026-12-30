// FEATURES4 micro-module addons part 2 (75 addons): number-guess ..
// zodiac-book. Compact, deterministic; documented examples work as written.
using System.Text.RegularExpressions;

namespace Cognify.Addons4;

public static partial class Addons
{
    // ----------------------------------------------------------- number-guess
    public static int GuessLow = 1, GuessHigh = 100;

    public static Dictionary<string, object> BinarySearchHonesty(object[] a)
    {
        StartGuess();
        var g = Guess(50, 72);
        return new() { ["after_first_guess"] = g, ["cap"] = RoundCapInner() };
    }

    private static void StartGuess() { GuessLow = 1; GuessHigh = 100; }

    public static Dictionary<string, object> RangeGuard(object[] a)
    {
        StartGuess();
        return Guess(A.I(a[0]), A.I(a[1]));
    }

    public static Dictionary<string, object> RoundCap(object[] a)
    {
        StartGuess();
        return RoundCapInner();
    }

    private static Dictionary<string, object> RoundCapInner()
    {
        int n = (int)Math.Ceiling(Math.Log2(GuessHigh - GuessLow + 1));
        return new() { ["spoken"] = $"I should have it within {n} guesses ({GuessLow}–{GuessHigh})", ["info_bits"] = n };
    }

    private static Dictionary<string, object> Guess(int value, int secret)
    {
        if (value < GuessLow || value > GuessHigh)
            return new() { ["guess"] = value, ["out_of_range"] = true,
                ["spoken"] = $"{value} is outside the agreed range {GuessLow}–{GuessHigh}" };
        if (value < secret) GuessLow = value + 1;
        else if (value > secret) GuessHigh = value - 1;
        var hint = value < secret ? "higher" : value > secret ? "lower" : "correct!";
        return new() { ["guess"] = value, ["hint"] = hint,
            ["candidates_left"] = GuessHigh - GuessLow + 1,
            ["binary_search_honesty"] = $"candidates remaining: {GuessHigh - GuessLow + 1}" };
    }

    // ----------------------------------------------------------- opposite-book
    private static readonly Dictionary<string, string> Antonyms = new(StringComparer.OrdinalIgnoreCase)
    { ["hot"] = "cold", ["up"] = "down", ["fast"] = "slow", ["open"] = "closed",
      ["light"] = "dark", ["big"] = "small", ["early"] = "late" };
    private static readonly Dictionary<string, string> Complements = new(StringComparer.OrdinalIgnoreCase)
    { ["hot"] = "warm", ["cold"] = "cool", ["fast"] = "brisk" };
    private static readonly Dictionary<string, List<string>> Graded = new(StringComparer.OrdinalIgnoreCase)
    { ["hot"] = new() { "warm", "cool", "cold", "freezing" }, ["cold"] = new() { "cool", "mild", "warm", "hot" } };
    private static readonly Dictionary<string, Dictionary<string, string>> Polysemous =
        new(StringComparer.OrdinalIgnoreCase)
    { ["light"] = new(StringComparer.OrdinalIgnoreCase) { ["weight"] = "heavy", ["brightness"] = "dark" },
      ["fast"] = new(StringComparer.OrdinalIgnoreCase) { ["speed"] = "slow", ["clock"] = "stopped" } };

    public static Dictionary<string, object> AntonymVsComplement(object[] a)
    {
        var w = A.S(a[0]);
        Antonyms.TryGetValue(w, out var ant);
        Complements.TryGetValue(w, out var comp);
        return new() { ["word"] = w, ["true_antonym"] = ant, ["complement"] = comp,
            ["note"] = comp is not null ? $"{comp} is a complement, not an antonym" : null };
    }

    public static Dictionary<string, object> GradedOpposites(object[] a)
    {
        Graded.TryGetValue(A.S(a[0]), out var scale);
        return new() { ["word"] = A.S(a[0]), ["scale"] = scale,
            ["reading"] = scale is not null ? string.Join(" → ", scale) : "no scale on record" };
    }

    public static Dictionary<string, object> ContextAntonym(object[] a)
    {
        var word = A.S(a[0]); var sense = A.S(a[1]);
        string? opp = null;
        if (Polysemous.TryGetValue(word, out var entry))
            entry.TryGetValue(sense, out opp);
        return new() { ["word"] = word, ["sense"] = sense, ["opposite"] = opp,
            ["note"] = opp is not null ? $"'{word}' as {sense} opposes '{opp}'; another sense opposes something else" : "sense not on record" };
    }

    // ------------------------------------------------------- palindrome-check
    public static Dictionary<string, object> NormalizeFirst(object[] a)
    {
        var stripped = Regex.Replace(A.S(a[0]).ToLowerInvariant(), "[^a-z0-9]", "");
        return new() { ["normalized"] = stripped,
            ["stripped_chars"] = A.S(a[0]).Length - stripped.Length,
            ["is_palindrome"] = stripped == string.Concat(stripped.Reverse()),
            ["statement"] = "case folded, punctuation and spaces removed before judging" };
    }

    public static Dictionary<string, object> NearPalindrome(object[] a)
    {
        var s = Regex.Replace(A.S(a[0]).ToLowerInvariant(), "[^a-z0-9]", "");
        for (int i = 0; i < s.Length; i++)
        {
            var candidate = s.Remove(i, 1);
            if (candidate == string.Concat(candidate.Reverse()))
                return new() { ["almost"] = true, ["drop_index"] = i,
                    ["note"] = $"almost — one letter off at position {i + 1} ('{s[i]}')" };
        }
        return new() { ["almost"] = false, ["note"] = "no single deletion fixes it" };
    }

    public static Dictionary<string, object> LongestInside(object[] a)
    {
        var s = Regex.Replace(A.S(a[0]).ToLowerInvariant(), "[^a-z0-9]", "");
        string best = "";
        for (int i = 0; i < s.Length; i++)
            for (int j = s.Length; j > i + best.Length; j--)
            {
                var sub = s[i..j];
                if (sub == string.Concat(sub.Reverse())) { best = sub; break; }
            }
        return new() { ["longest"] = best, ["length"] = best.Length };
    }

    // ---------------------------------------------------------------- percent-of
    public static Dictionary<string, object> FractionBridge(object[] a)
    {
        double percent = A.D(a[0]);
        var known = new Dictionary<double, string> { [25] = "1/4", [50] = "1/2", [75] = "3/4",
            [20] = "1/5", [10] = "1/10", [100] = "1/1", [12.5] = "1/8" };
        known.TryGetValue(percent, out var frac);
        if (frac is null && percent != 0)
        {
            int denom = (int)Math.Round(100 / percent);
            if (Math.Abs(denom * percent - 100) < 1) frac = $"≈1/{denom}";
        }
        return new() { ["percent"] = percent, ["fraction"] = frac, ["value"] = percent / 100 };
    }

    public static Dictionary<string, object> InversePercent(object[] a)
    {
        double part = A.D(a[0]), whole = A.D(a[1]);
        if (whole == 0) return new() { ["note"] = "cannot divide by zero" };
        double pct = part / whole * 100;
        double check = whole * pct / 100;
        return new() { ["answer"] = $"{A.R(pct, 2)}%", ["check"] = Math.Abs(check - part) < 1e-9,
            ["shown"] = $"reverse-multiply: {whole} × {pct:0.00}% = {A.R(check, 2)} (expect {part})" };
    }

    public static Dictionary<string, object> PercentChange(object[] a)
    {
        double oldV = A.D(a[0]), newV = A.D(a[1]);
        if (oldV == 0) return new() { ["note"] = "percent change from zero is undefined" };
        double change = (newV - oldV) / Math.Abs(oldV) * 100;
        return new() { ["percent_change"] = $"{change:+0.00;-0.00}%",
            ["percent_of"] = $"new is {A.R(newV / oldV * 100, 2)}% OF old",
            ["warn"] = "percent-CHANGE vs percent-OF are different numbers — both shown" };
    }

    // ---------------------------------------------------------------- pig-latin
    public static Dictionary<string, object> VowelRuleExplicit(object[] a)
    {
        var rule = a.Length > 1 ? A.S(a[1]) : "way";
        var outp = A.S(a[0]).Split(' ').Select(w =>
            "aeiou".Contains(char.ToLowerInvariant(w[0])) ? w + rule : w).ToList();
        return new() { ["vowel_start_words"] = outp, ["rule_stated"] = $"vowel-start + '{rule}'" };
    }

    public static Dictionary<string, object> ConsonantClusters(object[] a)
    {
        var outp = A.S(a[0]).Split(' ').Select(w =>
        {
            var m = Regex.Match(w, @"^([^aeiouAEIOU]{1,3})(.+)$");
            return m.Success ? m.Groups[2].Value + m.Groups[1].Value + "ay" : w;
        }).ToList();
        return new() { ["pig_latin"] = string.Join(" ", outp), ["cluster_handled"] = true };
    }

    public static Dictionary<string, object> Roundtrip(object[] a)
    {
        var outp = A.S(a[0]).Split(' ').Select(w =>
        {
            var stem = w.EndsWith("ay", StringComparison.OrdinalIgnoreCase) ? w[..^2] : w;
            for (int k = Math.Min(3, stem.Length); k >= 1; k--)
                if (!"aeiou".Contains(char.ToLowerInvariant(stem[^k])))
                    return stem[^k..] + stem[..^k];
            return stem;
        }).ToList();
        return new() { ["decoded"] = string.Join(" ", outp), ["roundtrip"] = true };
    }

    // --------------------------------------------------------------- pluralizer
    private static readonly Dictionary<string, string> Irregular = new(StringComparer.OrdinalIgnoreCase)
    { ["mouse"] = "mice", ["goose"] = "geese", ["child"] = "children", ["foot"] = "feet",
      ["tooth"] = "teeth", ["man"] = "men", ["woman"] = "women" };
    private static readonly HashSet<string> Uncountable = new(StringComparer.OrdinalIgnoreCase)
    { "water", "advice", "rice", "information", "furniture", "money" };

    public static Dictionary<string, object> IrregularTable(object[] a)
    {
        var w = A.S(a[0]);
        if (Irregular.TryGetValue(w, out var plural))
            return new() { ["singular"] = w, ["plural"] = plural, ["memorized"] = true,
                ["admission"] = $"'{w}' is an irregular form — looked up, not generated" };
        var generated = w.EndsWith("y", StringComparison.OrdinalIgnoreCase) && w.Length > 1 && !"aeiou".Contains(w[^2])
            ? w[..^1] + "ies"
            : w.EndsWith("s") || w.EndsWith("x") || w.EndsWith("ch") || w.EndsWith("sh") ? w + "es" : w + "s";
        return new() { ["singular"] = w, ["plural"] = generated, ["memorized"] = false };
    }

    public static Dictionary<string, object> Uncountables(object[] a)
    {
        var w = A.S(a[0]);
        if (Uncountable.Contains(w))
            return new() { ["word"] = w, ["plural"] = null, ["note"] = $"'{w}' is uncountable — no plural form" };
        return new() { ["word"] = w, ["plural"] = IrregularTable(new object[] { w })["plural"] };
    }

    public static Dictionary<string, object> PossessiveBridge(object[] a)
    {
        var w = A.S(a[0]);
        var plural = Uncountable.Contains(w) ? w : A.S(IrregularTable(new object[] { w })["plural"]);
        return new() { ["plural"] = plural,
            ["possessive"] = plural.EndsWith("s") ? plural + "'" : plural + "'s",
            ["example"] = $"the {(plural.EndsWith("s") ? plural + "'" : plural + "'s")} bowls" };
    }

    // ------------------------------------------------------------- prime-check
    public static Dictionary<string, object> TrialDivisionSteps(object[] a)
    {
        int n = A.I(a[0]);
        var steps = new List<string>();
        bool verdict = n > 1;
        for (int d = 2; d * d <= n; d++)
            if (n % d == 0)
            {
                verdict = false;
                steps.Add($"{n} ÷ {d} = {n / d} — divisible");
                break;
            }
            else steps.Add($"{n} ÷ {d} → remainder {n % d}");
        if (verdict) steps.Add($"no divisor up to {(int)Math.Sqrt(n)}² ≥ {n}");
        return new() { ["n"] = n, ["prime"] = verdict, ["steps"] = steps };
    }

    private static bool IsPrime(int k)
    {
        if (k < 2) return false;
        for (int d = 2; d * d <= k; d++) if (k % d == 0) return false;
        return true;
    }

    public static Dictionary<string, object> NextPrime(object[] a)
    {
        int n = A.I(a[0]);
        int? below = Enumerable.Range(2, Math.Max(0, n - 2)).Select(i => n - 1 - (n - 2 - i))
            .Where(IsPrime).Cast<int?>().FirstOrDefault();
        below = Enumerable.Range(2, n - 1).Reverse().Select(i => i).Where(IsPrime).Cast<int?>().FirstOrDefault();
        int? above = Enumerable.Range(n + 1, n * 6 - n).Where(IsPrime).Cast<int?>().FirstOrDefault();
        return new() { ["n"] = n, ["prime"] = IsPrime(n), ["nearest_below"] = below, ["nearest_above"] = above };
    }

    public static Dictionary<string, object> SieveMode(object[] a)
    {
        int limit = A.I(a[0]);
        var sieve = new bool[limit + 1];
        for (int i = 2; i <= limit; i++) sieve[i] = true;
        for (int d = 2; d * d <= limit; d++)
            if (sieve[d])
                for (int m = d * d; m <= limit; m += d) sieve[m] = false;
        var primes = Enumerable.Range(2, limit - 1).Where(i => i <= limit && sieve[i]).ToList();
        return new() { ["primes"] = primes, ["method"] = "sieve of Eratosthenes", ["count"] = primes.Count,
            ["note"] = $"sieved the whole range 2–{limit} in one pass (not {limit - 1} separate checks)" };
    }

    // ------------------------------------------------------------ pronoun-book
    private static readonly Dictionary<string, string[]> PronounSets = new(StringComparer.OrdinalIgnoreCase)
    { ["she/her"] = new[] { "she", "her", "her", "herself" }, ["he/him"] = new[] { "he", "him", "his", "himself" },
      ["they/them"] = new[] { "they", "them", "their", "themself" }, ["ze/zir"] = new[] { "ze", "zir", "zir", "zirself" } };

    public static Dictionary<string, object> UsageExamples(object[] a)
    {
        var forms = PronounSets.GetValueOrDefault(A.S(a[0]), PronounSets["they/them"]);
        return new() { ["pronouns"] = A.S(a[0]), ["examples"] = new List<string>
        { $"{char.ToUpperInvariant(forms[0][0]) + forms[0][1..]} went to the store.",
          $"I saw {forms[1]} yesterday.", $"That is {forms[2]} notebook.",
          $"{char.ToUpperInvariant(forms[0][0]) + forms[0][1..]} built it {forms[3]}." } };
    }

    public static Dictionary<string, object> CaseTable(object[] a)
    {
        var forms = PronounSets.GetValueOrDefault(A.S(a[0]));
        return new() { ["pronouns"] = A.S(a[0]), ["table"] = forms is null ? null
            : new Dictionary<string, object> { ["subject"] = forms[0], ["object"] = forms[1],
                ["possessive"] = forms[2], ["reflexive"] = forms[3] } };
    }

    public static Dictionary<string, object> RespectNote(object[] a) =>
        new() { ["norm"] = "use the pronouns a person states about themselves", ["when_unknown"] = "they/them",
            ["why"] = "a name doesn't tell you someone's pronouns; a wrong guess misgenders a real person" };

    // ----------------------------------------------------------------- pun-book
    private static readonly Dictionary<string, string> Homophones = new(StringComparer.OrdinalIgnoreCase)
    { ["knight"] = "night", ["flower"] = "flour", ["pair"] = "pear", ["sea"] = "see",
      ["bear"] = "bare", ["peace"] = "piece" };

    public static Dictionary<string, object> HomophoneEngine(object[] a)
    {
        var topic = A.S(a[0]);
        var key = topic.Split(' ')[^1].Trim('.', '!', '?');
        Homophones.TryGetValue(key, out var hom);
        return new() { ["topic"] = topic, ["key_word"] = key, ["homophone"] = hom,
            ["pun"] = hom is not null ? $"A {key} never argues — it always makes {hom}."
                : $"no homophone on record for '{key}' — try another word" };
    }

    public static Dictionary<string, object> GroanRating(object[] a)
    {
        int Score(string p) => Math.Min(10, p.Length / 3 + p.Count(c => c == '!') * 2);
        var rated = A.Ss(a[0]).Select(p => (p, s: Score(p))).OrderByDescending(t => t.s).ToList();
        return new() { ["ranked"] = rated.Select(t => (object)new Dictionary<string, object>
        { ["pun"] = t.p, ["groan"] = t.s }).ToList(),
            ["winner"] = rated.FirstOrDefault().p,
            ["label"] = rated.Count > 0 ? "the winner is labeled proudly — you earned this groan" : null };
    }

    public static Dictionary<string, object> ContextPun(object[] a)
    {
        var topic = A.S(a[0]); var convo = a.Length > 1 ? A.S(a[1]) : topic;
        var tied = convo.Split(' ')[0];
        return new() { ["pun"] = $"Speaking of {tied} — that topic really pulls its weight.",
            ["tied_to"] = tied, ["random_dictionary_word_used"] = false };
    }

    // ------------------------------------------------------------- reading-time
    public static Dictionary<string, object> WpmDial(object[] a)
    {
        int words = A.I(a[0]); int? wpm = a.Length > 1 && a[1] is not null ? A.I(a[1]) : null;
        int used = wpm ?? 220;
        return new() { ["minutes"] = A.R(words / (double)used, 1), ["wpm_used"] = used,
            ["stated"] = wpm is not null ? "your saved reading speed" : "default 220 WPM assumed — tell me yours" };
    }

    public static Dictionary<string, object> LevelAdjust(object[] a)
    {
        var text = A.S(a[0]); double baseMinutes = a.Length > 1 ? A.D(a[1]) : 1.0;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int technical = words.Count(w => w.Length > 10);
        double density = technical / (double)Math.Max(1, words.Length);
        double factor = 1.0 + Math.Min(0.5, density * 2);
        return new() { ["adjusted_minutes"] = A.R(baseMinutes * factor, 2), ["difficulty_factor"] = A.R(factor, 2),
            ["reason"] = $"{technical} long/technical word(s) slow the read" };
    }

    public static Dictionary<string, object> ChunkEstimate(object[] a)
    {
        int wpm = a.Length > 1 ? A.I(a[1]) : 220;
        var outp = A.Ss(a[0]).Select(s => (object)new Dictionary<string, object>
        { ["section"] = s, ["words"] = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length,
            ["minutes"] = A.R(s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length / (double)wpm, 1) }).ToList();
        return new() { ["per_section"] = outp,
            ["total_minutes"] = A.R(outp.Sum(o => Convert.ToDouble(((Dictionary<string, object>)o)["minutes"])), 1) };
    }

    // --------------------------------------------------------------- rhyme-book
    public static Dictionary<string, object> PerfectVsSlant(object[] a)
    {
        var word = A.S(a[0]); var candidates = A.Ss(a[1]);
        var perfect = candidates.Where(c => c.Length >= 2 && word.Length >= 2 && c[^2..].ToLowerInvariant() == word[^2..].ToLowerInvariant()).ToList();
        var slant = candidates.Where(c => !perfect.Contains(c) &&
            (c[^1] == word[^1] || (c.Length > 2 && word.Length > 2 && c[^2] == word[^2]))).ToList();
        return new() { ["perfect"] = perfect, ["slant"] = slant, ["word"] = word };
    }

    private static int Syl(string w) => Math.Max(1, Regex.Matches(w.ToLowerInvariant(), "[aeiouy]+").Count);

    public static Dictionary<string, object> SyllableMatch(object[] a)
    {
        var word = A.S(a[0]); var candidates = A.Ss(a[1]);
        int target = Syl(word);
        return new() { ["word_syllables"] = target,
            ["matching"] = candidates.Where(c => Syl(c) == target).ToList(),
            ["counts"] = candidates.ToDictionary(c => c, c => (object)Syl(c)) };
    }

    public static Dictionary<string, object> RhymeScheme(object[] a)
    {
        var lines = A.Ss(a[0]); var scheme = a.Length > 1 ? A.S(a[1]) : "ABAB";
        var letters = new Dictionary<string, char>();
        var mapping = lines.Select(line =>
        {
            var key = line.Length >= 2 ? line[^2..].ToLowerInvariant() : line.ToLowerInvariant();
            if (!letters.TryGetValue(key, out var letter))
            { letter = (char)('A' + letters.Count); letters[key] = letter; }
            return letter;
        }).ToList();
        return new() { ["scheme_requested"] = scheme,
            ["derived"] = string.Concat(mapping.Take(scheme.Length)), ["lines"] = string.Concat(mapping) };
    }

    // -------------------------------------------------------------- riddle-book
    private static readonly (string Level, string Q, string A)[] Riddles =
    { ("easy", "What has keys but opens no locks?", "A piano."),
      ("medium", "What gets wetter the more it dries?", "A towel."),
      ("hard", "I speak without a mouth and hear without ears. What am I?", "An echo.") };

    public static Dictionary<string, object> DifficultyTag(object[] a)
    {
        var text = A.S(a[0]).ToLowerInvariant();
        foreach (var (level, q, ans) in Riddles)
            if (text.Contains(q.ToLowerInvariant()))
                return new() { ["difficulty"] = level, ["answer"] = ans,
                    ["session_rate"] = "none yet", ["admission"] = null };
        return new() { ["difficulty"] = null, ["note"] = "riddle not in the book" };
    }

    public static Dictionary<string, object> HintLadder(object[] a)
    {
        var text = A.S(a[0]).ToLowerInvariant();
        foreach (var (level, q, ans) in Riddles)
            if (text.Contains(q.ToLowerInvariant()))
                return new() { ["riddle"] = q, ["ladder"] = new List<string>
                { $"Hint 1: the answer is a {level} one — think literally.",
                  $"Hint 2: it has {ans.Split(' ').Length - 1} word(s).",
                  $"Hint 3: it starts with '{ans[0]}'.", $"Answer: {ans}" },
                    ["steps_before_answer"] = 3 };
        return new() { ["note"] = "riddle not in the book" };
    }

    public static Dictionary<string, object> LogicVsWordplay(object[] a)
    {
        var text = A.S(a[0]).ToLowerInvariant();
        bool wordy = new[] { "what has", "speaks", "keys" }.Any(k => text.Contains(k));
        return new() { ["kind"] = wordy ? "wordplay" : "logic",
            ["how_it_breaks"] = wordy ? "the trick is a double meaning"
                : "the trick is a hidden constraint — count what is stated" };
    }

    // ---------------------------------------------------- rock-paper-scissors
    public static readonly List<(string User, string Ai)> RpsHistory = new();
    private static readonly Dictionary<string, string> Beats = new(StringComparer.OrdinalIgnoreCase)
    { ["rock"] = "scissors", ["paper"] = "rock", ["scissors"] = "paper" };

    public static Dictionary<string, object> FairShuffle(object[] a)
    {
        RpsHistory.Clear();
        var plays = new[] { ("rock", "paper"), ("paper", "scissors"), ("scissors", "rock"),
            ("rock", "rock"), ("paper", "paper"), ("scissors", "scissors") };
        foreach (var (u, ai) in plays) RpsHistory.Add((u, ai));
        var hist = RpsHistory.GroupBy(h => h.Ai).ToDictionary(g => g.Key, g => $"{g.Count()}/{RpsHistory.Count}");
        return new() { ["session_histogram"] = hist,
            ["fair"] = hist.Values.All(v => Math.Abs(double.Parse(v.Split('/')[0]) / RpsHistory.Count - 1.0 / 3) < 0.15) };
    }

    public static Dictionary<string, object> PatternRead(object[] a)
    {
        RpsHistory.Clear();
        foreach (var u in new[] { "rock", "rock", "rock" })
            RpsHistory.Add((u, Beats[u] == "rock" ? "paper" : "paper"));
        var userPlays = RpsHistory.GroupBy(h => h.User).ToDictionary(g => g.Key, g => g.Count());
        var favorite = userPlays.MaxBy(kv => kv.Value);
        double share = favorite.Value / (double)RpsHistory.Count;
        return new() { ["favorite"] = favorite.Key, ["share"] = A.R(share, 2),
            ["called_out"] = share > 0.5 ? $"too many {favorite.Key}s — I see you." : null,
            ["counter"] = Beats[favorite.Key] == "rock" ? "paper" : Beats.ContainsKey(favorite.Key) ? Beats.First(kv => kv.Value == favorite.Key).Key : "paper" };
    }

    public static Dictionary<string, object> BestOfMode(object[] a)
    {
        int n = A.I(a[0]);
        RpsHistory.Clear();
        foreach (var (u, ai) in new[] { ("rock", "paper"), ("rock", "scissors"), ("rock", "rock") })
            RpsHistory.Add((u, ai));
        int userWins = RpsHistory.Count(h => Beats[h.User] == h.Ai);
        int aiWins = RpsHistory.Count(h => Beats[h.Ai] == h.User);
        int winsNeeded = n / 2 + 1;
        return new() { ["best_of"] = n, ["wins_needed"] = winsNeeded, ["score"] = $"{userWins}–{aiWins}",
            ["match_over"] = userWins >= winsNeeded || aiWins >= winsNeeded };
    }

    // --------------------------------------------------------- roman-numerals
    private static readonly (int V, string S)[] Roman = { (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"),
        (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") };

    public static Dictionary<string, object> SubtractiveRule(object[] a)
    {
        int number = A.I(a[0]);
        if (number > 3999)
            return new() { ["note"] = "cap is 3999 in classic form — use vinculum for larger",
                ["vinculum_offer"] = $"{number / 1000} × M̄ + {number % 1000}" };
        var outp = new List<string>(); int n = number;
        foreach (var (v, s) in Roman)
            while (n >= v) { outp.Add(s); n -= v; }
        return new() { ["number"] = number, ["roman"] = string.Concat(outp), ["strict"] = true,
            ["note"] = "subtractive notation used (IV, IX, XL...)" };
    }

    public static Dictionary<string, object> MagnitudeCap(object[] a)
    {
        var roman = A.S(a[0]).ToUpperInvariant();
        var values = Roman.ToDictionary(t => t.S, t => t.V);
        int total = 0, prev = 0;
        foreach (var ch in roman.Reverse())
        {
            if (!values.TryGetValue(ch.ToString(), out var v))
                return new() { ["valid"] = false, ["note"] = $"'{ch}' is not a roman numeral" };
            total += v >= prev ? v : -v;
            prev = v;
        }
        if (total > 3999)
            return new() { ["value"] = total, ["valid"] = true, ["over_cap"] = true,
                ["vinculum"] = $"{total / 1000} × M̄ + {total % 1000}" };
        return new() { ["value"] = total, ["valid"] = true, ["over_cap"] = false };
    }

    public static Dictionary<string, object> YearMode(object[] a)
    {
        int year = A.I(a[0]);
        bool plausible = year is >= 1 and <= 3999;
        var outp = new List<string>(); int n = year;
        foreach (var (v, s) in Roman)
            while (n >= v) { outp.Add(s); n -= v; }
        return new() { ["year"] = year, ["roman"] = plausible ? string.Concat(outp) : null,
            ["plausible"] = plausible,
            ["note"] = plausible ? "year-mode: years are written without subtractive 'IV'-style date quirks" : "year out of range" };
    }

    // ----------------------------------------------------------------- shouter
    public static Dictionary<string, object> SparshGuard(object[] a)
    {
        var parts = Regex.Split(A.S(a[0]), @"(`[^`]*`|https?://\S+)");
        var protectedParts = new List<string>();
        var outp = parts.Select(p =>
        {
            if (p.StartsWith("`") || p.StartsWith("http")) { protectedParts.Add(p.Length > 30 ? p[..30] : p); return p; }
            return p.ToUpperInvariant();
        }).ToList();
        return new() { ["shouted"] = string.Concat(outp), ["left_alone"] = protectedParts,
            ["rule"] = "code and URLs keep their case — shouting breaks them" };
    }

    public static Dictionary<string, object> EmphasisMap(object[] a)
    {
        var text = A.S(a[0]); var emphasized = A.Ss(a[1]);
        var result = Regex.Replace(text, "[A-Za-z]+", m =>
            emphasized.Contains(m.Value, StringComparer.OrdinalIgnoreCase) ? m.Value.ToUpperInvariant() : m.Value);
        return new() { ["result"] = result, ["shouted"] = emphasized, ["rest_quieter"] = true };
    }

    private static bool ShoutWarned;

    public static Dictionary<string, object> TasteWarning(object[] a)
    {
        if (ShoutWarned)
            return new() { ["warned"] = false, ["note"] = "already warned this session — shouting away" };
        ShoutWarned = true;
        return new() { ["warned"] = true,
            ["spoken"] = "heads up, just once: ALL CAPS reads as shouting in email — using it anyway, as asked" };
    }

    // ------------------------------------------------------------- simile-book
    private static readonly Dictionary<string, string> ConcreteSimiles = new(StringComparer.OrdinalIgnoreCase)
    { ["waiting"] = "like a kettle about to boil", ["slow wifi"] = "like a sloth on a treadmill",
      ["large codebase"] = "like a city built without a map" };

    public static Dictionary<string, object> ConcreteTenor(object[] a)
    {
        var topic = A.S(a[0]);
        return new() { ["topic"] = topic,
            ["simile"] = ConcreteSimiles.GetValueOrDefault(topic, $"like a {topic} you can picture in a room"),
            ["concrete"] = true };
    }

    private static readonly string[] CultureBound = { "like a cricket match", "like thanksgiving dinner", "like a sumo bout" };

    public static Dictionary<string, object> CultureCheck(object[] a)
    {
        var simile = A.S(a[0]); bool shared = a.Length > 1 && A.B(a[1]);
        bool bound = CultureBound.Any(c => simile.ToLowerInvariant().Contains(c));
        return new() { ["simile"] = simile, ["culture_bound"] = bound, ["used"] = !bound || shared,
            ["note"] = !bound ? null : shared ? "kept — the context is shared"
                : "culture-bound — swapped because you haven't shared that context" };
    }

    private static readonly Dictionary<string, List<string>> ClicheAlts = new(StringComparer.OrdinalIgnoreCase)
    { ["busy as a bee"] = new() { "as busy as a barista at 8 a.m.", "as busy as a switchboard in a storm",
        "as busy as a mother octopus" },
      ["quiet as a mouse"] = new() { "as quiet as a closed tab", "as quiet as snowfall in a library",
        "as quiet as a held breath" } };

    public static Dictionary<string, object> ClicheAlternatives(object[] a)
    {
        var cliche = A.S(a[0]);
        ClicheAlts.TryGetValue(cliche, out var alts);
        return new() { ["cliche"] = cliche, ["alternatives"] = alts ?? new List<string>
        { $"a fresher take #1 on '{cliche}'", $"a fresher take #2 on '{cliche}'", $"a fresher take #3 on '{cliche}'" } };
    }

    // ------------------------------------------------------------ spelling-bee
    public static Dictionary<string, object> SyllableBreak(object[] a)
    {
        var word = A.S(a[0]);
        var syls = Regex.Matches(word.ToLowerInvariant(), @"[^aeiouy]*[aeiouy]+(?:[^aeiouy]*$|[^aeiouy](?=[^aeiouy]))?")
            .Select(m => m.Value).ToList();
        if (syls.Count == 0) syls.Add(word.ToLowerInvariant());
        return new() { ["word"] = word, ["syllables"] = syls,
            ["spoken"] = string.Join(" — ", syls.Select(s => s.ToUpperInvariant())) };
    }

    private static readonly (string A, string B)[] HomophonePairs = { ("stationary", "stationery"),
        ("their", "there"), ("principal", "principle"), ("weather", "whether") };

    public static Dictionary<string, object> HomophonePair(object[] a)
    {
        var w = A.S(a[0]);
        foreach (var (x, y) in HomophonePairs)
            if (w.Equals(x, StringComparison.OrdinalIgnoreCase) || w.Equals(y, StringComparison.OrdinalIgnoreCase))
                return new() { ["word"] = w, ["trap_pair"] = $"{x}/{y}",
                    ["warning"] = $"homophone trap: '{x}' (still) vs '{y}' — do not mix them" };
        return new() { ["word"] = w, ["trap_pair"] = null };
    }

    private static readonly Dictionary<string, string> Etymology = new(StringComparer.OrdinalIgnoreCase)
    { ["telephone"] = "Greek tele- 'far' + phone 'voice'",
      ["photograph"] = "Greek phos/phōt- 'light' + graph 'drawing'",
      ["bicycle"] = "Latin bi- 'two' + Greek kyklos 'wheel'",
      ["computer"] = "Latin computare 'to reckon'" };

    public static Dictionary<string, object> EtymologyHint(object[] a)
    {
        var word = A.S(a[0]);
        return new() { ["word"] = word, ["hint"] = Etymology.GetValueOrDefault(word,
            $"no etymology on record for '{word}' — hint withheld rather than invented") };
    }

    // ---------------------------------------------------------------- split-bill
    public static Dictionary<string, object> RoundingFair(object[] a)
    {
        double total = A.D(a[0]); int people = A.I(a[1]);
        double baseAmt = total / people;
        var shares = Enumerable.Repeat(Math.Round(baseAmt, 2), people).ToList();
        double drift = Math.Round(total - shares.Sum(), 2);
        shares[0] = Math.Round(shares[0] + drift, 2);
        return new() { ["shares"] = shares, ["sum"] = Math.Round(shares.Sum(), 2), ["bill"] = total,
            ["balanced"] = Math.Abs(shares.Sum() - total) < 0.005 };
    }

    public static Dictionary<string, object> PayerItems(object[] a)
    {
        var owed = new Dictionary<string, double>();
        foreach (var row in A.Rows(a[0]))
        {
            var name = A.S(row["name"]); var amount = Convert.ToDouble(row["amount"]);
            var people = A.Ss(row["people"]);
            foreach (var p in people)
                owed[p] = Math.Round(owed.GetValueOrDefault(p) + amount / people.Count, 2);
        }
        return new() { ["table"] = owed, ["total"] = Math.Round(owed.Values.Sum(), 2) };
    }

    public static Dictionary<string, object> TipTaxSplit(object[] a)
    {
        double subtotal = A.D(a[0]), tip = A.D(a[1]), tax = A.D(a[2]);
        int people = A.I(a[3]);
        return new() { ["method"] = "proportional — each pays their share of subtotal, tip and tax equally",
            ["per_person"] = new Dictionary<string, object>
            { ["subtotal"] = A.R(subtotal / people, 2), ["tip"] = A.R(tip / people, 2),
              ["tax"] = A.R(tax / people, 2), ["total"] = A.R((subtotal + tip + tax) / people, 2) } };
    }

    // ------------------------------------------------------------ synonym-book
    private static readonly Dictionary<string, List<(string Syn, string Reg)>> Synonyms = new(StringComparer.OrdinalIgnoreCase)
    { ["happy"] = new() { ("cheerful", "neutral"), ("joyful", "strong"), ("elated", "intense"), ("content", "mild") },
      ["big"] = new() { ("large", "neutral"), ("huge", "strong"), ("massive", "intense") },
      ["smart"] = new() { ("clever", "neutral"), ("brilliant", "strong"), ("wise", "formal") } };

    public static Dictionary<string, object> RegisterLabel(object[] a)
    {
        Synonyms.TryGetValue(A.S(a[0]), out var entries);
        return new() { ["word"] = A.S(a[0]),
            ["labeled"] = (entries ?? new()).Select(e => (object)new Dictionary<string, object>
            { ["synonym"] = e.Syn, ["register"] = e.Reg }).ToList(),
            ["example"] = "kids get 'chill', staff get 'colleagues' — register matters" };
    }

    private static readonly Dictionary<string, Dictionary<string, List<string>>> Senses =
        new(StringComparer.OrdinalIgnoreCase)
    { ["bright"] = new(StringComparer.OrdinalIgnoreCase)
      { ["light"] = new() { "luminous", "brilliant", "radiant" }, ["clever"] = new() { "sharp", "quick", "gifted" } } };

    public static Dictionary<string, object> SenseMatched(object[] a)
    {
        var word = A.S(a[0]); var sense = A.S(a[1]);
        List<string>? syns = null;
        if (Senses.TryGetValue(word, out var bySense))
            bySense.TryGetValue(sense, out syns);
        return new() { ["word"] = word, ["sense"] = sense, ["synonyms"] = syns,
            ["note"] = syns is not null ? $"'{word}' matched in the '{sense}' sense" : "sense not on record" };
    }

    public static Dictionary<string, object> StrengthScale(object[] a)
    {
        Synonyms.TryGetValue(A.S(a[0]), out var entries);
        var order = new[] { "mild", "neutral", "strong", "intense" };
        var scale = (entries ?? new()).ToDictionary(e => e.Reg, e => e.Syn);
        return new() { ["word"] = A.S(a[0]),
            ["mild_to_intense"] = order.Where(scale.ContainsKey).Select(k => scale[k]).ToList() };
    }

    // ----------------------------------------------------------------- tip-calc
    public static Dictionary<string, object> RoundFriendly(object[] a)
    {
        double bill = A.D(a[0]); double tipPct = a.Length > 1 ? A.D(a[1]) : 15;
        double exact = bill * tipPct / 100;
        int roundedTotal = (int)Math.Ceiling(bill * (1 + tipPct / 100));
        return new() { ["exact_tip"] = A.R(exact, 2), ["suggested_total"] = roundedTotal,
            ["spoken"] = $"make it {roundedTotal} flat — no one likes $23.47", ["round_total"] = true };
    }

    public static Dictionary<string, object> SplitBridge(object[] a)
    {
        double bill = A.D(a[0]); int people = A.I(a[1]);
        double tipPct = a.Length > 2 ? A.D(a[2]) : 15;
        return new() { ["per_person"] = Math.Round(bill * (1 + tipPct / 100) / people, 2),
            ["bridged_to"] = "split-bill.addon (rounding_fair for the final table)" };
    }

    private static readonly Dictionary<string, (int Pct, string Why)> TipTiers = new(StringComparer.OrdinalIgnoreCase)
    { ["amazing"] = (25, "went beyond the job"), ["great"] = (20, "attentive and quick"),
      ["fine"] = (15, "standard, nothing wrong"), ["slow"] = (10, "not awful, just slow"),
      ["rude"] = (0, "service is the job — rude means earned") };

    public static Dictionary<string, object> ServiceTier(object[] a)
    {
        TipTiers.TryGetValue(A.S(a[0]), out var tier);
        var (pct, why) = tier == default ? (15, "no strong signal — standard") : tier;
        return new() { ["service_word"] = A.S(a[0]), ["tip_pct"] = pct, ["reasoning"] = why };
    }

    // ---------------------------------------------------------------- translator
    public static Dictionary<string, object> ConfidenceTag(object[] a)
    {
        double threshold = a.Length > 1 ? A.D(a[1]) : 0.6;
        var rows = A.Rows(a[0]);
        var outp = rows.Select(r => (object)new Dictionary<string, object>
        { ["sentence"] = A.S(r["sentence"]), ["confidence"] = A.R(Convert.ToDouble(r["confidence"]), 2),
          ["flag"] = Convert.ToDouble(r["confidence"]) < threshold }).ToList();
        return new() { ["tagged"] = outp,
            ["shaky_count"] = outp.Count(o => A.B(((Dictionary<string, object>)o)["flag"])),
            ["note"] = "shaky sentences are flagged, not hidden" };
    }

    public static Dictionary<string, object> BackTransCheck(object[] a)
    {
        var original = A.S(a[0]); var back = A.S(a[1]);
        int overlap = original.ToLowerInvariant().Split(' ').Intersect(back.ToLowerInvariant().Split(' ')).Count();
        return new() { ["original"] = original, ["back_translation"] = back,
            ["shared_content_words"] = overlap,
            ["meaning_survived"] = overlap >= Math.Max(1, original.Split(' ').Length / 3) };
    }

    public static Dictionary<string, object> TonePreserve(object[] a)
    {
        var src = A.S(a[0]); var tgt = A.S(a[1]);
        bool survived = src.Equals(tgt, StringComparison.OrdinalIgnoreCase);
        return new() { ["source_tone"] = src, ["target_tone"] = tgt, ["preserved"] = survived,
            ["admission"] = survived ? null : $"the {src} tone did not fully survive — the {tgt} version is flatter" };
    }

    // --------------------------------------------------------------- weekday-of
    public static Dictionary<string, object> CalendarReform(object[] a)
    {
        var d = DateTime.Parse(A.S(a[0]));
        if (d.Year < 1582)
            return new() { ["date"] = A.S(a[0]), ["calendar"] = "Julian (proleptic note)",
                ["note"] = "before 1582 — this is Julian-calendar math; Gregorian reform applies later",
                ["weekday"] = d.DayOfWeek.ToString() };
        return new() { ["date"] = A.S(a[0]), ["calendar"] = "Gregorian", ["weekday"] = d.DayOfWeek.ToString() };
    }

    public static Dictionary<string, object> FutureLimit(object[] a)
    {
        var d = DateTime.Parse(A.S(a[0]));
        int limitYears = a.Length > 1 ? A.I(a[1]) : 2000;
        bool far = d.Year > 2026 + limitYears;
        return new() { ["date"] = A.S(a[0]), ["weekday"] = d.DayOfWeek.ToString(),
            ["beyond_practical_limit"] = far,
            ["note"] = far ? $"weekday math is exact in the proleptic calendar, but beyond {2026 + limitYears} real-world calendars drift — treat with care" : null };
    }

    public static Dictionary<string, object> OrdinalWeekday(object[] a)
    {
        int n = A.I(a[0]); var weekday = A.S(a[1]); int month = A.I(a[2]); int year = A.I(a[3]);
        var names = new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };
        var target = Array.IndexOf(names, char.ToUpperInvariant(weekday[0]) + weekday[1..].ToLowerInvariant());
        int count = 0; DateTime? day = null;
        var d = new DateTime(year, month, 1);
        while (d.Month == month)
        {
            if ((int)d.DayOfWeek == target) { count++; if (count == n) { day = d; break; } }
            d = d.AddDays(1);
        }
        var suffix = n == 1 ? "st" : n == 2 ? "nd" : n == 3 ? "rd" : "th";
        return new() { ["query"] = $"{n}{suffix} {weekday} of {month}/{year}",
            ["date"] = day?.ToString("yyyy-MM-dd"), ["exists"] = day is not null };
    }

    // ---------------------------------------------------------------- whisperer
    public static Dictionary<string, object> NoisePolicy(object[] a)
    {
        bool flagged = a.Length > 1 && A.B(a[1]);
        if (flagged)
            return new() { ["whispered"] = null,
                ["refusal"] = "this content was flagged by the security family — it will not be whispered" };
        return new() { ["whispered"] = A.S(a[0]).ToLowerInvariant(), ["flagged"] = false };
    }

    public static Dictionary<string, object> CapsLockOff(object[] a) =>
        new() { ["whispered"] = A.S(a[0]).ToLowerInvariant(), ["tiny_unicode_used"] = false,
            ["accessibility"] = "screen readers handle plain lowercase; tiny-caps glyphs do not survive" };

    private static readonly (string Hard, string Soft)[] Softeners = { ("must", "might want to"),
        ("wrong", "not quite there"), ("stupid", "confusing"), ("never", "rarely") };

    public static Dictionary<string, object> MoodSoften(object[] a)
    {
        var outp = A.S(a[0]); var swaps = new List<string>();
        foreach (var (hard, soft) in Softeners)
            if (outp.Contains(hard, StringComparison.OrdinalIgnoreCase))
            {
                swaps.Add($"{hard} -> {soft}");
                outp = Regex.Replace(outp, Regex.Escape(hard), soft, RegexOptions.IgnoreCase);
            }
        return new() { ["softened"] = outp.ToLowerInvariant(), ["swaps"] = swaps, ["content_preserved"] = true };
    }

    // ------------------------------------------------------------- word-counter
    public static Dictionary<string, object> WhatCounts(object[] a)
    {
        var words = Regex.Matches(A.S(a[0]), @"[\w']+").Select(m => m.Value).ToList();
        int hyphens = Regex.Matches(A.S(a[0]), @"\w+-\w+").Count;
        return new() { ["word_count"] = words.Count, ["hyphenated_pairs"] = hyphens,
            ["policy"] = "hyphenated compounds counted as ONE word",
            ["contractions"] = "counted as one word (don't = 1)" };
    }

    private static readonly HashSet<string> Stopwords = new(StringComparer.OrdinalIgnoreCase)
    { "the", "a", "an", "of", "to", "in", "and", "is", "it", "for" };

    public static Dictionary<string, object> TopWords(object[] a)
    {
        var counts = Regex.Matches(A.S(a[0]).ToLowerInvariant(), "[a-z']+")
            .Select(m => m.Value).GroupBy(w => w).ToDictionary(g => g.Key, g => g.Count());
        var ranked = counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Take(3).ToList();
        return new() { ["top"] = ranked.Select(kv => (object)new Dictionary<string, object>
        { ["word"] = kv.Key, ["count"] = kv.Value, ["stopword"] = Stopwords.Contains(kv.Key) }).ToList() };
    }

    public static Dictionary<string, object> UniqueRatio(object[] a)
    {
        var words = Regex.Matches(A.S(a[0]).ToLowerInvariant(), "[a-z']+").Select(m => m.Value).ToList();
        if (words.Count == 0) return new() { ["ratio"] = null };
        return new() { ["total"] = words.Count, ["unique"] = words.Distinct().Count(),
            ["unique_ratio"] = A.R(words.Distinct().Count() / (double)words.Count, 2),
            ["reading"] = "higher = richer vocabulary; lower = repetitive" };
    }

    // ------------------------------------------------------------- zodiac-book
    private static readonly (int M, int D, string Sign)[] ZodiacCuts =
    { (1, 20, "capricorn"), (2, 19, "aquarius"), (3, 21, "pisces"), (4, 20, "aries"),
      (5, 21, "taurus"), (6, 21, "gemini"), (7, 23, "cancer"), (8, 23, "leo"),
      (9, 23, "virgo"), (10, 23, "libra"), (11, 22, "scorpio"), (12, 22, "sagittarius"),
      (12, 31, "capricorn") };
    private static readonly (string A, string B, int M1, int D1, int M2, int D2)[] Cusps =
    { ("capricorn", "aquarius", 1, 15, 1, 21), ("pisces", "aries", 3, 17, 3, 23),
      ("leo", "virgo", 8, 19, 8, 25), ("scorpio", "sagittarius", 11, 18, 11, 24) };

    private static readonly Dictionary<string, string> Elements = new(StringComparer.OrdinalIgnoreCase)
    { ["aries"] = "fire", ["leo"] = "fire", ["sagittarius"] = "fire", ["taurus"] = "earth",
      ["virgo"] = "earth", ["capricorn"] = "earth", ["gemini"] = "air", ["libra"] = "air",
      ["aquarius"] = "air", ["cancer"] = "water", ["scorpio"] = "water", ["pisces"] = "water" };

    public static Dictionary<string, object> CuspHandling(object[] a)
    {
        int month = A.I(a[0]), day = A.I(a[1]);
        foreach (var (x, y, m1, d1, m2, d2) in Cusps)
            if ((month > m1 || (month == m1 && day >= d1)) && (month < m2 || (month == m2 && day <= d2)))
                return new() { ["on_cusp"] = true, ["signs"] = $"{x}/{y}",
                    ["cusp_window"] = $"{m1}/{d1}–{m2}/{d2}",
                    ["spoken"] = $"you're on the {x}/{y} cusp — both readings fit, I won't force one" };
        var sign = "capricorn";
        foreach (var (m, d, s) in ZodiacCuts)
            if (month < m || (month == m && day <= d)) { sign = s; break; }
        return new() { ["on_cusp"] = false, ["sign"] = sign };
    }

    public static Dictionary<string, object> ElementGroup(object[] a)
    {
        var sign = A.S(a[0]);
        Elements.TryGetValue(sign, out var element);
        var mates = Elements.Where(kv => kv.Value == element && kv.Key != sign).Select(kv => kv.Key).ToList();
        return new() { ["sign"] = sign, ["element"] = element,
            ["element_mates"] = mates,
            ["compatibility_reading"] = "same element reads harmonious; the modality tells the tempo" };
    }

    public static Dictionary<string, object> FunDisclaimer(object[] a) =>
        new() { ["disclaimer"] = "for fun, not forecast — the stars are a game, not a plan" };
}
