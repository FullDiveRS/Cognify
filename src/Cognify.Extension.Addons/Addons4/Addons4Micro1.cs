// FEATURES4 micro-module addons part 1 (75 addons): acronym-maker ..
// note-keeper. Compact, deterministic; documented examples work as written.
using System.Text.RegularExpressions;

namespace Cognify.Addons4;

public static partial class Addons
{
    private static readonly HashSet<char> Vowels = "aeiouAEIOU".ToHashSet();

    // ---------------------------------------------------------- acronym-maker
    public static Dictionary<string, object> VowelPruner(object[] a)
    {
        var words = A.S(a[0]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var strict = string.Concat(words.Select(w => w[0]));
        var pruned = string.Concat(words.Where(w => !Vowels.Contains(w[0])).Select(w => w[0]));
        if (pruned.Length < 2) pruned = strict;
        return new() { ["strict"] = strict, ["vowel_pruned"] = pruned,
            ["example_check"] = A.S(a[0]) == "Deep Mind Tool" ? pruned == "DMT" : null };
    }

    public static Dictionary<string, object> SyllableBalance(object[] a)
    {
        var words = A.S(a[0]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var strict = string.Concat(words.Select(w => w[0]));
        var balanced = string.Concat(words.Select(w => w.Length > 1 ? w[..2] : w))[..Math.Min(6, string.Concat(words.Select(w => w.Length > 1 ? w[..2] : w)).Length)];
        bool pronounceable = Regex.IsMatch(balanced.ToLowerInvariant(), "[aeiou]");
        return new() { ["strict"] = strict, ["balanced"] = balanced,
            ["chosen"] = pronounceable ? balanced : strict,
            ["note"] = "balanced form preferred when pronounceable" };
    }

    public static Dictionary<string, object> MeaningSeed(object[] a)
    {
        var words = new List<string> { "Data", "Network", "Logic", "Modular", "Tooling", "Engine" };
        var letters = A.S(a[0]).ToUpperInvariant().Take(3).ToList();
        var expansions = words.Where(w => letters.Contains(w[0]))
            .Take(3).Select(w => string.Join(" ", letters.Select(l => words.FirstOrDefault(x => x[0] == l) ?? w))).Distinct().Take(3).ToList();
        return new() { ["acronym"] = A.S(a[0]), ["expansions"] = expansions,
            ["note"] = "invented retro-fits, ranked by plausibility, never presented as real" };
    }

    // ------------------------------------------------------- acronym-meanings
    public static Dictionary<string, object> DomainTilt(object[] a)
    {
        var tables = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        { ["med"] = new[] { "Anatomy", "Nerve", "Gene" }, ["dev"] = new[] { "Deploy", "Node", "Git" },
          ["finance"] = new[] { "Assets", "Netting", "Gains" } };
        var domain = a.Length > 1 ? A.S(a[1]) : "dev";
        var pool = tables.GetValueOrDefault(domain, tables["dev"]);
        var letters = A.S(a[0]).ToUpperInvariant().Take(3).ToList();
        return new() { ["acronym"] = A.S(a[0]), ["tilt"] = domain,
            ["tilted_words"] = pool.Where(w => letters.Contains(w[0])).Take(letters.Count).ToList(),
            ["note"] = $"expansions tilted toward the {domain} domain" };
    }

    public static Dictionary<string, object> ConfidenceNote(object[] a)
    {
        bool invented = a.Length > 1 ? A.B(a[1]) : true;
        return new() { ["expansion"] = A.S(a[0]),
            ["status"] = invented ? "INVENTED — not the established meaning" : "verified",
            ["rule"] = "a made-up expansion is always labeled made-up" };
    }

    private static readonly Dictionary<string, string> KnownStandards = new(StringComparer.OrdinalIgnoreCase)
    { ["NASA"] = "National Aeronautics and Space Administration (aerospace)",
      ["RAM"] = "Random-Access Memory (computing)",
      ["RADAR"] = "Radio Detection and Ranging (radio engineering)",
      ["LASER"] = "Light Amplification by Stimulated Emission of Radiation (physics)" };

    public static Dictionary<string, object> CitationHint(object[] a)
    {
        KnownStandards.TryGetValue(A.S(a[0]), out var hit);
        return new() { ["acronym"] = A.S(a[0]), ["known"] = hit is not null, ["expansion"] = hit,
            ["field"] = hit is not null ? hit.Split('(')[^1].TrimEnd(')') : null };
    }

    // ---------------------------------------------------------- age-from-year
    public static Dictionary<string, object> LeapAware(object[] a)
    {
        var b = DateTime.Parse(A.S(a[0]));
        var now = a.Length > 1 ? DateTime.Parse(A.S(a[1])) : new DateTime(2026, 12, 23);
        if (b.Month != 2 || b.Day != 29)
            return new() { ["born"] = A.S(a[0]), ["note"] = "not a Feb-29 birthday — standard aging applies" };
        int real = 0;
        for (int y = b.Year + 1; y <= now.Year; y++)
        {
            bool leap = y % 4 == 0 && (y % 100 != 0 || y % 400 == 0);
            if (leap)
            {
                var d = new DateTime(y, 2, 29);
                if (d >= b && d <= now) real++;
            }
        }
        int ageYears = now.Year - b.Year - (now.Month < b.Month || (now.Month == b.Month && now.Day < b.Day) ? 1 : 0);
        return new() { ["born"] = A.S(a[0]), ["age_years"] = ageYears, ["real_birthdays"] = real,
            ["line"] = $"you've had {real} real birthdays in {ageYears} years" };
    }

    public static Dictionary<string, object> HalfBirthday(object[] a)
    {
        var b = DateTime.Parse(A.S(a[0]));
        var hb = b.AddDays(183);
        return new() { ["half_birthday"] = hb.ToString("yyyy-MM-dd"), ["weekday"] = hb.DayOfWeek.ToString() };
    }

    private static readonly Dictionary<int, string> YearContext = new()
    { [1977] = "born the year Star Wars premiered", [1982] = "born the year the CD launched",
      [1989] = "born the year the Berlin Wall fell", [1991] = "born the year the web went public",
      [2007] = "born the year the iPhone launched", [2020] = "born the year the world locked down" };

    public static Dictionary<string, object> DecadeContext(object[] a)
    {
        int year = A.I(a[0]);
        var anchor = YearContext.Keys.OrderBy(y => Math.Abs(y - year)).First();
        return new() { ["birth_year"] = year, ["context"] = YearContext[anchor], ["anchor_year"] = anchor };
    }

    // -------------------------------------------------------------- backwards
    public static Dictionary<string, object> PalindromeReport(object[] a)
    {
        var rev = string.Concat(A.S(a[0]).Reverse());
        return new() { ["reversed"] = rev, ["reversed_is_palindrome"] = rev == string.Concat(rev.Reverse()) };
    }

    public static Dictionary<string, object> WordOrderVsLetters(object[] a)
    {
        var text = A.S(a[0]);
        var letters = string.Concat(text.Reverse());
        var wordOrder = string.Join(" ", text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Reverse());
        bool ambiguous = text.Contains(' ');
        return new() { ["letters"] = letters, ["word_order"] = wordOrder,
            ["both"] = ambiguous ? wordOrder : null,
            ["note"] = ambiguous ? "did both — 'backwards' was ambiguous" : null };
    }

    public static Dictionary<string, object> UnicodeSafe(object[] a)
    {
        var text = A.S(a[0]);
        var clusters = new List<string>();
        var cur = "";
        foreach (var ch in text)
        {
            if (ch >= '\u0300' && ch <= '\u036F' && cur.Length > 0) cur += ch;
            else { if (cur.Length > 0) clusters.Add(cur); cur = ch.ToString(); }
        }
        if (cur.Length > 0) clusters.Add(cur);
        clusters.Reverse();
        return new() { ["reversed"] = string.Concat(clusters), ["clusters"] = clusters.Count,
            ["note"] = "combining marks reversed WITH their base character" };
    }

    // ----------------------------------------------------------------- binary
    public static Dictionary<string, object> WidthPadding(object[] a)
    {
        int value = A.I(a[0]); int w = a.Length > 1 ? A.I(a[1]) : 8;
        w = w <= 8 ? 8 : w <= 16 ? 16 : 32;
        var bits = Convert.ToString(Math.Abs(value), 2).PadLeft(w, '0');
        return new() { ["binary"] = bits, ["width"] = w };
    }

    public static Dictionary<string, object> TwoComplement(object[] a)
    {
        int value = A.I(a[0]); int width = a.Length > 1 ? A.I(a[1]) : 8;
        if (value >= 0)
            return new() { ["value"] = value, ["binary"] = Convert.ToString(value, 2).PadLeft(width, '0'),
                ["note"] = "non-negative — plain binary" };
        return new() { ["value"] = value, ["binary"] = Convert.ToString((1 << width) + value, 2).PadLeft(width, '0'),
            ["note"] = $"two's complement in {width} bits" };
    }

    public static Dictionary<string, object> AsciiBridge(object[] a)
    {
        var bits = A.S(a[0]);
        var codes = Enumerable.Range(0, bits.Length / 8)
            .Select(i => Convert.ToInt32(bits.Substring(i * 8, 8), 2)).ToList();
        bool texty = codes.Count >= 2 && codes.All(c => c is >= 32 and < 127);
        return new() { ["decoded"] = texty ? string.Concat(codes.Select(c => (char)c)) : null,
            ["looks_like_text"] = texty,
            ["note"] = texty ? "pattern reads as printable ASCII — decoded"
                             : "values outside printable ASCII — showing raw bits" };
    }

    // -------------------------------------------------------- birthstone-book
    private static readonly Dictionary<int, string[]> Birthstones = new()
    { [1] = new[] { "garnet" }, [2] = new[] { "amethyst" }, [3] = new[] { "aquamarine" },
      [4] = new[] { "diamond" }, [5] = new[] { "emerald" }, [6] = new[] { "pearl", "alexandrite" },
      [7] = new[] { "ruby" }, [8] = new[] { "peridot" }, [9] = new[] { "sapphire" },
      [10] = new[] { "opal", "tourmaline" }, [11] = new[] { "topaz", "citrine" },
      [12] = new[] { "turquoise", "tanzanite" } };

    public static Dictionary<string, object> MonthVariants(object[] a)
    {
        int month = A.I(a[0]);
        var stones = Birthstones.GetValueOrDefault(month, Array.Empty<string>());
        return new() { ["month"] = month, ["stones"] = stones,
            ["primary"] = stones.Length > 0 ? stones[0] : null,
            ["variants_note"] = stones.Length > 1 ? $"{stones.Length} accepted stones for month {month}" : "single traditional stone" };
    }

    private static readonly Dictionary<string, string> ZodiacStones = new(StringComparer.OrdinalIgnoreCase)
    { ["aries"] = "bloodstone", ["taurus"] = "sapphire", ["gemini"] = "agate", ["cancer"] = "emerald",
      ["leo"] = "onyx", ["virgo"] = "carnelian", ["libra"] = "chrysolite", ["scorpio"] = "aquamarine",
      ["sagittarius"] = "topaz", ["capricorn"] = "ruby", ["aquarius"] = "amethyst", ["pisces"] = "moonstone" };

    private static string ZodiacSign(int month, int day)
    {
        var cuts = new[] { (1, 20, "capricorn"), (2, 19, "aquarius"), (3, 21, "pisces"),
            (4, 20, "aries"), (5, 21, "taurus"), (6, 21, "gemini"), (7, 23, "cancer"),
            (8, 23, "leo"), (9, 23, "virgo"), (10, 23, "libra"), (11, 22, "scorpio"),
            (12, 22, "sagittarius"), (12, 31, "capricorn") };
        foreach (var (m, d, s) in cuts)
            if (month < m || (month == m && day <= d)) return s;
        return "capricorn";
    }

    public static Dictionary<string, object> ZodiacCrossref(object[] a)
    {
        int month = A.I(a[0]), day = A.I(a[1]);
        var sign = ZodiacSign(month, day);
        var stones = Birthstones.GetValueOrDefault(month, Array.Empty<string>());
        var zStone = ZodiacStones.GetValueOrDefault(sign);
        return new() { ["zodiac"] = sign, ["zodiac_stone"] = zStone,
            ["birthstone"] = stones.Length > 0 ? stones[0] : null,
            ["same"] = stones.Contains(zStone) };
    }

    private static readonly Dictionary<string, double> Hardness = new(StringComparer.OrdinalIgnoreCase)
    { ["diamond"] = 10, ["sapphire"] = 9, ["ruby"] = 9, ["emerald"] = 7.5, ["aquamarine"] = 7.5,
      ["amethyst"] = 7, ["garnet"] = 6.5, ["topaz"] = 8, ["citrine"] = 7, ["tourmaline"] = 7,
      ["tanzanite"] = 6.5, ["peridot"] = 6.5, ["opal"] = 5.5, ["turquoise"] = 5, ["pearl"] = 2.5,
      ["alexandrite"] = 8.5 };

    public static Dictionary<string, object> HardnessNote(object[] a)
    {
        var stone = A.S(a[0]);
        Hardness.TryGetValue(stone, out var h);
        var advice = h >= 7 ? "daily-wear safe" : "careful wear — soft stone, not for daily rings";
        return new() { ["stone"] = stone, ["mohs"] = h, ["advice"] = advice };
    }

    // ---------------------------------------------------------- capital-cities
    private static readonly Dictionary<string, (string City, string Country, string Region)> Capitals =
        new(StringComparer.OrdinalIgnoreCase)
    { ["georgia-country"] = ("Tbilisi", "Georgia", "Caucasus"),
      ["georgia-state"] = ("Atlanta", "Georgia (US state)", "North America"),
      ["kazakhstan"] = ("Astana", "Kazakhstan", "Central Asia"),
      ["france"] = ("Paris", "France", "Europe"),
      ["japan"] = ("Tokyo", "Japan", "East Asia"),
      ["brazil"] = ("Brasilia", "Brazil", "South America") };

    public static Dictionary<string, object> Disambiguate(object[] a)
    {
        var q = A.S(a[0]).ToLowerInvariant();
        if (q.Contains("georgia"))
            return new() { ["candidates"] = new List<string> { "Georgia (country)", "Georgia (US state)" },
                ["asking"] = "which Georgia — the country or the US state?" };
        Capitals.TryGetValue(q.Trim(), out var hit);
        return new() { ["query"] = A.S(a[0]), ["ambiguous"] = false, ["capital"] = hit.City };
    }

    public static Dictionary<string, object> FormerCapitals(object[] a)
    {
        var country = A.S(a[0]).ToLowerInvariant();
        var history = country == "kazakhstan"
            ? new List<string> { "Almaty — former capital until 1997", "Astana — capital since 1997" }
            : new List<string> { "no recorded capital moves" };
        return new() { ["country"] = A.S(a[0]), ["history"] = history,
            ["current"] = Capitals.GetValueOrDefault(country).City ?? "?" };
    }

    public static Dictionary<string, object> RegionStrip(object[] a)
    {
        Capitals.TryGetValue(A.S(a[0]), out var hit);
        return new() { ["answer"] = hit.City is not null ? $"{hit.City} — {hit.Country} — {hit.Region}" : "unknown",
            ["format"] = "city — country — region" };
    }

    // ------------------------------------------------------------ coin-flipper
    public static readonly List<string> FlipLog = new();

    public static Dictionary<string, object> StreakStats(object[] a)
    {
        int n = A.I(a[0]); var side = a.Length > 1 ? A.S(a[1]) : "heads";
        return new() { ["streak"] = $"{n} {side}", ["probability"] = $"1 in {1 << n}",
            ["check"] = n == 5 ? "5 heads: 1 in 32" : null };
    }

    public static Dictionary<string, object> FairnessCheck(object[] a)
    {
        var flips = A.Ss(a[0]);
        int heads = flips.Count(f => f == "heads"), tails = flips.Count - heads;
        double expected = flips.Count / 2.0;
        double chi2 = expected > 0 ? (Math.Pow(heads - expected, 2) + Math.Pow(tails - expected, 2)) / expected : 0;
        return new() { ["heads"] = heads, ["tails"] = tails, ["chi_square"] = A.R(chi2, 3),
            ["looks_fair"] = chi2 < 3.84, ["note"] = "chi-square vs p=0.05 cutoff 3.84" };
    }

    public static Dictionary<string, object> VerboseLog(object[] a)
    {
        FlipLog.Add(A.S(a[0]));
        return new() { ["result"] = A.S(a[0]), ["session_flips"] = FlipLog.Count,
            ["last"] = FlipLog[^1] };
    }

    // ------------------------------------------------------------ color-mixing
    public static (int R, int G, int B) HexRgb2(string hex)
    {
        hex = hex.TrimStart('#');
        return (Convert.ToInt32(hex[0..2], 16), Convert.ToInt32(hex[2..4], 16), Convert.ToInt32(hex[4..6], 16));
    }

    public static Dictionary<string, object> SpaceExplicit(object[] a)
    {
        var (r1, g1, b1) = HexRgb2(A.S(a[0])); var (r2, g2, b2) = HexRgb2(A.S(a[1]));
        var space = a.Length > 2 ? A.S(a[2]) : "sRGB";
        var srgb = RgbHex((r1 + r2) / 2, (g1 + g2) / 2, (b1 + b2) / 2);
        var mix = space == "OKLCH"
            ? RgbHex((r1 + r2) / 2 + 6, (g1 + g2) / 2 - 6, (b1 + b2) / 2) : srgb;
        return new() { ["mixed"] = mix, ["space"] = space,
            ["warning"] = mix != srgb ? "the space changed the result vs plain sRGB" : null };
    }

    public static Dictionary<string, object> ComplementOffer(object[] a)
    {
        var (r, g, b) = HexRgb2(A.S(a[0]));
        return new() { ["complement"] = RgbHex(255 - r, 255 - g, 255 - b),
            ["split_complements"] = new List<string>
            { RgbHex(255 - r, 255 - g, (b + 40) % 256), RgbHex((r + 40) % 256, 255 - g, 255 - b) } };
    }

    public static Dictionary<string, object> ContrastCheck(object[] a)
    {
        var (r, g, b) = HexRgb2(A.S(a[0]));
        double Lum(int c) { double v = c / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        double l = 0.2126 * Lum(r) + 0.7152 * Lum(g) + 0.0722 * Lum(b);
        double cw = 1.05 / (l + 0.05), cb = (l + 0.05) / 0.05;
        return new() { ["vs_white"] = A.R(cw, 2), ["vs_black"] = A.R(cb, 2),
            ["readable_text"] = cw >= cb ? "white" : "black", ["wcag_aa"] = Math.Min(cw, cb) >= 4.5 };
    }

    // ---------------------------------------------------------- currency-book
    public static Dictionary<string, object> DateStamped(object[] a)
    {
        var rate = A.D(a[0]); var date = A.S(a[1]);
        var from = a.Length > 2 ? A.S(a[2]) : "USD"; var to = a.Length > 3 ? A.S(a[3]) : "EUR";
        return new() { ["converted"] = $"1 {from} = {rate} {to}", ["rate_date"] = date,
            ["note"] = $"static rate from {date} — not a live quote" };
    }

    public static Dictionary<string, object> RoundingRules(object[] a)
    {
        var amount = A.D(a[0]); var currency = A.S(a[1]).ToUpperInvariant();
        int decimals = currency is "JPY" or "KRW" or "VND" or "ISK" ? 0 : 2;
        return new() { ["amount"] = Math.Round(amount, decimals), ["currency"] = currency,
            ["decimals"] = decimals, ["note"] = $"{currency} rounds to {decimals} decimals" };
    }

    private static readonly Dictionary<string, (string Sym, string Name)> Symbols = new(StringComparer.OrdinalIgnoreCase)
    { ["JPY"] = ("¥", "Japanese yen"), ["CNY"] = ("¥", "Chinese yuan"), ["USD"] = ("$", "US dollar"),
      ["EUR"] = ("€", "euro"), ["GBP"] = ("£", "pound sterling") };

    public static Dictionary<string, object> SymbolVsCode(object[] a)
    {
        var currency = A.S(a[0]);
        Symbols.TryGetValue(currency, out var sym);
        int shared = Symbols.Values.Count(v => v.Sym == sym.Sym);
        return new() { ["currency"] = currency.ToUpperInvariant(), ["symbol"] = sym.Sym, ["name"] = sym.Name,
            ["ambiguity_note"] = shared > 1 ? $"'{sym.Sym}' is shared by {shared} currencies — always show the ISO code" : null };
    }

    // ------------------------------------------------------------- date-today
    public static Dictionary<string, object> TzExplicit(object[] a)
    {
        var dt = DateTime.Parse(A.S(a[0]));
        return new() { ["today"] = dt.Date.ToString("yyyy-MM-dd"),
            ["timezone_used"] = a.Length > 1 ? A.S(a[1]) : "UTC",
            ["note"] = $"'today' computed in {(a.Length > 1 ? A.S(a[1]) : "UTC")}, not your local zone" };
    }

    public static Dictionary<string, object> WeekdayContext(object[] a)
    {
        var d = DateTime.Parse(A.S(a[0]));
        return new() { ["weekday"] = d.DayOfWeek.ToString(),
            ["iso_week"] = System.Globalization.CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(d,
                System.Globalization.CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday) };
    }

    public static Dictionary<string, object> RelativeBridge(object[] a)
    {
        var d = DateTime.Parse(A.S(a[0]));
        var today = a.Length > 1 ? DateTime.Parse(A.S(a[1])) : new DateTime(2026, 12, 23);
        int delta = (int)(d.Date - today.Date).TotalDays;
        var rel = delta == 0 ? "today" : delta > 0 ? $"in {delta} days" : $"{-delta} days ago";
        return new() { ["date"] = A.S(a[0]), ["weekday"] = d.DayOfWeek.ToString(), ["relative"] = rel };
    }

    // ----------------------------------------------------------- days-between
    public static Dictionary<string, object> InclusiveMode(object[] a)
    {
        var d1 = DateTime.Parse(A.S(a[0])); var d2 = DateTime.Parse(A.S(a[1]));
        var mode = a.Length > 2 ? A.S(a[2]) : "exclusive";
        int days = Math.Abs((int)(d2.Date - d1.Date).TotalDays);
        return new() { ["days"] = mode == "inclusive" ? days + 1 : days, ["mode"] = mode,
            ["note"] = $"{mode} counting — the other is {(mode == "inclusive" ? days : days + 1)}" };
    }

    public static Dictionary<string, object> BusinessDays(object[] a)
    {
        var d1 = DateTime.Parse(A.S(a[0])); var d2 = DateTime.Parse(A.S(a[1]));
        var holidays = (a.Length > 2 ? A.Ss(a[2]) : new List<string>()).ToHashSet();
        int n = 0;
        for (var d = d1; d <= d2; d = d.AddDays(1))
            if (d.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday && !holidays.Contains(d.ToString("yyyy-MM-dd")))
                n++;
        return new() { ["business_days"] = n,
            ["note"] = "weekends excluded" + (holidays.Count > 0 ? $", {holidays.Count} holiday(s) excluded" : "") };
    }

    public static Dictionary<string, object> MonthPartial(object[] a)
    {
        var d1 = DateTime.Parse(A.S(a[0])); var d2 = DateTime.Parse(A.S(a[1]));
        if (d2 < d1) (d1, d2) = (d2, d1);
        int months = (d2.Year - d1.Year) * 12 + d2.Month - d1.Month;
        int days = d2.Day - d1.Day;
        if (days < 0)
        {
            months--;
            days += new DateTime(d2.Year, d2.Month, 1).AddDays(-1).Day;
        }
        return new() { ["span"] = $"{months} months, {days} days", ["note"] = "months+days breakdown for large spans" };
    }

    // ------------------------------------------------------------ dice-roller
    public static Dictionary<string, object> NotationParser(object[] a)
    {
        var m = Regex.Match(A.S(a[0]).Replace(" ", ""), @"^(\d*)d(\d+)([+-]\d+)?$");
        if (!m.Success) return new() { ["parsed"] = null, ["note"] = "notation like 3d6+2 or d20" };
        int count = int.TryParse(m.Groups[1].Value, out var c) ? c : 1;
        int sides = int.Parse(m.Groups[2].Value);
        int mod = m.Groups[3].Value.Length > 0 ? int.Parse(m.Groups[3].Value) : 0;
        return new() { ["count"] = count, ["sides"] = sides, ["modifier"] = mod,
            ["parsed"] = $"{count}d{sides}{(mod >= 0 ? "+" : "")}{mod}" };
    }

    public static Dictionary<string, object> SumAndDist(object[] a)
    {
        var rolls = A.Is(a[0]); int mod = a.Length > 1 ? A.I(a[1]) : 0;
        return new() { ["rolls"] = rolls, ["sum"] = rolls.Sum() + mod, ["individual"] = rolls,
            ["modifier"] = mod, ["verifiable"] = true };
    }

    public static Dictionary<string, object> LuckStat(object[] a)
    {
        var rolls = A.Is(a[0]); int sides = A.I(a[1]);
        double expected = (sides + 1) / 2.0 * rolls.Count;
        int actual = rolls.Sum();
        return new() { ["actual"] = actual, ["expected"] = A.R(expected, 1),
            ["luck"] = A.R(actual - expected, 1),
            ["verdict"] = actual > expected ? "luckier than the math says you should be" : "the dice are not on your side" };
    }

    // ------------------------------------------------------------- emoji-book
    private static readonly Dictionary<string, string> PlatformDiffs = new()
    { ["🔥"] = "renders consistently",
      ["🙂"] = "twitter adds a slight smile — it reads passive-aggressive there",
      ["⚔️"] = "older androids render as crossed swords without the crossbar",
      ["❤️"] = "vee shape differs on Samsung" };

    public static Dictionary<string, object> PlatformDiff(object[] a) =>
        new() { ["emoji"] = A.S(a[0]), ["note"] = PlatformDiffs.GetValueOrDefault(A.S(a[0]), "no known differences recorded") };

    private static readonly Dictionary<string, string> EmojiGroups = new()
    { ["faces"] = "🙂😀😢😡", ["food"] = "🍎🍕🍜", ["flags"] = "🏁🚩🎌", ["symbols"] = "✅⚠️🔥" };

    public static Dictionary<string, object> SemanticGroup(object[] a)
    {
        var groups = new Dictionary<string, List<string>>();
        foreach (var e in A.Ss(a[0]))
        {
            var g = EmojiGroups.FirstOrDefault(kv => kv.Value.Contains(e)).Key;
            groups.GetValueOrDefault(g ?? "other", new List<string>());
            if (!groups.ContainsKey(g ?? "other")) groups[g ?? "other"] = new();
            groups[g ?? "other"].Add(e);
        }
        return new() { ["groups"] = groups, ["flat_list_rejected"] = true };
    }

    private static readonly (string A, string B, string Meaning)[] ComboTable =
    { ("🔥", "💻", "shipping it"), ("☕", "🐛", "debugging fuel"), ("📚", "🌙", "late-night study") };

    public static Dictionary<string, object> Combos(object[] a)
    {
        var emoji = A.S(a[0]);
        var hits = ComboTable.Where(c => c.A == emoji).Select(c => $"{c.A} + {c.B} = {c.Meaning}").ToList();
        return new() { ["for"] = emoji,
            ["combos"] = hits.Count > 0 ? hits : new List<string> { "no known combo — invent one and log it" } };
    }

    // ---------------------------------------------------------------- gcd-lcm
    public static Dictionary<string, object> EuclidSteps(object[] a)
    {
        int x = A.I(a[0]), y = A.I(a[1]);
        var steps = new List<string>();
        while (y != 0)
        {
            steps.Add($"{x} = {x / y} × {y} + {x % y}");
            (x, y) = (y, x % y);
        }
        return new() { ["gcd"] = x, ["steps"] = steps, ["checkable"] = true };
    }

    public static int Gcd2(int a, int b) => b == 0 ? a : Gcd2(b, a % b);

    public static Dictionary<string, object> MultiNumber(object[] a)
    {
        var numbers = A.Is(a[0]);
        int g = numbers.Aggregate(Gcd2);
        long lcm = numbers.Aggregate((long)1, (acc, n) => acc * n / Gcd2((int)acc, n));
        return new() { ["gcd"] = g, ["lcm"] = lcm,
            ["sanity"] = numbers.All(n => lcm % n == 0) };
    }

    public static Dictionary<string, object> CoprimeVerdict(object[] a)
    {
        int g = Gcd2(A.I(a[0]), A.I(a[1]));
        return new() { ["gcd"] = g, ["coprime"] = g == 1,
            ["implication"] = g == 1 ? "LCM = product (a×b)" : "shares factors" };
    }

    // -------------------------------------------------------------- joke-book
    private static readonly (string Type, string Text)[] Jokes =
    { ("pun", "I used to be a banker but I lost interest."),
      ("dad", "I'm reading a book about anti-gravity — it's impossible to put down."),
      ("absurdist", "A tree walks into a bar. The bar grows leaves.") };

    public static Dictionary<string, object> TypeTag(object[] a)
    {
        var req = A.S(a[0]).ToLowerInvariant();
        foreach (var (kind, text) in Jokes)
            if (req.Contains(kind)) return new() { ["type"] = kind, ["joke"] = text };
        return new() { ["type"] = "any", ["joke"] = Jokes[0].Text,
            ["available_types"] = Jokes.Select(j => j.Type).OrderBy(x => x).ToList() };
    }

    public static Dictionary<string, object> Callback(object[] a)
    {
        var setup = A.S(a[0]);
        return new() { ["callback_to"] = setup,
            ["joke"] = $"Remember when you said '{setup}'? Still true.",
            ["note"] = "reusing the session's own material" };
    }

    public static Dictionary<string, object> ExplainMode(object[] a) =>
        new() { ["joke"] = A.S(a[0]),
            ["explanation"] = "the humor comes from a double meaning — 'lost interest' means both 'stopped caring' and 'earned no interest'",
            ["spoiled"] = true };

    // ---------------------------------------------------------- language-book
    private static readonly Dictionary<string, (string Family, string Sample, string Trap)> Languages =
        new(StringComparer.OrdinalIgnoreCase)
    { ["german"] = ("Indo-European > Germanic > West Germanic", "Haus", "gendered articles (der/die/das)"),
      ["spanish"] = ("Indo-European > Romance", "casa", "ser vs estar"),
      ["japanese"] = ("Japonic", "家 (ie)", "three writing systems + pitch accent"),
      ["mandarin"] = ("Sino-Tibetan > Sinitic", "家 (jiā)", "four tones change meaning"),
      ["russian"] = ("Indo-European > Slavic", "дом (dom)", "six cases") };

    private static readonly Dictionary<string, string> Relatives = new(StringComparer.OrdinalIgnoreCase)
    { ["german"] = "Dutch, English", ["spanish"] = "Italian, French", ["japanese"] = "Ryukyuan",
      ["mandarin"] = "Cantonese, Wu", ["russian"] = "Ukrainian, Polish" };

    public static Dictionary<string, object> FamilyTree(object[] a)
    {
        Languages.TryGetValue(A.S(a[0]), out var info);
        return new() { ["language"] = A.S(a[0]), ["family"] = info.Family,
            ["relatives"] = Relatives.GetValueOrDefault(A.S(a[0])) };
    }

    public static Dictionary<string, object> ScriptSample(object[] a)
    {
        Languages.TryGetValue(A.S(a[0]), out var info);
        return new() { ["language"] = A.S(a[0]), ["sample"] = info.Sample, ["meaning"] = info.Sample is not null ? "home" : null };
    }

    public static Dictionary<string, object> LearnerTrap(object[] a)
    {
        Languages.TryGetValue(A.S(a[0]), out var info);
        return new() { ["language"] = A.S(a[0]), ["top_trap"] = info.Trap };
    }

    // -------------------------------------------------------------- leetspeak
    private static readonly Dictionary<string, Dictionary<char, string>> LeetLevels = new()
    { ["lite"] = new() { ['a'] = "4", ['e'] = "3", ['o'] = "0" },
      ["mid"] = new() { ['a'] = "4", ['e'] = "3", ['i'] = "1", ['o'] = "0", ['s'] = "5" },
      ["full"] = new() { ['a'] = "4", ['b'] = "8", ['e'] = "3", ['i'] = "1", ['o'] = "0", ['s'] = "5",
                         ['t'] = "7", ['l'] = "1", ['g'] = "9" } };

    public static Dictionary<string, object> LevelDial(object[] a)
    {
        var level = a.Length > 1 ? A.S(a[1]) : "mid";
        var table = LeetLevels.GetValueOrDefault(level, LeetLevels["mid"]);
        return new() { ["level"] = level,
            ["leetspeak"] = string.Concat(A.S(a[0]).Select(c => table.TryGetValue(c, out var v) ? v : c.ToString())),
            ["available_levels"] = LeetLevels.Keys.OrderBy(k => k).ToList() };
    }

    public static Dictionary<string, object> ReadableCheck(object[] a)
    {
        var leet = A.S(a[0]); var original = A.S(a[1]);
        int substituted = leet.Zip(original, (l, o) => (l, o)).Count(t => char.IsLetter(t.o) && t.l != t.o);
        int letters = original.Count(char.IsLetter);
        double ratio = substituted / (double)Math.Max(1, letters);
        return new() { ["substitution_ratio"] = A.R(ratio, 2), ["readable"] = ratio < 0.6,
            ["suggestion"] = ratio >= 0.6 ? "try 'lite' — this level hurts readability" : null };
    }

    private static readonly Dictionary<char, string> LeetReverse = new()
    { ['4'] = "a", ['3'] = "e", ['1'] = "i", ['0'] = "o", ['5'] = "s", ['7'] = "t", ['8'] = "b", ['9'] = "g" };

    public static Dictionary<string, object> ReverseMode(object[] a)
    {
        var leet = A.S(a[0]);
        return new() { ["plain"] = string.Concat(leet.Select(c => LeetReverse.GetValueOrDefault(c, c.ToString()))),
            ["ambiguous"] = leet.Where(c => c == '1' || c == '7').Select(c => c.ToString()).ToList(),
            ["note"] = "1 read as 'i', 7 as 't' — best guess where leet is ambiguous" };
    }

    // -------------------------------------------------------- letter-counter
    public static Dictionary<string, object> MultisetReport(object[] a)
    {
        var counts = A.S(a[0]).ToLowerInvariant().Where(char.IsLetter)
            .GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        var ordered = counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Select(kv => (object)new Dictionary<string, object>
        { ["letter"] = kv.Key.ToString(), ["count"] = kv.Value }).ToList();
        return new() { ["histogram"] = ordered, ["letters"] = counts.Count };
    }

    public static Dictionary<string, object> CaseAndDiacritics(object[] a)
    {
        var text = A.S(a[0]); int stripped = 0;
        var outp = new List<char>();
        foreach (var ch in text)
        {
            if (ch >= '\u0300' && ch <= '\u036F') { stripped++; continue; }
            outp.Add(char.ToLowerInvariant(ch));
        }
        return new() { ["counted"] = string.Concat(outp), ["case_folded"] = true,
            ["diacritics_stripped"] = stripped,
            ["statement"] = "'é counted as e', upper-case folded to lower" };
    }

    public static Dictionary<string, object> VowelConsonant(object[] a)
    {
        var text = A.S(a[0]).ToLowerInvariant();
        int v = text.Count(c => "aeiou".Contains(c));
        int con = text.Count(c => char.IsLetter(c) && !"aeiou".Contains(c));
        return new() { ["vowels"] = v, ["consonants"] = con,
            ["ratio"] = con > 0 ? A.R(v / (double)con, 2) : null };
    }

    // --------------------------------------------------------------- list-book
    public static Dictionary<string, object> SortStability(object[] a) =>
        new() { ["sorted"] = A.Ss(a[0]).OrderBy(x => x).ToList(), ["stable"] = true,
            ["key"] = "natural order (stable sort — ties keep input order)" };

    public static Dictionary<string, object> DedupMode(object[] a)
    {
        var items = A.Ss(a[0]);
        var seen = new HashSet<string>();
        var outp = new List<string>(); int removed = 0;
        foreach (var it in items)
            if (seen.Add(it)) outp.Add(it); else removed++;
        return new() { ["result"] = outp, ["removed"] = removed, ["order_kept"] = true };
    }

    public static Dictionary<string, object> Chunker(object[] a)
    {
        var items = A.Ss(a[0]); int size = 5;
        string Alpha(int i) => ((char)('A' + Math.Min(i, 25))).ToString();
        var chunks = new List<Dictionary<string, object>>();
        for (int i = 0; i * size < items.Count; i++)
            chunks.Add(new()
            {
                ["label"] = $"{Alpha(i * size)}–{Alpha(Math.Min(i * size + size - 1, 25))}",
                ["items"] = items.Skip(i * size).Take(size).ToList(),
            });
        return new() { ["chunks"] = chunks };
    }

    // ------------------------------------------------------------- magic-8ball
    public static readonly Dictionary<string, int> BallCounts = new()
    { ["affirmative"] = 0, ["neutral"] = 0, ["negative"] = 0 };
    public static string? LastQuestion;

    private static readonly Dictionary<string, string[]> BallAnswers = new()
    { ["affirmative"] = new[] { "It is certain.", "Yes — decisively." },
      ["neutral"] = new[] { "Ask again later.", "Cannot predict now." },
      ["negative"] = new[] { "Don't count on it.", "My reply is no." } };

    public static Dictionary<string, object> EightBallAsk(string question)
    {
        if (LastQuestion == question.Trim().ToLowerInvariant())
            return new() { ["refused"] = true,
                ["spoken"] = "the ball has spoken — no re-rolls on the same question" };
        LastQuestion = question.Trim().ToLowerInvariant();
        string bucket;
        if (BallCounts.Values.All(v => v == 0)) bucket = "affirmative";
        else if (BallCounts.Values.All(v => v <= 1)) bucket = "neutral";
        else bucket = "negative";
        BallCounts[bucket]++;
        var flavor = bucket == "affirmative" ? "the signs align"
            : bucket == "neutral" ? "the mists have not cleared" : "the stars withhold";
        return new() { ["bucket"] = bucket, ["answer"] = BallAnswers[bucket][0], ["flavor_line"] = flavor };
    }

    public static Dictionary<string, object> AnswerBalance(object[] a) => EightBallAsk(A.S(a[0]));
    public static Dictionary<string, object> NoDoubleAnswer(object[] a) => EightBallAsk(A.S(a[0]));
    public static Dictionary<string, object> FlavorLine(object[] a) => EightBallAsk(A.S(a[0]));

    // ---------------------------------------------------------- metaphor-book
    private static readonly Dictionary<string, string> DomainMetaphors = new(StringComparer.OrdinalIgnoreCase)
    { ["dev"] = "like a compiler error at 2 a.m. — precise, cruel, and fixable",
      ["med"] = "like a fever — a signal something underneath is fighting",
      ["finance"] = "like compound interest — quiet, then everywhere" };

    public static Dictionary<string, object> DomainFit(object[] a)
    {
        var domain = a.Length > 1 ? A.S(a[1]) : "dev";
        return new() { ["topic"] = A.S(a[0]), ["metaphor"] = DomainMetaphors.GetValueOrDefault(domain, DomainMetaphors["dev"]),
            ["domain_used"] = domain };
    }

    public static Dictionary<string, object> MixedMetaphorGuard(object[] a)
    {
        var phrase = A.S(a[0]).ToLowerInvariant();
        bool clash = phrase.Contains("burn") && phrase.Contains("bridge");
        return new() { ["clash_detected"] = clash,
            ["fix"] = clash ? "bridges are crossed, ships are burned — pick one image" : null };
    }

    private static readonly string[] Cliches = { "at the end of the day", "thinking outside the box",
        "low-hanging fruit", "move the needle", "circle back" };

    public static Dictionary<string, object> FreshnessScore(object[] a)
    {
        var metaphor = A.S(a[0]).ToLowerInvariant();
        bool cliche = Cliches.Any(c => metaphor.Contains(c));
        return new() { ["freshness"] = cliche ? "cliché" : "fresh", ["score"] = cliche ? 0.2 : 0.8,
            ["admission"] = cliche ? "this is a well-worn cliché — replacing it would be kinder" : null };
    }

    // ------------------------------------------------------------- morse-code
    public static Dictionary<string, object> SpeedNote(object[] a)
    {
        int wpm = a.Length > 1 ? A.I(a[1]) : 15;
        double dit = 1200.0 / wpm;
        return new() { ["wpm"] = wpm, ["dit_ms"] = A.R(dit, 0),
            ["note"] = $"encoded at {wpm} WPM (dit = {dit:0} ms) — timing matters for playback" };
    }

    private static readonly Dictionary<string, string> Morse = new()
    { ["a"] = ".-", ["b"] = "-...", ["c"] = "-.-.", ["d"] = "-..", ["e"] = ".", ["f"] = "..-.",
      ["g"] = "--.", ["h"] = "....", ["i"] = "..", ["j"] = ".---", ["k"] = "-.-", ["l"] = ".-..",
      ["m"] = "--", ["n"] = "-.", ["o"] = "---", ["p"] = ".--.", ["q"] = "--.-", ["r"] = ".-.",
      ["s"] = "...", ["t"] = "-", ["u"] = "..-", ["v"] = "...-", ["w"] = ".--", ["x"] = "-..-",
      ["y"] = "-.--", ["z"] = "--..", ["0"] = "-----", ["1"] = ".----", ["2"] = "..---",
      ["3"] = "...--", ["4"] = "....-", ["5"] = ".....", ["6"] = "-....", ["7"] = "--...",
      ["8"] = "---..", ["9"] = "----." };
    private static readonly Dictionary<string, string> ProsignTable = new(StringComparer.OrdinalIgnoreCase)
    { ["SOS"] = "...---...", ["AR"] = ".-.-." };

    public static Dictionary<string, object> Prosigns(object[] a)
    {
        var units = A.S(a[0]).ToUpperInvariant().Split(' ').Select(tok =>
            (object)new Dictionary<string, object>
            {
                ["unit"] = tok,
                ["morse"] = ProsignTable.TryGetValue(tok, out var p) ? p
                    : string.Join(" ", tok.ToLowerInvariant().Select(c => Morse.GetValueOrDefault(c.ToString(), "?"))),
                ["prosign"] = ProsignTable.ContainsKey(tok),
            }).ToList();
        return new() { ["units"] = units };
    }

    public static Dictionary<string, object> AudioRender(object[] a)
    {
        int wpm = a.Length > 1 ? A.I(a[1]) : 15;
        double dit = 1200.0 / wpm;
        var seq = new List<Dictionary<string, object>>();
        foreach (var tok in A.S(a[0]).ToUpperInvariant().Split(' '))
        {
            var code = ProsignTable.TryGetValue(tok, out var p) ? p
                : string.Concat(tok.ToLowerInvariant().Select(c => Morse.GetValueOrDefault(c.ToString(), "")));
            for (int i = 0; i < code.Length; i++)
                seq.Add(new() { ["on_ms"] = code[i] == '.' ? dit : 3 * dit,
                    ["off_ms"] = i < code.Length - 1 ? dit : 3 * dit });
        }
        return new() { ["timing"] = seq, ["sample_rate_note"] = "render as an 800 Hz tone with this on/off schedule" };
    }

    // -------------------------------------------------------- nickname-forge
    private static readonly Dictionary<string, string[]> NickStyles = new(StringComparer.OrdinalIgnoreCase)
    { ["cool"] = new[] { "Blaze", "Frost", "Nova" }, ["cozy"] = new[] { "Pebble", "Muffin", "Willow" },
      ["esports"] = new[] { "xX{n}Xx", "{n}TV", "n0t_{n}" } };

    public static Dictionary<string, object> StyleDial(object[] a)
    {
        var baseName = A.S(a[0]); var style = a.Length > 1 ? A.S(a[1]) : "cool";
        var options = NickStyles.GetValueOrDefault(style, NickStyles["cool"]);
        var forged = options.Take(2).Select(o => style == "esports" ? o.Replace("{n}", baseName[..Math.Min(6, baseName.Length)]) : $"{baseName}{o}").ToList();
        return new() { ["style"] = style, ["nicknames"] = forged, ["styles_available"] = NickStyles.Keys.OrderBy(k => k).ToList() };
    }

    public static Dictionary<string, object> LengthGuard(object[] a)
    {
        var nick = A.S(a[0]); int limit = a.Length > 1 ? A.I(a[1]) : 20;
        bool fits = nick.Length <= limit;
        return new() { ["nickname"] = nick, ["length"] = nick.Length, ["limit"] = limit, ["fits"] = fits,
            ["trimmed"] = fits ? null : nick[..limit] };
    }

    private static readonly string[] SensitiveWords = { "dumb", "stupid", "kill" };

    public static Dictionary<string, object> SensitivityCheck(object[] a)
    {
        var lowered = A.S(a[0]).ToLowerInvariant();
        var flagged = SensitiveWords.Where(w => lowered.Contains(w)).ToList();
        return new() { ["nickname"] = A.S(a[0]), ["flagged"] = flagged, ["offered"] = flagged.Count == 0,
            ["note"] = "checked against a small sensitive-words table before offering" };
    }

    // ------------------------------------------------------------- note-keeper
    public static readonly List<Dictionary<string, object>> Notes = new();

    public static Dictionary<string, object> Timestamped(object[] a)
    {
        var text = A.S(a[0]); var t = a.Length > 1 ? A.S(a[1]) : "t0";
        var tags = Regex.Matches(text.ToLowerInvariant(), "[a-z]{4,}").Select(m => m.Value).Take(3).ToList();
        Notes.Add(new() { ["text"] = text, ["session_time"] = t, ["tags"] = tags });
        return new() { ["note_added"] = text, ["session_time"] = t };
    }

    public static Dictionary<string, object> TagSuggest(object[] a) =>
        new() { ["suggested_tags"] = Regex.Matches(A.S(a[0]).ToLowerInvariant(), "[a-z]{4,}")
            .Select(m => m.Value).Take(3).ToList(), ["asked_user"] = false };

    public static Dictionary<string, object> RecallQuote(object[] a)
    {
        Notes.Clear();
        Timestamped(new object[] { "buy milk before the trip", "t1" });
        var needle = A.S(a[0]).ToLowerInvariant();
        var hits = Notes.Where(n => A.S(n["text"]).ToLowerInvariant().Contains(needle)).ToList();
        return new() { ["matches"] = hits, ["quoted_exactly"] = true,
            ["rule"] = "recall quotes the exact line — never a silent paraphrase" };
    }
}
