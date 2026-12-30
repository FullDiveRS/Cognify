using Cognify.Core;

namespace Cognify.Extension.Addons;

/// <summary>
/// ROUND 36 — the ADDONS MindBuilder. The fleet (fifty micro-modules,
/// round 22) used to hang off the CORE MindBuilder's with_* surface;
/// since the fleet is optional, the whole surface moved HERE while core
/// Cognify keeps only the majors. <see cref="FleetMindBuilder"/> wraps a
/// core <see cref="MindBuilder"/>: every core With* keeps working through
/// the pass-throughs (parity with the Python subclass, which inherits the
/// core surface directly), the fleet With* methods live on this class, and
/// <see cref="Build"/> attaches the collected fleet to the mind.
///
/// <example>
/// <code>
/// var mind = FleetMindBuilder.Create("fleet")
///     .Describe("a mind with party tricks")
///     .WithMemory().WithReasoning().WithEmotions()
///     .WithRhymeBook().WithCoinFlipper()
///     .Build();
/// mind.Fleet.Count;   // 2 — the core MindBuilder would give you 0
/// </code>
/// </example>
/// A mind built by the core <c>MindBuilder</c> carries an EMPTY fleet —
/// honest by design: <c>mind.Fleet.Count == 0</c> and the band never
/// consults it.
/// </summary>
public sealed class FleetMindBuilder
{
    private readonly MindBuilder _core;
    private readonly List<Cognify.Fleet.MicroModule> _fleetModules = new();

    private FleetMindBuilder(MindBuilder core) => _core = core;

    /// <summary>Starts building a fleet mind with the given name.</summary>
    public static FleetMindBuilder Create(string name) =>
        new(MindBuilder.Create(name));

    /// <summary>The wrapped core builder — the full core surface, when a
    /// pass-through below is not enough.</summary>
    public MindBuilder Core => _core;

    // ------------------------------------------------------------------
    // Core pass-throughs: the majors a fleet mind usually chains.
    // ------------------------------------------------------------------

    /// <summary>Human-readable description of the mind's purpose.</summary>
    public FleetMindBuilder Describe(string description)
    { _core.Describe(description); return this; }

    /// <summary>Enables the reasoning module (facts, rules, deduction / induction / abduction).</summary>
    public FleetMindBuilder WithReasoning(Action<ReasoningOptions>? configure = null, bool enabled = true,
        ReasoningCeiling ceiling = ReasoningCeiling.Only5)
    { _core.WithReasoning(configure, enabled, ceiling); return this; }

    /// <summary>Sets the cognitive effort for the WHOLE mind in one call.</summary>
    public FleetMindBuilder WithCognitiveLevel(ThinkingLevel level,
        ThinkingCeiling ceiling = ThinkingCeiling.Only5)
    { _core.WithCognitiveLevel(level, ceiling); return this; }

    /// <summary>Enables the thinking module (chain of thought, deliberation, inner monologue).</summary>
    public FleetMindBuilder WithThinking(Action<ThinkingOptions>? configure = null, bool enabled = true,
        ThinkingCeiling ceiling = ThinkingCeiling.Only5)
    { _core.WithThinking(configure, enabled, ceiling); return this; }

    /// <summary>Enables self-learning (the hybrid learner + self-improvement).</summary>
    public FleetMindBuilder WithSelfLearning(Action<LearningOptions>? configure = null, bool enabled = true)
    { _core.WithSelfLearning(configure, enabled); return this; }

    /// <summary>Enables the memory module (facts, sayings, recall).</summary>
    public FleetMindBuilder WithMemory(Action<MemoryOptions>? configure = null, bool enabled = true)
    { _core.WithMemory(configure, enabled); return this; }

    /// <summary>Enables the emotion module.</summary>
    public FleetMindBuilder WithEmotions(Action<EmotionOptions>? configure = null, bool enabled = true)
    { _core.WithEmotions(configure, enabled); return this; }

    /// <summary>Enables the goals module.</summary>
    public FleetMindBuilder WithGoals(Action<GoalOptions>? configure = null, bool enabled = true)
    { _core.WithGoals(configure, enabled); return this; }

    /// <summary>Enables the personality module.</summary>
    public FleetMindBuilder WithPersonality(Action<PersonalityOptions>? configure = null, bool enabled = true)
    { _core.WithPersonality(configure, enabled); return this; }

    /// <summary>Configures the loop transformer architecture.</summary>
    public FleetMindBuilder WithTransformer(
        Func<Cognify.Learning.TransformerConfig, Cognify.Learning.TransformerConfig> configure)
    { _core.WithTransformer(configure); return this; }

    /// <summary>ROUND 36: the depth-distillation builder module (core
    /// surface, mirrored here for fluent fleet minds).</summary>
    public FleetMindBuilder WithDepthDistillation(IReadOnlyList<string>? corpus = null,
        int teacherLoop = 4, int studentLoop = 2, int epochs = 2)
    { _core.WithDepthDistillation(corpus, teacherLoop, studentLoop, epochs); return this; }

    /// <summary>Sets gender identity and pronouns.</summary>
    public FleetMindBuilder WithGender(string identity, PronounSet? pronouns = null)
    { _core.WithGender(identity, pronouns); return this; }

    /// <summary>Enables the tool module.</summary>
    public FleetMindBuilder WithTools(Action<ToolOptions>? configure = null, bool enabled = true)
    { _core.WithTools(configure, enabled); return this; }

    /// <summary>Binds a .gguf model file for the mindbuilder tool's tensor surgery.</summary>
    public FleetMindBuilder WithGgufModel(string modelPath)
    { _core.WithGgufModel(modelPath); return this; }

    /// <summary>Persists the mind to a SQLite file.</summary>
    public FleetMindBuilder WithPersistence(string path, int autoSaveEveryCycles = 0)
    { _core.WithPersistence(path, autoSaveEveryCycles); return this; }

    /// <summary>Turns capabilities off (delegated to the core builder).</summary>
    public FleetMindBuilder Without(params string[] capabilities)
    { _core.Without(capabilities); return this; }

    // ------------------------------------------------------------------
    // The fleet — the with_* surface that MOVED here from the core
    // MindBuilder in round 36 (round 22 catalog, FEATURES3.md).
    // ------------------------------------------------------------------

    /// <summary>ROUND 22 fleet — rhymes for common words.</summary>
    public FleetMindBuilder WithRhymeBook() { _fleetModules.Add(new Cognify.Fleet.FleetRhymeModule()); return this; }

    /// <summary>ROUND 22 fleet — antonyms for common words.</summary>
    public FleetMindBuilder WithOpposites() { _fleetModules.Add(new Cognify.Fleet.FleetOppositeModule()); return this; }

    /// <summary>ROUND 22 fleet — synonym suggestions.</summary>
    public FleetMindBuilder WithSynonyms() { _fleetModules.Add(new Cognify.Fleet.FleetSynonymModule()); return this; }

    /// <summary>ROUND 22 fleet — a tiny EN table (ES/FR/DE/IT).</summary>
    public FleetMindBuilder WithTranslator() { _fleetModules.Add(new Cognify.Fleet.FleetTranslateModule()); return this; }

    /// <summary>ROUND 22 fleet — what acronyms stand for.</summary>
    public FleetMindBuilder WithAcronymMeanings() { _fleetModules.Add(new Cognify.Fleet.FleetAcronymMeaningModule()); return this; }

    /// <summary>ROUND 22 fleet — world capitals.</summary>
    public FleetMindBuilder WithCapitalCities() { _fleetModules.Add(new Cognify.Fleet.FleetCapitalCityModule()); return this; }

    /// <summary>ROUND 22 fleet — currencies by country.</summary>
    public FleetMindBuilder WithCurrencyBook() { _fleetModules.Add(new Cognify.Fleet.FleetCurrencyModule()); return this; }

    /// <summary>ROUND 22 fleet — spoken languages by country.</summary>
    public FleetMindBuilder WithLanguageBook() { _fleetModules.Add(new Cognify.Fleet.FleetLanguageModule()); return this; }

    /// <summary>ROUND 22 fleet — emoji for common nouns.</summary>
    public FleetMindBuilder WithEmojiBook() { _fleetModules.Add(new Cognify.Fleet.FleetEmojiModule()); return this; }

    /// <summary>ROUND 22 fleet — zodiac signs from birthdays.</summary>
    public FleetMindBuilder WithZodiac() { _fleetModules.Add(new Cognify.Fleet.FleetZodiacModule()); return this; }

    /// <summary>ROUND 22 fleet — birthstones by month.</summary>
    public FleetMindBuilder WithBirthstones() { _fleetModules.Add(new Cognify.Fleet.FleetBirthstoneModule()); return this; }

    /// <summary>ROUND 22 fleet — what mixed colors make.</summary>
    public FleetMindBuilder WithColorMixing() { _fleetModules.Add(new Cognify.Fleet.FleetColorMixModule()); return this; }

    /// <summary>ROUND 22 fleet — ready metaphors.</summary>
    public FleetMindBuilder WithMetaphors() { _fleetModules.Add(new Cognify.Fleet.FleetMetaphorModule()); return this; }

    /// <summary>ROUND 22 fleet — ready similes.</summary>
    public FleetMindBuilder WithSimiles() { _fleetModules.Add(new Cognify.Fleet.FleetSimileModule()); return this; }

    /// <summary>ROUND 22 fleet — morse encoding A-Z, 0-9.</summary>
    public FleetMindBuilder WithMorse() { _fleetModules.Add(new Cognify.Fleet.FleetMorseModule()); return this; }

    /// <summary>ROUND 22 fleet — spell a word letter by letter.</summary>
    public FleetMindBuilder WithSpellingBee() { _fleetModules.Add(new Cognify.Fleet.FleetSpellingModule()); return this; }

    /// <summary>ROUND 22 fleet — leetspeak transforms.</summary>
    public FleetMindBuilder WithLeetspeak() { _fleetModules.Add(new Cognify.Fleet.FleetLeetModule()); return this; }

    /// <summary>ROUND 22 fleet — pig latin transforms.</summary>
    public FleetMindBuilder WithPigLatin() { _fleetModules.Add(new Cognify.Fleet.FleetPigLatinModule()); return this; }

    /// <summary>ROUND 22 fleet — say a word backwards.</summary>
    public FleetMindBuilder WithBackwardsSpeaker() { _fleetModules.Add(new Cognify.Fleet.FleetBackwardsModule()); return this; }

    /// <summary>ROUND 22 fleet — build an acronym from a phrase.</summary>
    public FleetMindBuilder WithAcronymMaker() { _fleetModules.Add(new Cognify.Fleet.FleetAcronymizeModule()); return this; }

    /// <summary>ROUND 22 fleet — count letters in a word.</summary>
    public FleetMindBuilder WithLetterCounter() { _fleetModules.Add(new Cognify.Fleet.FleetLetterCountModule()); return this; }

    /// <summary>ROUND 22 fleet — count words in a sentence.</summary>
    public FleetMindBuilder WithWordCounter() { _fleetModules.Add(new Cognify.Fleet.FleetWordCountModule()); return this; }

    /// <summary>ROUND 22 fleet — palindrome checks.</summary>
    public FleetMindBuilder WithPalindromeCheck() { _fleetModules.Add(new Cognify.Fleet.FleetPalindromeModule()); return this; }

    /// <summary>ROUND 22 fleet — plural forms with rules.</summary>
    public FleetMindBuilder WithPluralizer() { _fleetModules.Add(new Cognify.Fleet.FleetPluralizeModule()); return this; }

    /// <summary>ROUND 22 fleet — SHOUT a phrase.</summary>
    public FleetMindBuilder WithShouter() { _fleetModules.Add(new Cognify.Fleet.FleetShoutModule()); return this; }

    /// <summary>ROUND 22 fleet — whisper a phrase.</summary>
    public FleetMindBuilder WithWhisperer() { _fleetModules.Add(new Cognify.Fleet.FleetWhisperModule()); return this; }

    /// <summary>ROUND 22 fleet — reading-time estimates.</summary>
    public FleetMindBuilder WithReadingTime() { _fleetModules.Add(new Cognify.Fleet.FleetReadingTimeModule()); return this; }

    /// <summary>ROUND 22 fleet — roman numerals both ways.</summary>
    public FleetMindBuilder WithRomanNumerals() { _fleetModules.Add(new Cognify.Fleet.FleetRomanModule()); return this; }

    /// <summary>ROUND 22 fleet — binary both ways.</summary>
    public FleetMindBuilder WithBinary() { _fleetModules.Add(new Cognify.Fleet.FleetBinaryModule()); return this; }

    /// <summary>ROUND 22 fleet — prime checks and factorizations.</summary>
    public FleetMindBuilder WithPrimeCheck() { _fleetModules.Add(new Cognify.Fleet.FleetPrimeModule()); return this; }

    /// <summary>ROUND 22 fleet — gcd and lcm.</summary>
    public FleetMindBuilder WithGcdLcm() { _fleetModules.Add(new Cognify.Fleet.FleetGcdLcmModule()); return this; }

    /// <summary>ROUND 22 fleet — percent-of arithmetic.</summary>
    public FleetMindBuilder WithPercentOf() { _fleetModules.Add(new Cognify.Fleet.FleetPercentModule()); return this; }

    /// <summary>ROUND 22 fleet — tip calculations.</summary>
    public FleetMindBuilder WithTipCalc() { _fleetModules.Add(new Cognify.Fleet.FleetTipModule()); return this; }

    /// <summary>ROUND 22 fleet — split the bill.</summary>
    public FleetMindBuilder WithSplitBill() { _fleetModules.Add(new Cognify.Fleet.FleetSplitModule()); return this; }

    /// <summary>ROUND 22 fleet — age from a birth year.</summary>
    public FleetMindBuilder WithAgeFromYear() { _fleetModules.Add(new Cognify.Fleet.FleetAgeModule()); return this; }

    /// <summary>ROUND 22 fleet — weekday of a date.</summary>
    public FleetMindBuilder WithWeekdayOf() { _fleetModules.Add(new Cognify.Fleet.FleetWeekdayModule()); return this; }

    /// <summary>ROUND 22 fleet — days between two dates.</summary>
    public FleetMindBuilder WithDaysBetween() { _fleetModules.Add(new Cognify.Fleet.FleetDaysBetweenModule()); return this; }

    /// <summary>ROUND 22 fleet — today's date.</summary>
    public FleetMindBuilder WithDateToday() { _fleetModules.Add(new Cognify.Fleet.FleetTodayModule()); return this; }

    /// <summary>ROUND 22 fleet — the notes companion.</summary>
    public FleetMindBuilder WithNoteKeeper() { _fleetModules.Add(new Cognify.Fleet.FleetNotesModule()); return this; }

    /// <summary>ROUND 22 fleet — the list companion.</summary>
    public FleetMindBuilder WithListBook() { _fleetModules.Add(new Cognify.Fleet.FleetListModule()); return this; }

    /// <summary>ROUND 22 fleet — pronouns the mind remembers.</summary>
    public FleetMindBuilder WithPronounBook() { _fleetModules.Add(new Cognify.Fleet.FleetPronounModule()); return this; }

    /// <summary>ROUND 22 fleet — riddles with an honest reveal.</summary>
    public FleetMindBuilder WithRiddleBook() { _fleetModules.Add(new Cognify.Fleet.FleetRiddleModule()); return this; }

    /// <summary>ROUND 22 fleet — number guess.</summary>
    public FleetMindBuilder WithNumberGuess() { _fleetModules.Add(new Cognify.Fleet.FleetNumberGuessModule()); return this; }

    /// <summary>ROUND 22 fleet — nicknames for names.</summary>
    public FleetMindBuilder WithNicknameForge() { _fleetModules.Add(new Cognify.Fleet.FleetNicknameModule()); return this; }

    /// <summary>ROUND 22 fleet — a rotation of clean jokes.</summary>
    public FleetMindBuilder WithJokeBook() { _fleetModules.Add(new Cognify.Fleet.FleetJokeModule()); return this; }

    /// <summary>ROUND 22 fleet — puns by topic.</summary>
    public FleetMindBuilder WithPunBook() { _fleetModules.Add(new Cognify.Fleet.FleetPunModule()); return this; }

    /// <summary>ROUND 22 fleet — the 8 ball's verdicts.</summary>
    public FleetMindBuilder WithMagic8ball() { _fleetModules.Add(new Cognify.Fleet.FleetMagic8Module()); return this; }

    /// <summary>ROUND 22 fleet — deterministic dice rolls.</summary>
    public FleetMindBuilder WithDiceRoller() { _fleetModules.Add(new Cognify.Fleet.FleetDiceModule()); return this; }

    /// <summary>ROUND 22 fleet — deterministic coin flips.</summary>
    public FleetMindBuilder WithCoinFlipper() { _fleetModules.Add(new Cognify.Fleet.FleetCoinModule()); return this; }

    /// <summary>ROUND 22 fleet — play a hand.</summary>
    public FleetMindBuilder WithRockPaperScissors() { _fleetModules.Add(new Cognify.Fleet.FleetRpsModule()); return this; }

    /// <summary>Builds the mind (core) and attaches the collected fleet
    /// modules — the exact moment the addons touch the core mind.</summary>
    public Mind Build()
    {
        var mind = _core.Build();
        mind.Fleet.AddRange(_fleetModules);
        return mind;
    }
}
