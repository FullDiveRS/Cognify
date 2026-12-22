using Cognify.Emotions;
using Cognify.Goals;
using Cognify.Learning;
using Cognify.Memory;
using Cognify.Persistence;
using Cognify.Personality;
using Cognify.Reasoning;
using Cognify.Thinking;

namespace Cognify.Core;

/// <summary>
/// Fluent builder for creating a <see cref="Mind"/>. Capabilities are opt-in:
/// only the modules you enable are attached.
///
/// <example>
/// <code>
/// var mind = MindBuilder.Create("Aria")
///     .Describe("A curious assistant")
///     .WithPersonality(p => p.Traits(openness: 0.9, extraversion: 0.7))
///     .WithEmotions(e => e.Intensity(0.9))
///     .WithReasoning()
///     .WithThinking()
///     .WithSelfLearning(l => l.Rate(0.1))
///     .WithMemory()
///     .WithGoals(g => g.AddGoal("learn", 0.8, "curiosity"))
///     .WithPersistence("aria.db")
///     .Build();
/// </code>
/// </example>
/// </summary>
public sealed class MindBuilder
{
    private readonly MindConfig _config = new();
    private readonly Dictionary<string, bool> _enabled = new();
    private readonly List<ICognitiveModule> _custom = new();
    private string _name = "Cognify";

    private MindBuilder() { }

    /// <summary>Starts building a mind with the given name.</summary>
    public static MindBuilder Create(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new MindConfigurationException("A mind needs a name.");
        return new MindBuilder { _name = name.Trim() };
    }

    /// <summary>Human-readable description of the mind's purpose.</summary>
    public MindBuilder Describe(string description)
    {
        _config.Description = description ?? string.Empty;
        return this;
    }

    // ------------------------------------------------------------------
    // Capability toggles
    // ------------------------------------------------------------------

    /// <summary>
    /// Enables the reasoning module (facts, rules, deduction / induction /
    /// abduction) and gives it its own ceiling on reasoning's OWN ladder
    /// (<see cref="ReasoningCeiling"/>, the mirror of the thinking one):
    /// <c>Only1</c> = Low only, … <c>Only5</c> = everything (default). The
    /// cap is exported with the model (<c>cognify.reasoning.ceiling</c>), so
    /// serving stacks can read it.
    /// </summary>
    public MindBuilder WithReasoning(Action<ReasoningOptions>? configure = null, bool enabled = true,
        ReasoningCeiling ceiling = ReasoningCeiling.Only5)
    {
        _enabled["reasoning"] = enabled;
        _config.Reasoning.UpTo(ceiling);
        _config.Reasoning.Enabled = enabled;   // keep the flag truthful — the GGUF exporter reads it
        configure?.Invoke(_config.Reasoning);
        return this;
    }

    /// <summary>
    /// Sets the cognitive effort for the WHOLE mind in one call: the
    /// thinking level AND the reasoning level, each only when that module is
    /// enabled in this builder. Reasoning owns its own
    /// <see cref="ReasoningLevel"/> ladder — rung for rung identical to the
    /// thinking one — so the requested level maps 1:1 onto both (and the
    /// ceiling maps onto <see cref="ReasoningCeiling"/>). One level lines up
    /// the effort of both: <c>.WithReasoning().WithThinking()
    /// .WithCognitiveLevel(ThinkingLevel.High)</c> thinks at High AND chains
    /// inferences at High (depth 8, 200-token trace).
    /// </summary>
    public MindBuilder WithCognitiveLevel(ThinkingLevel level, ThinkingCeiling ceiling = ThinkingCeiling.Only5)
    {
        if (_enabled.TryGetValue("thinking", out var thinking) && thinking)
            _config.Thinking.UpTo(ceiling).At(level);
        if (_enabled.TryGetValue("reasoning", out var reasoning) && reasoning)
            _config.Reasoning.UpTo(ceiling.FromThinking()).At(level.FromThinking());
        return this;
    }

    /// <summary>Enables the thinking module (chain of thought, deliberation, inner monologue).</summary>
    /// <param name="configure">Fine-tuning (level, tone, budget, ceiling).</param>
    /// <param name="enabled">The model's thinking switch — false means it cannot think before speaking at all.</param>
    /// <param name="ceiling">
    /// Hard cap on how far this model may ever think:
    /// <c>Only1</c> = Low only, <c>Only2</c> = up to Medium, <c>Only3</c> = up to High,
    /// <c>Only4</c> = up to Very High, <c>Only5</c> = everything (default).
    /// Requests above the cap are clamped down — e.g. a ceiling of Only3 asked
    /// for Max thinks at High. The cap is exported with the model
    /// (<c>cognify.thinking.ceiling</c>), so serving stacks can read it.
    /// </param>
    public MindBuilder WithThinking(Action<ThinkingOptions>? configure = null, bool enabled = true,
        ThinkingCeiling ceiling = ThinkingCeiling.Only5)
    {
        _enabled["thinking"] = enabled;
        _config.Thinking.UpTo(ceiling);
        _config.Thinking.Enabled = enabled;   // keep the flag truthful — the GGUF exporter reads it
        configure?.Invoke(_config.Thinking);
        return this;
    }

    /// <summary>
    /// Configures what the mind SHOWS in conversation — the presentation
    /// layer, separate from cognition:
    /// <code>
    /// .WithExpression(e => e.Feelings(true)   // announce feelings mechanically
    ///                    .FollowUps(false)    // never end replies with questions
    ///                    .Meta(true)          // hosts may print confidence/style/cycle
    ///                    .Thinking(true))     // hosts may show the thought trace
    /// </code>
    /// Defaults keep chat natural: feelings color wording silently, the
    /// state stays on <see cref="Mind.Feeling"/>, and internals stay on the
    /// response object.
    /// </summary>
    public MindBuilder WithExpression(Action<ExpressionOptions>? configure)
    {
        configure?.Invoke(_config.Expression);
        return this;
    }

    /// <summary>
    /// Configures how TALKATIVE the mind is and how much it collects from
    /// the conversation:
    /// <code>
    /// .WithConversational(c => c.rate(1.5)   // chattier, longer replies
    ///                         .understand()) // track how topics shift
    /// </code>
    /// <paramref name="configure"/> tunes <see cref="ConversationalOptions"/>:
    /// <c>rate(amount)</c> scales reply length (1.0 default; 1.5+ adds
    /// conversational sentences drawn from related knowledge, memories and
    /// the conversation itself), <c>understand()</c> keeps topic-shift notes
    /// so recall knows the SHAPE of the conversation, not just lines.
    /// </summary>
    public MindBuilder WithConversational(Action<ConversationalOptions>? configure = null)
    {
        configure?.Invoke(_config.Conversational);
        return this;
    }

    /// <summary>Enables the self-learning module (micro neural net + reinforcement + induction).</summary>
    public MindBuilder WithSelfLearning(Action<LearningOptions>? configure = null, bool enabled = true)
    {
        _enabled["learning"] = enabled;
        configure?.Invoke(_config.Learning);
        return this;
    }

    /// <summary>Enables the emotion module (appraisal, mood, decay).</summary>
    public MindBuilder WithEmotions(Action<EmotionOptions>? configure = null, bool enabled = true)
    {
        _enabled["emotions"] = enabled;
        configure?.Invoke(_config.Emotions);
        return this;
    }

    /// <summary>Enables the memory module (short-term, long-term, episodic + associations).</summary>
    public MindBuilder WithMemory(Action<MemoryOptions>? configure = null, bool enabled = true)
    {
        _enabled["memory"] = enabled;
        configure?.Invoke(_config.Memory);
        return this;
    }

    /// <summary>
    /// Configures the mind's neural language model architecture — the tiny
    /// GPT-style transformer that deep-trains on her observations and gets
    /// exported to llama.cpp. The hook for everything beyond the default:
    /// dims, heads, layers, context, seed, and the Loop Transformer
    /// (<c>Loop = 2</c> runs one block stack twice per pass — weight-tied
    /// recurrent depth, more "thinking" per token without more parameters).
    /// The model trains lazily from conversation or <c>TrainFile</c>, exactly
    /// like the default one; only the shape differs. Call before Build().
    /// </summary>
    public MindBuilder WithTransformer(Func<Cognify.Learning.TransformerConfig, Cognify.Learning.TransformerConfig> configure)
    {
        _config.Transformer = configure(_config.Transformer ?? new Cognify.Learning.TransformerConfig());
        return this;
    }

    /// <summary>Enables the goal module (drives, goals, planning).</summary>
    public MindBuilder WithGoals(Action<GoalOptions>? configure = null, bool enabled = true)
    {
        _enabled["goals"] = enabled;
        configure?.Invoke(_config.Goals);
        return this;
    }

    /// <summary>Enables the personality module (Big Five traits shaping behavior).</summary>
    public MindBuilder WithPersonality(Action<PersonalityOptions>? configure = null, bool enabled = true)
    {
        _enabled["personality"] = enabled;
        configure?.Invoke(_config.Personality);
        return this;
    }

    /// <summary>
    /// Sets the mind's gender identity: how it describes itself and the
    /// pronouns others use for it. Two presets exist —
    /// <c>.WithGender("girl", PronounSet.Female)</c> (she/her) and
    /// <c>.WithGender("boy", PronounSet.Male)</c> (he/him) — or leave the
    /// mind genderless entirely. they/them is NOT available as a mind's own
    /// pronoun set: it is reserved for describing other people whose gender
    /// the mind does not know. A mind without a gender never mentions one —
    /// behavior is unchanged.
    /// </summary>
    public MindBuilder WithGender(string identity, PronounSet? pronouns = null)
    {
        _config.Gender.Set(identity, pronouns);
        return this;
    }

    /// <summary>Sets the mind's gender identity via fluent configuration.</summary>
    public MindBuilder WithGender(Action<GenderOptions> configure)
    {
        configure?.Invoke(_config.Gender);
        return this;
    }

    /// <summary>Sets just the mind's pronoun set (no identity word).</summary>
    public MindBuilder WithPronouns(PronounSet pronouns)
    {
        _config.Gender.With(pronouns);
        return this;
    }

    /// <summary>
    /// Enables the vision module (scene analysis, object detection,
    /// captions). Assign <c>v.Backend = myIVisionBackend</c> for real image
    /// understanding.
    /// </summary>
    public MindBuilder WithVision(Action<VisionOptions>? configure = null, bool enabled = true)
    {
        _enabled["vision"] = enabled;
        configure?.Invoke(_config.Vision);
        return this;
    }

    /// <summary>
    /// Enables the audio module (sound classification, speech transcription).
    /// Assign <c>a.Backend = myIAudioBackend</c> for real speech recognition.
    /// </summary>
    public MindBuilder WithAudio(Action<AudioOptions>? configure = null, bool enabled = true)
    {
        _enabled["audio"] = enabled;
        configure?.Invoke(_config.Audio);
        return this;
    }

    /// <summary>
    /// Enables the embeddings module (semantic vectors, similarity search,
    /// semantic memory). Implements real hashed n-gram embeddings by default.
    /// </summary>
    public MindBuilder WithEmbeddings(Action<EmbeddingOptions>? configure = null, bool enabled = true)
    {
        _enabled["embeddings"] = enabled;
        configure?.Invoke(_config.Embeddings);
        return this;
    }

    /// <summary>
    /// Enables the multilingual module (language detection, phrasebook
    /// translation, auto-translation into the preferred language).
    /// </summary>
    public MindBuilder WithMultilingual(Action<MultilingualOptions>? configure = null, bool enabled = true)
    {
        _enabled["multilingual"] = enabled;
        configure?.Invoke(_config.Multilingual);
        return this;
    }

    /// <summary>
    /// Enables the tool-use module (tool registry, natural-language tool
    /// invocation, built-in clock/calculator/text-stats tools). Register
    /// your own tools on <c>mind.Tools.Registry</c> after building.
    /// </summary>
    public MindBuilder WithTools(Action<ToolOptions>? configure = null, bool enabled = true)
    {
        _enabled["tools"] = enabled;
        configure?.Invoke(_config.Tools);
        return this;
    }

    /// <summary>
    /// Enables the tool-use module AND registers the manual-only
    /// <c>web-search</c> tool (multi-engine chain: Google News → Wikipedia →
    /// Bing, unless a custom <c>Tools.WebSearchBackend</c> was assigned).
    /// Web search never fires on its own inside the cognitive cycle — it
    /// runs only when explicitly requested via <see cref="Mind.SearchWeb"/>
    /// or the demo's <c>/searchweb</c> command.
    /// </summary>
    public MindBuilder WithWebSearch(Action<ToolOptions>? configure = null, bool enabled = true)
    {
        _enabled["tools"] = enabled;
        _config.Tools.AllowWebSearch = enabled;
        configure?.Invoke(_config.Tools);
        return this;
    }

    /// <summary>
    /// Gives the mind AUTONOMOUS WEB LOOKUP — her own WebFetch. When a
    /// conversational topic is clearly outside her knowledge, she says so
    /// naturally ("I don't know much about X, but I'll search it and
    /// understand it a bit more"), looks it up herself, learns from the
    /// results, and answers from what she found. Registers the manual-only
    /// <c>web-search</c> and <c>web-fetch</c> tools too (so /searchweb and
    /// /explore keep working), but the auto path is the new ability: still
    /// guarded — one lookup per unfamiliar topic, no arithmetic/identity
    /// triggers, failed lookups stay silent. Requires the tools module.
    /// </summary>
    public MindBuilder WithAutoWebFetch(Action<ToolOptions>? configure = null, bool enabled = true)
    {
        _enabled["tools"] = enabled;
        _config.Tools.AllowWebSearch = true;
        _config.Tools.AutoFetchWeb = enabled;
        configure?.Invoke(_config.Tools);
        return this;
    }

    /// <summary>
    /// Enables the code module (code generation scaffolds + real static
    /// analysis of snippets).
    /// </summary>
    /// <summary>
    /// Enables the merged code capability: the code module (generate,
    /// analyze) AND the coding agent (plan → draft → audit → revise →
    /// verify) plus its ROUND 23 addon bundle. One flag drives both —
    /// <see cref="WithCodingAgent"/> is now an alias for this method.
    /// </summary>
    public MindBuilder WithCode(Action<CodeOptions>? configure = null, bool enabled = true)
    {
        _enabled["code"] = enabled;
        _enabled["coding_agent"] = enabled;
        configure?.Invoke(_config.Code);
        return this;
    }

    /// <summary>
    /// ROUND 25 — enables the twenty human-like skill modules (empathy,
    /// theory of mind, mentor, diplomacy, intuition/deliberation, wisdom...).
    /// Access via <c>mind.Skills.Pack</c>.
    /// </summary>
    public MindBuilder WithHumanSkills(bool enabled = true)
    {
        _enabled["human_skills"] = enabled;
        return this;
    }

    /// <summary>
    /// Enables the media generation module (image/video specs + real WAV
    /// synthesis for speech/audio). Assign <c>g.Backend = myIMediaBackend</c>
    /// for a real generator.
    /// </summary>
    public MindBuilder WithMediaGeneration(Action<GenerationOptions>? configure = null, bool enabled = true)
    {
        _enabled["generation"] = enabled;
        configure?.Invoke(_config.Generation);
        return this;
    }

    /// <summary>
    /// Enables the agentic-coding module: the plan → draft → audit → revise →
    /// verify loop for write/create/build code requests, with the trace in the response.
    /// </summary>
    /// <summary>
    /// ROUND 23 alias — merged with <see cref="WithCode"/>: enables the
    /// same single code capability (module + agent + addons). Kept for
    /// source compatibility; <see cref="Without"/>("coding_agent") maps
    /// to Without("code") the same way.
    /// </summary>
    public MindBuilder WithCodingAgent(Action<CodingAgentOptions>? configure = null, bool enabled = true)
    {
        _enabled["coding_agent"] = enabled;
        _enabled["code"] = enabled;
        configure?.Invoke(_config.CodingAgent);
        return this;
    }

    /// <summary>
    /// Enables the data-analytics module: CSV/TSV statistics, correlations,
    /// regression, outliers and document summaries for analyze/summarize requests.
    /// </summary>
    public MindBuilder WithDataAnalytics(Action<DataAnalyticsOptions>? configure = null, bool enabled = true)
    {
        _enabled["data_analytics"] = enabled;
        configure?.Invoke(_config.DataAnalytics);
        return this;
    }

    /// <summary>
    /// Enables the music module: composed pieces (mood, key, tempo) rendered
    /// as WAV audio plus a standard MIDI file for compose/song requests.
    /// </summary>
    public MindBuilder WithMusic(Action<MusicOptions>? configure = null, bool enabled = true)
    {
        _enabled["music"] = enabled;
        configure?.Invoke(_config.Music);
        return this;
    }

    /// <summary>
    /// Enables the DEFENSIVE security module: code audits with severity +
    /// fix per finding, password strength scoring, log anomaly screening.
    /// </summary>
    public MindBuilder WithSecurity(Action<SecurityOptions>? configure = null, bool enabled = true)
    {
        _enabled["security"] = enabled;
        configure?.Invoke(_config.Security);
        return this;
    }

    /// <summary>
    /// Enables the translation/transcription module: offline phrasebook
    /// translation (es/fr/de/zh) and small-vocabulary speech command recognition.
    /// Assign <c>t.Recognizer = mySpeechRecognizer</c> for audio recognition.
    /// </summary>
    public MindBuilder WithTranslation(Action<TranslationOptions>? configure = null, bool enabled = true)
    {
        _enabled["translation"] = enabled;
        configure?.Invoke(_config.Translation);
        return this;
    }

    /// <summary>Enables every core module with default options.</summary>
    public MindBuilder WithAllModules()
    {
        foreach (var key in new[] { "reasoning", "thinking", "learning", "emotions", "memory", "goals", "personality",
                                    "vision", "audio", "embeddings", "multilingual", "tools", "code", "generation",
                                    "coding_agent", "data_analytics", "music", "security", "translation" })
            _enabled[key] = true;
        return this;
    }

    /// <summary>
    /// Known capability names accepted by <see cref="Without"/> and <see cref="WithAllModules"/>.
    /// </summary>
    public static IReadOnlyCollection<string> KnownCapabilities { get; } = new[]
    {
        "reasoning", "thinking", "learning", "emotions", "memory", "goals", "personality",
        "vision", "audio", "embeddings", "multilingual", "tools", "code", "generation",
        "coding_agent", "data_analytics", "music", "security", "translation"
    };

    /// <summary>
    /// Turns capabilities <b>off</b>. Useful after <see cref="WithAllModules"/> to strip
    /// what you don't need:
    /// <code>
    /// var mind = MindBuilder.Create("ExampleAI")
    ///     .WithAllModules()
    ///     .Without("audio", "tools", "generation")
    ///     .Build();
    /// </code>
    /// Note the builder is opt-in by default — calling only
    /// <c>WithThinking().WithSelfLearning().WithMemory()</c> already excludes
    /// everything else, so <see cref="Without"/> is mainly for pruning a full set.
    /// </summary>
    public MindBuilder Without(params string[] capabilities)
    {
        if (capabilities is null || capabilities.Length == 0)
            throw new MindConfigurationException("Without() needs at least one capability name. " +
                $"Known: {string.Join(", ", KnownCapabilities)}");
        foreach (var raw in capabilities)
        {
            var key = raw?.Trim().ToLowerInvariant() ?? string.Empty;
            if (!KnownCapabilities.Contains(key))
                throw new MindConfigurationException(
                    $"Unknown capability '{raw}'. Known: {string.Join(", ", KnownCapabilities)}");
            _enabled[key] = false;
            // ROUND 23: the code capability is merged — either name clears both.
            if (key is "code" or "coding_agent")
            {
                _enabled["code"] = false;
                _enabled["coding_agent"] = false;
            }
        }
        return this;
    }

    // ------------------------------------------------------------------
    // Extension + persistence
    // ------------------------------------------------------------------

    /// <summary>Registers a custom cognitive module ("and more" — extend the mind your way).</summary>
    public MindBuilder WithModule(ICognitiveModule module)
    {
        if (module is null) throw new ArgumentNullException(nameof(module));
        _custom.Add(module);
        return this;
    }

    /// <summary>Configures SQLite persistence for save/load and optional auto-save.</summary>
    /// <param name="path">SQLite database file path.</param>
    /// <param name="autoSaveEveryCycles">Auto-save interval in cycles; 0 disables auto-save.</param>
    public MindBuilder WithPersistence(string path, int autoSaveEveryCycles = 0)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new MindConfigurationException("Persistence path cannot be empty.");
        _config.Persistence.SqlitePath = path;
        _config.Persistence.AutoSaveEveryCycles = autoSaveEveryCycles;
        return this;
    }

    /// <summary>
    /// Enables <b>lenient mode</b>: when a capability was not enabled at build
    /// time, its convenience methods degrade gracefully instead of throwing
    /// <see cref="MindConfigurationException"/> — you don't <i>need</i> a
    /// module like vision to keep talking to the mind:
    /// <list type="bullet">
    /// <item><c>See</c> / <c>Hear</c> still run the full cognitive cycle on the
    /// description (the mind registers it as plain text, minus scene/audio
    /// analysis).</item>
    /// <item><c>Teach</c> keeps the sentence as a plain memory and returns 0.</item>
    /// <item><c>Reinforce</c> still stirs the mind's emotions, but trains nothing.</item>
    /// <item><c>InvokeTool</c> returns a failed <c>ToolResult</c>.</item>
    /// <item><c>GenerateMedia</c> / <c>DetectLanguage</c> return null and
    /// <c>SemanticSimilarity</c> returns 0.</item>
    /// </list>
    /// Strict mode (the default) keeps throwing so misconfigurations are loud.
    /// </summary>
    public MindBuilder Lenient(bool lenient = true)
    {
        _config.LenientMode = lenient;
        return this;
    }

    // ------------------------------------------------------------------
    // Build / restore
    // ------------------------------------------------------------------

    /// <summary>Builds the mind. Throws <see cref="MindConfigurationException"/> on invalid config.</summary>
    private readonly List<Cognify.Fleet.MicroModule> _fleetModules = new();

    // ---- ROUND 22: the fleet (50 micro-modules) ---------------------

    /// <summary>ROUND 22 fleet — rhymes for common words.</summary>
    public MindBuilder WithRhymeBook() { _fleetModules.Add(new Cognify.Fleet.FleetRhymeModule()); return this; }

    /// <summary>ROUND 22 fleet — antonyms for common words.</summary>
    public MindBuilder WithOpposites() { _fleetModules.Add(new Cognify.Fleet.FleetOppositeModule()); return this; }

    /// <summary>ROUND 22 fleet — synonym suggestions.</summary>
    public MindBuilder WithSynonyms() { _fleetModules.Add(new Cognify.Fleet.FleetSynonymModule()); return this; }

    /// <summary>ROUND 22 fleet — a tiny EN table (ES/FR/DE/IT).</summary>
    public MindBuilder WithTranslator() { _fleetModules.Add(new Cognify.Fleet.FleetTranslateModule()); return this; }

    /// <summary>ROUND 22 fleet — what acronyms stand for.</summary>
    public MindBuilder WithAcronymMeanings() { _fleetModules.Add(new Cognify.Fleet.FleetAcronymMeaningModule()); return this; }

    /// <summary>ROUND 22 fleet — world capitals.</summary>
    public MindBuilder WithCapitalCities() { _fleetModules.Add(new Cognify.Fleet.FleetCapitalCityModule()); return this; }

    /// <summary>ROUND 22 fleet — currencies by country.</summary>
    public MindBuilder WithCurrencyBook() { _fleetModules.Add(new Cognify.Fleet.FleetCurrencyModule()); return this; }

    /// <summary>ROUND 22 fleet — spoken languages by country.</summary>
    public MindBuilder WithLanguageBook() { _fleetModules.Add(new Cognify.Fleet.FleetLanguageModule()); return this; }

    /// <summary>ROUND 22 fleet — emoji for common nouns.</summary>
    public MindBuilder WithEmojiBook() { _fleetModules.Add(new Cognify.Fleet.FleetEmojiModule()); return this; }

    /// <summary>ROUND 22 fleet — zodiac signs from birthdays.</summary>
    public MindBuilder WithZodiac() { _fleetModules.Add(new Cognify.Fleet.FleetZodiacModule()); return this; }

    /// <summary>ROUND 22 fleet — birthstones by month.</summary>
    public MindBuilder WithBirthstones() { _fleetModules.Add(new Cognify.Fleet.FleetBirthstoneModule()); return this; }

    /// <summary>ROUND 22 fleet — what mixed colors make.</summary>
    public MindBuilder WithColorMixing() { _fleetModules.Add(new Cognify.Fleet.FleetColorMixModule()); return this; }

    /// <summary>ROUND 22 fleet — ready metaphors.</summary>
    public MindBuilder WithMetaphors() { _fleetModules.Add(new Cognify.Fleet.FleetMetaphorModule()); return this; }

    /// <summary>ROUND 22 fleet — ready similes.</summary>
    public MindBuilder WithSimiles() { _fleetModules.Add(new Cognify.Fleet.FleetSimileModule()); return this; }

    /// <summary>ROUND 22 fleet — morse encoding A-Z, 0-9.</summary>
    public MindBuilder WithMorse() { _fleetModules.Add(new Cognify.Fleet.FleetMorseModule()); return this; }

    /// <summary>ROUND 22 fleet — spell a word letter by letter.</summary>
    public MindBuilder WithSpellingBee() { _fleetModules.Add(new Cognify.Fleet.FleetSpellingModule()); return this; }

    /// <summary>ROUND 22 fleet — leetspeak transforms.</summary>
    public MindBuilder WithLeetspeak() { _fleetModules.Add(new Cognify.Fleet.FleetLeetModule()); return this; }

    /// <summary>ROUND 22 fleet — pig latin transforms.</summary>
    public MindBuilder WithPigLatin() { _fleetModules.Add(new Cognify.Fleet.FleetPigLatinModule()); return this; }

    /// <summary>ROUND 22 fleet — say a word backwards.</summary>
    public MindBuilder WithBackwardsSpeaker() { _fleetModules.Add(new Cognify.Fleet.FleetBackwardsModule()); return this; }

    /// <summary>ROUND 22 fleet — build an acronym from a phrase.</summary>
    public MindBuilder WithAcronymMaker() { _fleetModules.Add(new Cognify.Fleet.FleetAcronymizeModule()); return this; }

    /// <summary>ROUND 22 fleet — count letters in a word.</summary>
    public MindBuilder WithLetterCounter() { _fleetModules.Add(new Cognify.Fleet.FleetLetterCountModule()); return this; }

    /// <summary>ROUND 22 fleet — count words in a sentence.</summary>
    public MindBuilder WithWordCounter() { _fleetModules.Add(new Cognify.Fleet.FleetWordCountModule()); return this; }

    /// <summary>ROUND 22 fleet — palindrome checks.</summary>
    public MindBuilder WithPalindromeCheck() { _fleetModules.Add(new Cognify.Fleet.FleetPalindromeModule()); return this; }

    /// <summary>ROUND 22 fleet — plural forms with rules.</summary>
    public MindBuilder WithPluralizer() { _fleetModules.Add(new Cognify.Fleet.FleetPluralizeModule()); return this; }

    /// <summary>ROUND 22 fleet — SHOUT a phrase.</summary>
    public MindBuilder WithShouter() { _fleetModules.Add(new Cognify.Fleet.FleetShoutModule()); return this; }

    /// <summary>ROUND 22 fleet — whisper a phrase.</summary>
    public MindBuilder WithWhisperer() { _fleetModules.Add(new Cognify.Fleet.FleetWhisperModule()); return this; }

    /// <summary>ROUND 22 fleet — reading-time estimates.</summary>
    public MindBuilder WithReadingTime() { _fleetModules.Add(new Cognify.Fleet.FleetReadingTimeModule()); return this; }

    /// <summary>ROUND 22 fleet — roman numerals both ways.</summary>
    public MindBuilder WithRomanNumerals() { _fleetModules.Add(new Cognify.Fleet.FleetRomanModule()); return this; }

    /// <summary>ROUND 22 fleet — binary both ways.</summary>
    public MindBuilder WithBinary() { _fleetModules.Add(new Cognify.Fleet.FleetBinaryModule()); return this; }

    /// <summary>ROUND 22 fleet — primality + factors.</summary>
    public MindBuilder WithPrimeCheck() { _fleetModules.Add(new Cognify.Fleet.FleetPrimeModule()); return this; }

    /// <summary>ROUND 22 fleet — gcd and lcm.</summary>
    public MindBuilder WithGcdLcm() { _fleetModules.Add(new Cognify.Fleet.FleetGcdLcmModule()); return this; }

    /// <summary>ROUND 22 fleet — 'what percent of A is B'.</summary>
    public MindBuilder WithPercentOf() { _fleetModules.Add(new Cognify.Fleet.FleetPercentModule()); return this; }

    /// <summary>ROUND 22 fleet — tip + total.</summary>
    public MindBuilder WithTipCalc() { _fleetModules.Add(new Cognify.Fleet.FleetTipModule()); return this; }

    /// <summary>ROUND 22 fleet — split a bill N ways.</summary>
    public MindBuilder WithSplitBill() { _fleetModules.Add(new Cognify.Fleet.FleetSplitModule()); return this; }

    /// <summary>ROUND 22 fleet — age from a birth year.</summary>
    public MindBuilder WithAgeFromYear() { _fleetModules.Add(new Cognify.Fleet.FleetAgeModule()); return this; }

    /// <summary>ROUND 22 fleet — weekday of a date.</summary>
    public MindBuilder WithWeekdayOf() { _fleetModules.Add(new Cognify.Fleet.FleetWeekdayModule()); return this; }

    /// <summary>ROUND 22 fleet — days between two dates.</summary>
    public MindBuilder WithDaysBetween() { _fleetModules.Add(new Cognify.Fleet.FleetDaysBetweenModule()); return this; }

    /// <summary>ROUND 22 fleet — today's date.</summary>
    public MindBuilder WithDateToday() { _fleetModules.Add(new Cognify.Fleet.FleetTodayModule()); return this; }

    /// <summary>ROUND 22 fleet — note to self + recall.</summary>
    public MindBuilder WithNoteKeeper() { _fleetModules.Add(new Cognify.Fleet.FleetNotesModule()); return this; }

    /// <summary>ROUND 22 fleet — a personal list.</summary>
    public MindBuilder WithListBook() { _fleetModules.Add(new Cognify.Fleet.FleetListModule()); return this; }

    /// <summary>ROUND 22 fleet — store + recall pronouns.</summary>
    public MindBuilder WithPronounBook() { _fleetModules.Add(new Cognify.Fleet.FleetPronounModule()); return this; }

    /// <summary>ROUND 22 fleet — riddles with revealable answers.</summary>
    public MindBuilder WithRiddleBook() { _fleetModules.Add(new Cognify.Fleet.FleetRiddleModule()); return this; }

    /// <summary>ROUND 22 fleet — higher/lower guessing game.</summary>
    public MindBuilder WithNumberGuess() { _fleetModules.Add(new Cognify.Fleet.FleetNumberGuessModule()); return this; }

    /// <summary>ROUND 22 fleet — nicknames for names.</summary>
    public MindBuilder WithNicknameForge() { _fleetModules.Add(new Cognify.Fleet.FleetNicknameModule()); return this; }

    /// <summary>ROUND 22 fleet — a rotation of clean jokes.</summary>
    public MindBuilder WithJokeBook() { _fleetModules.Add(new Cognify.Fleet.FleetJokeModule()); return this; }

    /// <summary>ROUND 22 fleet — puns by topic.</summary>
    public MindBuilder WithPunBook() { _fleetModules.Add(new Cognify.Fleet.FleetPunModule()); return this; }

    /// <summary>ROUND 22 fleet — the 8 ball's verdicts.</summary>
    public MindBuilder WithMagic8ball() { _fleetModules.Add(new Cognify.Fleet.FleetMagic8Module()); return this; }

    /// <summary>ROUND 22 fleet — deterministic dice rolls.</summary>
    public MindBuilder WithDiceRoller() { _fleetModules.Add(new Cognify.Fleet.FleetDiceModule()); return this; }

    /// <summary>ROUND 22 fleet — deterministic coin flips.</summary>
    public MindBuilder WithCoinFlipper() { _fleetModules.Add(new Cognify.Fleet.FleetCoinModule()); return this; }

    /// <summary>ROUND 22 fleet — play a hand.</summary>
    public MindBuilder WithRockPaperScissors() { _fleetModules.Add(new Cognify.Fleet.FleetRpsModule()); return this; }

    public Mind Build()
    {
        _config.Name = _name;
        Validate();

        var modules = new List<ICognitiveModule>();
        if (_enabled.GetValueOrDefault("personality")) modules.Add(new PersonalityModule(_config.Personality));
        if (_enabled.GetValueOrDefault("memory")) modules.Add(new MemoryModule(_config.Memory));
        if (_enabled.GetValueOrDefault("emotions")) modules.Add(new EmotionModule(_config.Emotions));
        if (_enabled.GetValueOrDefault("reasoning")) modules.Add(new ReasoningModule(_config.Reasoning));
        if (_enabled.GetValueOrDefault("goals")) modules.Add(new GoalModule(_config.Goals));
        if (_enabled.GetValueOrDefault("thinking")) modules.Add(new ThinkingModule(_config.Thinking));
        if (_enabled.GetValueOrDefault("learning"))
        {
            modules.Add(new SelfLearningModule(_config.Learning));
            // Self-improvement rides on the learning capability: it grades
            // spoken replies from implied user feedback and feeds the hybrid
            // engine, so Without("learning") removes both together.
            modules.Add(new Cognify.Learning.SelfImprovementModule());
        }

        if (_enabled.GetValueOrDefault("human_skills"))
            modules.Add(new Cognify.Skills.HumanSkillsModule());

        // Capability extensions (perception + action).
        if (_enabled.GetValueOrDefault("vision"))
            modules.Add(new Cognify.Perception.VisionModule(_config.Vision,
                _config.Vision.Backend as Cognify.Perception.IVisionBackend));
        if (_enabled.GetValueOrDefault("audio"))
            modules.Add(new Cognify.Audio.AudioModule(_config.Audio,
                _config.Audio.Backend as Cognify.Audio.IAudioBackend));
        if (_enabled.GetValueOrDefault("embeddings"))
            modules.Add(new Cognify.Embeddings.EmbeddingModule(_config.Embeddings));
        if (_enabled.GetValueOrDefault("multilingual"))
            modules.Add(new Cognify.Multilingual.MultilingualModule(_config.Multilingual));
        if (_enabled.GetValueOrDefault("tools"))
            modules.Add(new Cognify.Tools.ToolModule(_config.Tools));
        if (_enabled.GetValueOrDefault("code"))
            modules.Add(new Cognify.Code.CodeModule(_config.Code));
        if (_enabled.GetValueOrDefault("generation"))
            modules.Add(new Cognify.Generation.MediaGenerationModule(_config.Generation));
        // ROUND 23: the merged code capability — one flag, both modules.
        if (_enabled.GetValueOrDefault("coding_agent") || _enabled.GetValueOrDefault("code"))
            modules.Add(new Cognify.CodingAgent.CodingAgentModule());
        if (_enabled.GetValueOrDefault("data_analytics"))
            modules.Add(new Cognify.DataAnalytics.DataAnalyticsModule());
        if (_enabled.GetValueOrDefault("music"))
            modules.Add(new Cognify.Music.MusicModule());
        if (_enabled.GetValueOrDefault("security"))
            modules.Add(new Cognify.Security.SecurityModule());
        if (_enabled.GetValueOrDefault("translation"))
            modules.Add(new Cognify.Translation.TranslationModule());

        modules.AddRange(_custom);

        int seed = _config.Learning.Seed;
        var mind = new Mind(_config, modules, seed);

        // Register the manual-only web tools when enabled. They are
        // explicitly NOT auto-invocable — see WebSearchTool.ManualOnly and
        // WebFetchTool.ManualOnly (the AutoFetchWeb gap-lookup path is a
        // separate, explicit builder decision, not a trigger phrase).
        if (_config.Tools.AllowWebSearch && mind.Tools is { } tools)
        {
            if (tools.Registry.Get("web-search") is null)
                tools.Registry.Register(new Cognify.Tools.WebSearchTool(
                    _config.Tools.WebSearchBackend as Cognify.Tools.IWebSearchBackend,
                    pageFetcher: _config.Tools.WebPageFetcher as Cognify.Tools.IWebPageFetcher,
                    exploration: _config.Tools.WebExploration));
            if (tools.Registry.Get("web-fetch") is null)
                tools.Registry.Register(new Cognify.Tools.WebFetchTool(
                    fetcher: _config.Tools.WebPageFetcher as Cognify.Tools.IWebPageFetcher));
            if (tools.Registry.Get("web-explore") is null)
                tools.Registry.Register(new Cognify.Tools.WebExploreTool(
                    _config.Tools.WebPageFetcher as Cognify.Tools.IWebPageFetcher,
                    _config.Tools.WebExploration));
        }

        if (_config.Persistence.SqlitePath is { } path)
        {
            mind.Store = new SqliteMindStore(path);
            // Database output at build time: the SQLite file (schema + initial
            // state) exists the moment the mind is built, so the AI model uses
            // SQLite from its very first cycle and Restore(path) works even
            // before the first explicit save.
            mind.Store.Save(MindSnapshot.Capture(mind));
        }

                mind.Fleet.AddRange(_fleetModules); // ROUND 22: attach the fleet
        return mind;
    }

    /// <summary>
    /// Restores a previously saved mind from a SQLite file. The mind is rebuilt
    /// with the full standard module set and its saved state is re-applied.
    /// </summary>
    public static Mind Restore(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new MindConfigurationException("Restore path cannot be empty.");
        if (!File.Exists(path))
            throw new PersistenceException($"No mind found at '{path}'.");

        var store = new SqliteMindStore(path);
        var snapshot = store.Load();

        var builder = Create(string.IsNullOrWhiteSpace(snapshot.Name) ? "Restored" : snapshot.Name)
            .Describe(snapshot.Description)
            .WithAllModules();

        var mind = builder.Build();
        snapshot.ApplyTo(mind);
        mind.Store = store;
        return mind;
    }

    private void Validate()
    {
        foreach (var (key, enabled) in _enabled.Where(kv => kv.Value))
        {
            _ = key switch
            {
                "reasoning" or "thinking" or "learning" or "emotions" or
                "memory" or "goals" or "personality" or
                "vision" or "audio" or "embeddings" or "multilingual" or
                "tools" or "code" or "generation" or
                "coding_agent" or "data_analytics" or "music" or
                "security" or "translation" or "human_skills" => true,
                _ => throw new MindConfigurationException($"Unknown capability '{key}'.")
            };
        }

        if (_config.Learning.FeatureDim < 8)
            throw new MindConfigurationException("Learning.FeatureDim must be at least 8.");
        if (_config.Learning.HiddenUnits < 2)
            throw new MindConfigurationException("Learning.HiddenUnits must be at least 2.");
        if (_config.Memory.ShortTermCapacity < 1)
            throw new MindConfigurationException("Memory.ShortTermCapacity must be at least 1.");
        if (_config.Embeddings.Dimensions < 16)
            throw new MindConfigurationException("Embeddings.Dimensions must be at least 16.");
        if (_config.Embeddings.Capacity < 1)
            throw new MindConfigurationException("Embeddings.Capacity must be at least 1.");
        if (_config.Generation.SampleRate < 1000)
            throw new MindConfigurationException("Generation.SampleRate must be at least 1000 Hz.");
        if (string.IsNullOrWhiteSpace(_config.Multilingual.PreferredLanguage))
            throw new MindConfigurationException("Multilingual.PreferredLanguage cannot be empty.");
    }
}
