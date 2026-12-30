// FEATURES4 micro bindings (150 addons) for AddonCatalog.
namespace Cognify.Addons4;

public static partial class AddonCatalog
{
    static partial void BindMicro(Dictionary<string, Func<Dictionary<string, object>>> e)
    {
        // acronym-maker
        e["vowel-pruner"] = () => Addons.VowelPruner(new object[] { "Deep Mind Tool" });
        e["syllable-balance"] = () => Addons.SyllableBalance(new object[] { "Deep Learning Tool" });
        e["meaning-seed"] = () => Addons.MeaningSeed(new object[] { "DMT" });
        // acronym-meanings
        e["domain-tilt"] = () => Addons.DomainTilt(new object[] { "ANG", "med" });
        e["confidence-note"] = () => Addons.ConfidenceNote(new object[] { "All New Gizmo", true });
        e["citation-hint"] = () => Addons.CitationHint(new object[] { "NASA" });
        // age-from-year
        e["leap-aware"] = () => Addons.LeapAware(new object[] { "2000-02-29" });
        e["half-birthday"] = () => Addons.HalfBirthday(new object[] { "2000-02-29" });
        e["decade-context"] = () => Addons.DecadeContext(new object[] { 1982 });
        // backwards
        e["palindrome-report"] = () => Addons.PalindromeReport(new object[] { "racecar" });
        e["word-order-vs-letters"] = () => Addons.WordOrderVsLetters(new object[] { "hello dark world" });
        e["unicode-safe"] = () => Addons.UnicodeSafe(new object[] { "héllo" });
        // binary
        e["width-padding"] = () => Addons.WidthPadding(new object[] { 5 });
        e["two-complement"] = () => Addons.TwoComplement(new object[] { -5 });
        e["ascii-bridge"] = () => Addons.AsciiBridge(new object[] { "0100100001101001" });
        // birthstone-book
        e["month-variants"] = () => Addons.MonthVariants(new object[] { 6 });
        e["zodiac-crossref"] = () => Addons.ZodiacCrossref(new object[] { 6, 21 });
        e["hardness-note"] = () => Addons.HardnessNote(new object[] { "pearl" });
        // capital-cities
        e["disambiguate"] = () => Addons.Disambiguate(new object[] { "capital of georgia?" });
        e["former-capitals"] = () => Addons.FormerCapitals(new object[] { "kazakhstan" });
        e["region-strip"] = () => Addons.RegionStrip(new object[] { "france" });
        // coin-flipper
        e["streak-stats"] = () => Addons.StreakStats(new object[] { 5 });
        e["fairness-check"] = () => Addons.FairnessCheck(new object[] { new List<string> { "heads", "heads", "heads", "heads", "heads", "tails", "tails", "tails", "tails", "tails" } });
        e["verbose-log"] = () => Addons.VerboseLog(new object[] { "heads" });
        // color-mixing
        e["space-explicit"] = () => Addons.SpaceExplicit(new object[] { "#ff0000", "#0000ff" });
        e["complement-offer"] = () => Addons.ComplementOffer(new object[] { "#336699" });
        e["contrast-check"] = () => Addons.ContrastCheck(new object[] { "#777777" });
        // currency-book
        e["date-stamped"] = () => Addons.DateStamped(new object[] { 0.9, "2026-12-01" });
        e["rounding-rules"] = () => Addons.RoundingRules(new object[] { 1234.567, "JPY" });
        e["symbol-vs-code"] = () => Addons.SymbolVsCode(new object[] { "JPY" });
        // date-today
        e["tz-explicit"] = () => Addons.TzExplicit(new object[] { "2026-12-23T08:00:00", "Asia/Shanghai" });
        e["weekday-context"] = () => Addons.WeekdayContext(new object[] { "2026-12-23" });
        e["relative-bridge"] = () => Addons.RelativeBridge(new object[] { "2026-12-25" });
        // days-between
        e["inclusive-mode"] = () => Addons.InclusiveMode(new object[] { "2026-01-01", "2026-01-10" });
        e["business-days"] = () => Addons.BusinessDays(new object[] { "2026-01-01", "2026-01-10" });
        e["month-partial"] = () => Addons.MonthPartial(new object[] { "2026-01-10", "2026-04-05" });
        // dice-roller
        e["notation-parser"] = () => Addons.NotationParser(new object[] { "3d6+2" });
        e["sum-and-dist"] = () => Addons.SumAndDist(new object[] { new List<int> { 2, 5, 6 }, 2 });
        e["luck-stat"] = () => Addons.LuckStat(new object[] { new List<int> { 6, 6, 6 }, 6 });
        // emoji-book
        e["platform-diff"] = () => Addons.PlatformDiff(new object[] { "🙂" });
        e["semantic-group"] = () => Addons.SemanticGroup(new object[] { new List<string> { "🙂", "🍎", "🏁" } });
        e["combos"] = () => Addons.Combos(new object[] { "🔥" });
        // gcd-lcm
        e["euclid-steps"] = () => Addons.EuclidSteps(new object[] { 48, 18 });
        e["multi-number"] = () => Addons.MultiNumber(new object[] { new List<int> { 12, 18, 24 } });
        e["coprime-verdict"] = () => Addons.CoprimeVerdict(new object[] { 8, 9 });
        // joke-book
        e["type-tag"] = () => Addons.TypeTag(new object[] { "give me a dad joke" });
        e["callback"] = () => Addons.Callback(new object[] { "I lost interest" });
        e["explain-mode"] = () => Addons.ExplainMode(new object[] { "I used to be a banker but I lost interest." });
        // language-book
        e["family-tree"] = () => Addons.FamilyTree(new object[] { "japanese" });
        e["script-sample"] = () => Addons.ScriptSample(new object[] { "mandarin" });
        e["learner-trap"] = () => Addons.LearnerTrap(new object[] { "german" });
        // leetspeak
        e["level-dial"] = () => Addons.LevelDial(new object[] { "leet speak", "full" });
        e["readable-check"] = () => Addons.ReadableCheck(new object[] { "1337 5p34k", "leet speak" });
        e["reverse-mode"] = () => Addons.ReverseMode(new object[] { "1337" });
        // letter-counter
        e["multiset-report"] = () => Addons.MultisetReport(new object[] { "mississippi" });
        e["case-and-diacritics"] = () => Addons.CaseAndDiacritics(new object[] { "Éclair ÉCLAIR" });
        e["vowel-consonant"] = () => Addons.VowelConsonant(new object[] { "rhythm" });
        // list-book
        e["sort-stability"] = () => Addons.SortStability(new object[] { new List<string> { "b", "a", "c" } });
        e["dedup-mode"] = () => Addons.DedupMode(new object[] { new List<string> { "a", "b", "a", "c" } });
        e["chunker"] = () => Addons.Chunker(new object[] { new List<string> { "ant", "bee", "cow", "dog", "elk", "fox" } });
        // magic-8ball
        e["answer-balance"] = () => Addons.AnswerBalance(new object[] { "will it work?" });
        e["no-double-answer"] = () => Addons.NoDoubleAnswer(new object[] { "will it work?" });
        e["flavor-line"] = () => Addons.FlavorLine(new object[] { "will it work?" });
        // metaphor-book
        e["domain-fit"] = () => Addons.DomainFit(new object[] { "this outage", "dev" });
        e["mixed-metaphor-guard"] = () => Addons.MixedMetaphorGuard(new object[] { "we'll burn that bridge when we come to it" });
        e["freshness-score"] = () => Addons.FreshnessScore(new object[] { "let's circle back and move the needle" });
        // morse-code
        e["speed-note"] = () => Addons.SpeedNote(new object[] { "sos" });
        e["prosigns"] = () => Addons.Prosigns(new object[] { "SOS hello" });
        e["audio-render"] = () => Addons.AudioRender(new object[] { "SOS" });
        // nickname-forge
        e["style-dial"] = () => Addons.StyleDial(new object[] { "frost", "esports" });
        e["length-guard"] = () => Addons.LengthGuard(new object[] { "a_very_long_nickname_over_limit", 20 });
        e["sensitivity-check"] = () => Addons.SensitivityCheck(new object[] { "silent_kill" });
        // note-keeper
        e["timestamped"] = () => Addons.Timestamped(new object[] { "buy milk", "t3" });
        e["tag-suggest"] = () => Addons.TagSuggest(new object[] { "review the deployment config" });
        e["recall-quote"] = () => Addons.RecallQuote(new object[] { "milk" });
        // number-guess
        e["binary-search-honesty"] = () => Addons.BinarySearchHonesty(new object[] { "start" });
        e["range-guard"] = () => Addons.RangeGuard(new object[] { 150, 5000 });
        e["round-cap"] = () => Addons.RoundCap(new object[] { "cap" });
        // opposite-book
        e["antonym-vs-complement"] = () => Addons.AntonymVsComplement(new object[] { "hot" });
        e["graded-opposites"] = () => Addons.GradedOpposites(new object[] { "hot" });
        e["context-antonym"] = () => Addons.ContextAntonym(new object[] { "light", "weight" });
        // palindrome-check
        e["normalize-first"] = () => Addons.NormalizeFirst(new object[] { "A man, a plan!" });
        e["near-palindrome"] = () => Addons.NearPalindrome(new object[] { "nurse" });
        e["longest-inside"] = () => Addons.LongestInside(new object[] { "xabcbay" });
        // percent-of
        e["fraction-bridge"] = () => Addons.FractionBridge(new object[] { 25 });
        e["inverse-percent"] = () => Addons.InversePercent(new object[] { 30, 120 });
        e["percent-change"] = () => Addons.PercentChange(new object[] { 80, 100 });
        // pig-latin
        e["vowel-rule-explicit"] = () => Addons.VowelRuleExplicit(new object[] { "apple pie" });
        e["consonant-clusters"] = () => Addons.ConsonantClusters(new object[] { "string strong" });
        e["roundtrip"] = () => Addons.Roundtrip(new object[] { "ingstray ongstray" });
        // pluralizer
        e["irregular-table"] = () => Addons.IrregularTable(new object[] { "mouse" });
        e["uncountables"] = () => Addons.Uncountables(new object[] { "advice" });
        e["possessive-bridge"] = () => Addons.PossessiveBridge(new object[] { "dog" });
        // prime-check
        e["trial-division-steps"] = () => Addons.TrialDivisionSteps(new object[] { 97 });
        e["next-prime"] = () => Addons.NextPrime(new object[] { 20 });
        e["sieve-mode"] = () => Addons.SieveMode(new object[] { 30 });
        // pronoun-book
        e["usage-examples"] = () => Addons.UsageExamples(new object[] { "they/them" });
        e["case-table"] = () => Addons.CaseTable(new object[] { "ze/zir" });
        e["respect-note"] = () => Addons.RespectNote(new object[] { "note" });
        // pun-book
        e["homophone-engine"] = () => Addons.HomophoneEngine(new object[] { "the brave knight" });
        e["groan-rating"] = () => Addons.GroanRating(new object[] { new List<string> { "I lost interest", "impossible to put down" } });
        e["context-pun"] = () => Addons.ContextPun(new object[] { "weight", "lifting" });
        // reading-time
        e["wpm-dial"] = () => Addons.WpmDial(new object[] { 600 });
        e["level-adjust"] = () => Addons.LevelAdjust(new object[] { "the implementation integrates asynchronously" });
        e["chunk-estimate"] = () => Addons.ChunkEstimate(new object[] { new List<string> { "intro paragraph here", "method body text" } });
        // rhyme-book
        e["perfect-vs-slant"] = () => Addons.PerfectVsSlant(new object[] { "cat", new List<string> { "hat", "cot", "cut" } });
        e["syllable-match"] = () => Addons.SyllableMatch(new object[] { "cat", new List<string> { "hat", "escape" } });
        e["rhyme-scheme"] = () => Addons.RhymeScheme(new object[] { new List<string> { "roses red", "violets blue", "sugar sweet", "you" } });
        // riddle-book
        e["difficulty-tag"] = () => Addons.DifficultyTag(new object[] { "What gets wetter the more it dries?" });
        e["hint-ladder"] = () => Addons.HintLadder(new object[] { "What gets wetter the more it dries?" });
        e["logic-vs-wordplay"] = () => Addons.LogicVsWordplay(new object[] { "What has keys but opens no locks?" });
        // rock-paper-scissors
        e["fair-shuffle"] = () => Addons.FairShuffle(new object[] { "histogram" });
        e["pattern-read"] = () => Addons.PatternRead(new object[] { "pattern" });
        e["best-of-mode"] = () => Addons.BestOfMode(new object[] { 5 });
        // roman-numerals
        e["subtractive-rule"] = () => Addons.SubtractiveRule(new object[] { 2026 });
        e["magnitude-cap"] = () => Addons.MagnitudeCap(new object[] { "MMXXVI" });
        e["year-mode"] = () => Addons.YearMode(new object[] { 2026 });
        // shouter
        e["sparsh-guard"] = () => Addons.SparshGuard(new object[] { "check https://example.com/docs now" });
        e["emphasis-map"] = () => Addons.EmphasisMap(new object[] { "this is very important", new List<string> { "very", "important" } });
        e["taste-warning"] = () => Addons.TasteWarning(new object[] { "warn" });
        // simile-book
        e["concrete-tenor"] = () => Addons.ConcreteTenor(new object[] { "waiting" });
        e["culture-check"] = () => Addons.CultureCheck(new object[] { "like thanksgiving dinner", false });
        e["cliche-alternatives"] = () => Addons.ClicheAlternatives(new object[] { "busy as a bee" });
        // spelling-bee
        e["syllable-break"] = () => Addons.SyllableBreak(new object[] { "telephone" });
        e["homophone-pair"] = () => Addons.HomophonePair(new object[] { "stationery" });
        e["etymology-hint"] = () => Addons.EtymologyHint(new object[] { "telephone" });
        // split-bill
        e["rounding-fair"] = () => Addons.RoundingFair(new object[] { 100.0, 3 });
        e["payer-items"] = () => Addons.PayerItems(new object[] { new List<Dictionary<string, object>> {
            new() { ["name"] = "starter", ["amount"] = 30.0, ["people"] = new List<string> { "a", "b" } },
            new() { ["name"] = "wine", ["amount"] = 60.0, ["people"] = new List<string> { "a", "b", "c" } } } });
        e["tip-tax-split"] = () => Addons.TipTaxSplit(new object[] { 90.0, 18.0, 7.2, 3 });
        // synonym-book
        e["register-label"] = () => Addons.RegisterLabel(new object[] { "happy" });
        e["sense-matched"] = () => Addons.SenseMatched(new object[] { "bright", "clever" });
        e["strength-scale"] = () => Addons.StrengthScale(new object[] { "happy" });
        // tip-calc
        e["round-friendly"] = () => Addons.RoundFriendly(new object[] { 117.5 });
        e["split-bridge"] = () => Addons.SplitBridge(new object[] { 117.5, 4 });
        e["service-tier"] = () => Addons.ServiceTier(new object[] { "amazing" });
        // translator
        e["confidence-tag"] = () => Addons.ConfidenceTag(new object[] { new List<Dictionary<string, object>> {
            new() { ["sentence"] = "hola", ["confidence"] = 0.9 }, new() { ["sentence"] = "mañana quizá", ["confidence"] = 0.4 } } });
        e["back-trans-check"] = () => Addons.BackTransCheck(new object[] { "the house is red", "la casa es roja" });
        e["tone-preserve"] = () => Addons.TonePreserve(new object[] { "sarcastic", "neutral" });
        // weekday-of
        e["calendar-reform"] = () => Addons.CalendarReform(new object[] { "1492-10-12" });
        e["future-limit"] = () => Addons.FutureLimit(new object[] { "2300-01-01" });
        e["ordinal-weekday"] = () => Addons.OrdinalWeekday(new object[] { 3, "Tuesday", 3, 1994 });
        // whisperer
        e["noise-policy"] = () => Addons.NoisePolicy(new object[] { "meet me at noon", true });
        e["caps-lock-off"] = () => Addons.CapsLockOff(new object[] { "MEET ME AT NOON" });
        e["mood-soften"] = () => Addons.MoodSoften(new object[] { "you must fix this stupid bug now" });
        // word-counter
        e["what-counts"] = () => Addons.WhatCounts(new object[] { "a well-known co-founder doesn't stop" });
        e["top-words"] = () => Addons.TopWords(new object[] { "the cat and the dog and the bird" });
        e["unique-ratio"] = () => Addons.UniqueRatio(new object[] { "the cat the cat the dog" });
        // zodiac-book
        e["cusp-handling"] = () => Addons.CuspHandling(new object[] { 1, 18 });
        e["element-group"] = () => Addons.ElementGroup(new object[] { "leo" });
        e["fun-disclaimer"] = () => Addons.FunDisclaimer(new object[] { "disclaimer" });
    }
}
