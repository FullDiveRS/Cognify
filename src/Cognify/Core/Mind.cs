using System.Diagnostics;
using System.Text.RegularExpressions;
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
/// The central cognitive kernel. A <see cref="Mind"/> hosts a set of pluggable
/// cognitive modules and runs a structured cognitive cycle for every stimulus:
///
///   perceive -> remember -> feel -> reason -> pursue goals -> think -> learn -> respond
///
/// Modules are optional: build the mind with only the capabilities you want
/// via <see cref="MindBuilder"/>.
/// </summary>
public sealed class Mind : IDisposable
{
    private readonly object _gate = new();
    private readonly List<ICognitiveModule> _modules = new();
    private readonly Random _random;
    private readonly Stopwatch _clock = new();
    private int _cycles;

    /// <summary>Micro modules registry (round 30):
    /// mind.ExtraModules.WithCoinFlipper();</summary>
    public ExtraModules ExtraModules { get; }

    internal Mind(MindConfig config, IEnumerable<ICognitiveModule> modules, int seed)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        Id = $"mind-{Guid.NewGuid():N}";
        _random = new Random(seed);
        ExtraModules = new ExtraModules(this);
        NeuralLanguageModel = new TransformerLM(config.Transformer);
        _modules.AddRange(modules);
        foreach (var m in _modules) m.Attach(this);
        _modules.Sort((a, b) => a.Order.CompareTo(b.Order));
    }

    /// <summary>Unique identifier of this mind instance.</summary>
    public string Id { get; }

    /// <summary>The mind's display name.</summary>
    public string Name => Config.Name;
    // ROUND 22 fleet; ROUND 36: the runner is the core-owned MindFleet
    // contract — the module CLASSES and the with_* builder surface live in
    // Cognify.Extension.Addons (FleetMindBuilder), so a mind built without
    // the addons carries an empty fleet, honestly.
    public Cognify.Core.MindFleet Fleet { get; } = new();
    public Dictionary<string, object> FleetState { get; } = new();
    /// <summary>ROUND 36 — the honest WithDepthDistillation build report
    /// (null when the builder module was not used).</summary>
    public string? DepthDistillationReport { get; set; }
    private readonly List<double> _confidenceLog = new();
    private readonly List<string> _toolLog = new();

    /// <summary>Reasoning addon — flip forward-chaining induction at runtime.</summary>
    public void SetInduction(bool on) => Config.Reasoning.AllowInduction = on;

    /// <summary>Tools addon — invocation names in call order.</summary>
    public IReadOnlyList<string> ToolAudit() => _toolLog;

    /// <summary>Uncertainty addon — mean of the last 10 confidences minus
    /// the mean of everything before them (positive = warming up).</summary>
    public double ConfidenceTrend()
    {
        if (_confidenceLog.Count < 4) return 0.0;
        var recent = _confidenceLog.Skip(Math.Max(0, _confidenceLog.Count - 10)).Average();
        var earlier = _confidenceLog.Take(Math.Max(1, _confidenceLog.Count - 10)).Average();
        return recent - earlier;
    }

    /// <summary>Core addon — a one-dictionary look at the mind's size.</summary>
    public Dictionary<string, object> StatsSnapshot() => new()
    {
        ["cycles"] = CycleCount,
        ["facts"] = Knowledge?.FactCount ?? 0,
        ["fleet_modules"] = Fleet.Count,
        ["tools_used"] = _toolLog.Count,
    };

    /// <summary>The configuration used to build this mind.</summary>
    public MindConfig Config { get; }

    /// <summary>
    /// True when lenient mode is on: calls into capabilities that were not
    /// enabled (See, Hear, Teach, Reinforce, InvokeTool, GenerateMedia,
    /// DetectLanguage, SemanticSimilarity) degrade gracefully instead of
    /// throwing <see cref="MindConfigurationException"/>.
    /// </summary>
    public bool Lenient => Config.LenientMode;

    /// <summary>All attached modules, sorted by execution order.</summary>
    public IReadOnlyList<ICognitiveModule> Modules => _modules;

    /// <summary>Total cognitive cycles executed so far.</summary>
    public int CycleCount { get { lock (_gate) return _cycles; } }

    // ------------------------------------------------------------------
    // Typed accessors — null when the capability was not enabled at build time.
    // ------------------------------------------------------------------

    /// <summary>Emotional state of the mind (null if emotions are disabled).</summary>
    public EmotionalState? EmotionalState => Module<EmotionModule>()?.Current;

    /// <summary>
    /// Developer-facing snapshot of how the mind feels RIGHT NOW — the
    /// programmatic read of what chat no longer announces. Null when the
    /// emotion module is disabled.
    /// <code>
    /// Console.WriteLine(yume.Feeling?.CurrentStatus);
    /// // "feeling anticipation (intensity 0.15) - mood positive (+0.00)"
    /// </code>
    /// </summary>
    public FeelingSnapshot? Feeling => EmotionalState is { } state ? FeelingSnapshot.From(state) : null;

    /// <summary>Knowledge base (null if reasoning is disabled).</summary>
    public KnowledgeBase? Knowledge => Module<ReasoningModule>()?.Knowledge;

    /// <summary>ROUND 23 — the merged code capability's agent half
    /// (null until WithCode()/WithCodingAgent() is used).</summary>

    /// <summary>ROUND 25 — the human-skills module (null until
    /// WithHumanSkills() is used).</summary>

    /// <summary>Reasoning module (null if reasoning is disabled).</summary>
    public ReasoningModule? Reasoning => Module<ReasoningModule>();

    /// <summary>Memory system (null if memory is disabled).</summary>
    public MemoryModule? Memory => Module<MemoryModule>();

    /// <summary>Goal/motivation system (null if goals are disabled).</summary>
    public GoalModule? GoalSystem => Module<GoalModule>();

    /// <summary>Self-learning system (null if learning is disabled).</summary>
    public SelfLearningModule? Learning => Module<SelfLearningModule>();

    /// <summary>
    /// The mind's growing word vocabulary — words picked up from the user
    /// while talking (null when self-learning is disabled).
    /// </summary>
    public Lexicon? Lexicon => Learning?.Lexicon;

    /// <summary>Inner monologue stream (null if thinking is disabled).</summary>
    public ThoughtStream? Stream => Module<ThinkingModule>()?.Stream;

    // Rounds 15-17 state: input guards, preferences, patience, joke
    // feedback and the quiz book (spaced repetition over taught facts).
    private string _lastInput = "";
    private int _repeatCount;
    private string? _lastQuestion;
    private int _questionRepeat;
    private bool _lastWasJoke;
    private readonly QuizBook _quiz = new();

    /// <summary>FEATURE 79 — the speaker's likes and dislikes.</summary>
    public PreferenceBook Preferences { get; } = new();

    // Rounds 18-19 state: freshness tracking, hypothesis and name books,
    // assumptions, reading-level mode, session digest.
    private readonly HashSet<string> _knownFactKeys = new();
    private readonly HashSet<string> _factsThisSession = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _assumptions = new();
    private bool _simplifyMode;
    private int _digestCounter;
    private string? _digest;
    public HypothesisBook Hypotheses { get; } = new();
    public NameBook Names { get; } = new();
    private int _ackCounter;
    private int _promiseCounter;
    private readonly HashSet<string> _persons = new(StringComparer.OrdinalIgnoreCase);
    private string? _foldNote;

    /// <summary>
    /// The thinking module (null if thinking is disabled) — its
    /// <see cref="Thinking.ThinkingModule.LastThoughts"/> holds the thought
    /// generator's silent self-talk from the last cycle, produced BEFORE the
    /// mind spoke. Hosts show it only when
    /// <see cref="ExpressionOptions.ShowThinking"/> is on.
    /// </summary>
    public ThinkingModule? Thinking => Module<ThinkingModule>();

    /// <summary>
    /// Sets the thinking TOKEN budget for ONE level at runtime — the ladder
    /// from Low up to Max, or up to the ceiling's top level when a clamp is
    /// set (the level is clamped first, so a Max budget on an Only2-capped
    /// model lands on Medium). The level's budget sizes the generated
    /// thought set (roughly tokens/50 thoughts, 1..10); under automatic
    /// thinking the resolver only picks the level and this budget follows.
    /// A global budget set through the options' <c>Budget(int)</c> wins
    /// over per-level entries. Chains.
    /// </summary>
    public Mind SetThinkingBudget(ThinkingLevel level, int tokens)
    {
        Config.Thinking.Budget(level, tokens);
        return this;
    }

    /// <summary>The thinking tokens the given level may spend right now.</summary>
    public int ThinkingTokensFor(ThinkingLevel level) => Config.Thinking.TokensFor(level);

    /// <summary>Personality traits (null if personality is disabled).</summary>
    public BigFiveTraits? Personality => Module<PersonalityModule>()?.Traits;

    /// <summary>Vision system (null if vision is disabled).</summary>
    public Cognify.Perception.VisionModule? Vision => Module<Cognify.Perception.VisionModule>();

    /// <summary>Auditory system (null if audio is disabled).</summary>
    public Cognify.Audio.AudioModule? Hearing => Module<Cognify.Audio.AudioModule>();

    /// <summary>Semantic embeddings system (null if embeddings are disabled).</summary>

    /// <summary>Multilingual system (null if multilingual is disabled).</summary>

    /// <summary>Tool-use system (null if tools are disabled).</summary>
    public Cognify.Tools.ToolModule? Tools => Module<Cognify.Tools.ToolModule>();

    /// <summary>Code system (null if the code module is disabled).</summary>

    /// <summary>Media generation system (null if generation is disabled).</summary>
    public Cognify.Generation.MediaGenerationModule? MediaGeneration => Module<Cognify.Generation.MediaGenerationModule>();

    /// <summary>Active SQLite store (null if persistence was not configured).</summary>
    public SqliteMindStore? Store { get; internal set; }

    /// <summary>The last response produced by this mind.</summary>
    public MindResponse? LastResponse { get; private set; }

    /// <summary>Bound .gguf model file for the mindbuilder tool's tensor
    /// surgery (option 2). Set via MindBuilder.WithGgufModel(path).</summary>
    public string? GgufModelPath { get; set; }

    /// <summary>
    /// The mind's trained vocabulary — sayings it learned through
    /// <see cref="Train"/> and may speak in its own voice later. Every
    /// trained saying widens what the mind can say, which is the main lever
    /// against repeating the same few sentences.
    /// </summary>
    public PhrasePool Phrases { get; } = new();

    /// <summary>
    /// The trained dialogue book: (user utterance → reply) exemplars the
    /// mind retrieves at reply time. Structured dialogue turns
    /// (<see cref="ObserveDialogue"/>) and <c>#dialog</c>/<c>#think</c>
    /// corpus directives land here, so a corpus-trained mind KNOWS how to
    /// respond to "hello" / "how are you" crisp and on-target — retrieval
    /// beats re-deriving a greeting from word statistics on a small model.
    /// </summary>
    public Cognify.Learning.DialogueBook Dialogues { get; } = new();

    /// <summary>
    /// Words taught with an explicit meaning (via
    /// <see cref="Train(string, string)"/> or <c>#vocab</c> corpus
    /// directives): word → the meaning phrase the mind can recite when
    /// asked. Teaching a word grows BOTH language models' vocabulary, files
    /// the meaning as knowledge and memory, and trains the Q/A arc
    /// ("what does honey mean" → "honey is sweet") so a served GGUF answers
    /// it too.
    /// </summary>
    public IReadOnlyDictionary<string, string> Meanings => _meanings;
    private readonly Dictionary<string, string> _meanings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The synonym table: word → synonym, trained via the
    /// <c>#synonym a = b</c> corpus directive. Two uses: the augmentation
    /// methods draw from it during deep training (so "hi there" also trains
    /// as "hello there" and a tiny corpus stops overfitting to one spelling),
    /// and dialogue matching can treat the pair as interchangeable.
    /// </summary>
    public IReadOnlyDictionary<string, string> Synonyms => _synonyms;
    private readonly Dictionary<string, string> _synonyms = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The mind's n-gram language model — its statistical next-token predictor.
    /// It observes everything the mind reads and says (user turns, replies,
    /// taught facts, trained corpora, web results) and provides fluency
    /// scoring for deliberation plus literal next-token predictions.
    /// Always available; persists with the mind's snapshot.
    /// </summary>
    public Cognify.Learning.NextTokenModel LanguageModel { get; } = new();

    /// <summary>
    /// The mind's neural language model — a tiny decoder-only TRANSFORMER
    /// (the same architecture family as GPT: multi-head causal self-attention,
    /// GELU feed-forwards, learned positional embeddings, Adam-trained with
    /// full backpropagation — all pure C#, no external ML runtime).
    /// It observes the same text stream as <see cref="LanguageModel"/> and
    /// trains lazily: automatically once enough new language accumulates, or
    /// explicitly via <see cref="TrainDeepModel"/> (the demo's /trainbrain).
    /// Prediction blends both models through <see cref="Cognify.Learning.HybridNextToken"/>.
    /// Persists with the mind's snapshot.
    /// </summary>
    public Cognify.Learning.TransformerLM NeuralLanguageModel { get; internal set; }

    // Built once per mind from Config.Transformer (null = the tiny default).

    /// <summary>Self-improvement system (null if learning is disabled).</summary>
    public Cognify.Learning.SelfImprovementModule? SelfImprovement =>
        Module<Cognify.Learning.SelfImprovementModule>();

    // ------------------------------------------------------------------
    // Gender identity
    // ------------------------------------------------------------------

    /// <summary>The mind's gender identity word ("" when none was configured).</summary>
    public string GenderIdentity => Config.Gender.Identity;

    /// <summary>The pronoun set others use for the mind (Unspecified when none was configured).</summary>
    public PronounSet Pronouns => Config.Gender.Pronouns;

    /// <summary>
    /// Sets the mind's gender identity at runtime — e.g. once the conversation
    /// revealed how the mind should see itself or be addressed. Applies with
    /// the next save, and shows up in <see cref="DescribeSelf"/> and the
    /// answer to "who are you?" immediately.
    /// </summary>
    public void SetGender(string identity, PronounSet? pronouns = null) =>
        Config.Gender.Set(identity, pronouns);

    /// <summary>Sets just the mind's pronoun set at runtime.</summary>
    public void SetPronouns(PronounSet pronouns) => Config.Gender.With(pronouns);

    /// <summary>
    /// The gender clause the mind uses when describing itself — "I am a girl,
    /// and I go by she/her pronouns." — or "" when no gender was configured,
    /// in which case self-description stays exactly what it used to be.
    /// </summary>
    public string GenderClause
    {
        get
        {
            var g = Config.Gender;
            string identityPart = "";
            if (!string.IsNullOrWhiteSpace(g.Identity))
            {
                var word = g.Identity.Trim();
                identityPart = StartsWithArticle(word) ? $"I am {word}" : $"I am {Article(word)} {word}";
            }
            string pronounPart = g.Pronouns.IsUnspecified
                ? ""
                : $"I go by {g.Pronouns.Subject}/{g.Pronouns.Object} pronouns";
            if (identityPart.Length > 0 && pronounPart.Length > 0) return $"{identityPart}, and {pronounPart}.";
            if (identityPart.Length > 0) return identityPart + ".";
            if (pronounPart.Length > 0) return pronounPart + ".";
            return "";
        }
    }

    /// <summary>
    /// A first-person self-introduction: name, purpose, gender (when the mind
    /// has one) and current mood. This is also what the mind answers to
    /// "who are you?" / "introduce yourself".
    /// </summary>
    public string DescribeSelf()
    {
        var name = Name;
        var desc = Config.Description;
        string self;
        if (string.IsNullOrWhiteSpace(desc))
            self = $"I am {name}, a mind built with Cognify";
        else if (desc.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            self = desc.TrimEnd('.', '!');
        else
            self = $"I am {name} - {desc}";

        var parts = new List<string> { self + "." };
        var clause = GenderClause;
        if (clause.Length > 0) parts.Add(clause);
        // The numeric feeling readout is developer-facing introspection —
        // shown in chat only when Expression.ShowFeelingReads is on. The
        // live state stays on <see cref="Feeling"/> regardless.
        if (Config.Expression.ShowFeelingReads)
        {
            var feeling = EmotionalState?.Describe();
            if (feeling is not null) parts.Add($"Right now {feeling}.");
        }
        return string.Join(" ", parts);
    }

    private static bool StartsWithArticle(string word) =>
        word.StartsWith("a ", StringComparison.OrdinalIgnoreCase) ||
        word.StartsWith("an ", StringComparison.OrdinalIgnoreCase) ||
        word.StartsWith("the ", StringComparison.OrdinalIgnoreCase);

    private static string Article(string word) =>
        "aeiou".Contains(char.ToLowerInvariant(word[0])) ? "an" : "a";

    // ------------------------------------------------------------------
    // Events
    // ------------------------------------------------------------------

    /// <summary>Raised after every completed cognitive cycle.</summary>
    public event EventHandler<CycleEventArgs>? CycleCompleted;

    /// <summary>Raised when an emotion meaningfully changes.</summary>
    public event EventHandler<EmotionChangedEventArgs>? EmotionChanged;

    /// <summary>Raised for every step of the inner monologue.</summary>
    public event EventHandler<ThoughtProducedEventArgs>? ThoughtProduced;

    /// <summary>Raised when memories are recalled during a cycle.</summary>
    public event EventHandler<MemoryRecalledEventArgs>? MemoryRecalled;

    /// <summary>Raised when a goal changes.</summary>
    public event EventHandler<GoalUpdatedEventArgs>? GoalUpdated;

    /// <summary>Raised whenever the mind learns from feedback.</summary>
    public event EventHandler<LearnedEventArgs>? Learned;

    /// <summary>Raised when a module throws during a cycle (the cycle continues).</summary>
    public event EventHandler<ModuleErrorEventArgs>? ModuleError;

    /// <summary>Raised when a tool is invoked during a cycle.</summary>
    public event EventHandler<ToolInvokedEventArgs>? ToolInvoked;

    /// <summary>Raised when a media artifact is generated.</summary>
    public event EventHandler<MediaGeneratedEventArgs>? MediaGenerated;

    internal void RaiseEmotionChanged(EmotionType e, double intensity, double valence) =>
        EmotionChanged?.Invoke(this, new EmotionChangedEventArgs(e, intensity, valence));

    internal void RaiseThoughtProduced(ThoughtStep step) =>
        ThoughtProduced?.Invoke(this, new ThoughtProducedEventArgs(step));

    internal void RaiseMemoryRecalled(IReadOnlyList<MemoryRecord> memories) =>
        MemoryRecalled?.Invoke(this, new MemoryRecalledEventArgs(memories));

    internal void RaiseGoalUpdated(Goal goal, string change) =>
        GoalUpdated?.Invoke(this, new GoalUpdatedEventArgs(goal, change));

    internal void RaiseLearned(LearnedEventArgs args) => Learned?.Invoke(this, args);

    internal void RaiseCycleCompleted(MindResponse response) =>
        CycleCompleted?.Invoke(this, new CycleEventArgs(response));

    internal void RaiseModuleError(string module, Exception ex) =>
        ModuleError?.Invoke(this, new ModuleErrorEventArgs(module, ex));

    internal void RaiseToolInvoked(string toolName, IReadOnlyDictionary<string, string> arguments, Cognify.Tools.ToolResult result) =>
        ToolInvoked?.Invoke(this, new ToolInvokedEventArgs(toolName, arguments, result));

    internal void RaiseMediaGenerated(Cognify.Generation.MediaArtifact artifact) =>
        MediaGenerated?.Invoke(this, new MediaGeneratedEventArgs(artifact));

    internal Random Rng => _random;

    // ------------------------------------------------------------------
    // Module management
    // ------------------------------------------------------------------

    /// <summary>Returns the first attached module of the given type, or null.</summary>
    public T? Module<T>() where T : class, ICognitiveModule =>
        _modules.OfType<T>().FirstOrDefault();

    /// <summary>Returns true if a module of the given type is attached.</summary>
    /// <summary>Name-based capability check — true only for a REAL module
    /// (the round-33 "addon missing" placeholder never matches).</summary>
    public bool HasCapability(string capability) =>
        _modules.Any(m => m.Name == capability);

    /// <summary>Round 33: capability lookup by CONTRACT (any type, not just
    /// ICognitiveModule) — how core reaches addon-provided services such as
    /// Cognify.Core.ISemanticMemory without naming addon types.</summary>
    public T? ModuleBy<T>() where T : class =>
        _modules.OfType<T>().FirstOrDefault();

    public bool HasModule<T>() where T : class, ICognitiveModule =>
        _modules.OfType<T>().Any();

    /// <summary>Attaches an additional module at runtime. Returns true if added.</summary>
    public bool AttachModule(ICognitiveModule module)
    {
        if (module is null) throw new ArgumentNullException(nameof(module));
        lock (_gate)
        {
            if (_modules.Any(m => m.Name == module.Name)) return false;
            module.Attach(this);
            _modules.Add(module);
            _modules.Sort((a, b) => a.Order.CompareTo(b.Order));
            return true;
        }
    }

    /// <summary>Detaches a module by type. Returns true if removed.</summary>
    public bool DetachModule<T>() where T : class, ICognitiveModule
    {
        lock (_gate)
        {
            var m = _modules.OfType<T>().FirstOrDefault();
            return m is not null && _modules.Remove(m);
        }
    }

    /// <summary>Detaches a module by module name. Returns true if removed.</summary>
    public bool DetachModule(string moduleName)
    {
        lock (_gate)
        {
            var m = _modules.FirstOrDefault(m => m.Name == moduleName);
            return m is not null && _modules.Remove(m);
        }
    }

    /// <summary>Returns a MindModifier bound to this already-built mind.
    /// The modifier changes modules, personality, knowledge and transformer
    /// tuning in place, with a report of every change:
    /// <c>mind.Modify().SetTrait("Openness", 0.9).Apply()</c>.</summary>
    public MindModifier Modify()
    {
        return new MindModifier(this);
    }

    // ------------------------------------------------------------------
    // Round 10 cycle hooks — built-in fast paths and per-cycle bookkeeping
    // ------------------------------------------------------------------

    // Lazily registers the module-derived capabilities the mind can honestly
    // answer for (FEATURE 41).
    private void EnsureSelfSkills()
    {
        if (_selfSeeded) return;
        _selfSeeded = true;
        if (HasModule<Memory.MemoryModule>())
            Self.Register("remember what you tell me", new[] { "remember", "recall", "memory" }, 0.7);
        if (HasModule<Reasoning.ReasoningModule>())
            Self.Register("reason about problems", new[] { "reason", "think", "figure", "logic", "solve" }, 0.65);
        if (HasModule<Emotions.EmotionModule>())
            Self.Register("feel and react emotionally", new[] { "feel", "emotion", "mood", "empathize" }, 0.6);
        if (HasModule<Audio.AudioModule>())
            Self.Register("recognize sounds I was trained on", new[] { "hear", "listen", "sound", "audio" }, 0.6);
        if (HasModule<Perception.VisionModule>())
            Self.Register("watch videos I was trained on", new[] { "watch", "video", "scene", "see" }, 0.6);
        if (HasCapability("multilingual"))
            Self.Register("speak other languages", new[] { "language", "translate", "speak", "japanese", "spanish" }, 0.55);
        if (HasModule<Tools.ToolModule>())
            Self.Register("use tools", new[] { "tool", "calculate", "search" }, 0.6);
        if (HasCapability("code"))
            Self.Register("write code", new[] { "code", "program", "script" }, 0.55);
    }

    // FEATURE 22 — "what does X mean" for an unknown but decomposable word.
    private string? TryMorphologyAnswer(string stimulus)
    {
        var t = stimulus.Trim().ToLowerInvariant();
        if (!t.StartsWith("what does ")) return null;
        var word = t["what does ".Length..].TrimEnd('?', '.', '!').Trim();
        if (word.EndsWith(" mean")) word = word[..^5].Trim();
        if (word.Length == 0 || word.Contains(' ') || _meanings.ContainsKey(word)) return null;
        return Cognify.Learning.InputRepair.TryExplainMorphology(word,
            w => _meanings.TryGetValue(w, out var m) ? m : null);
    }

    // Round-10 built-ins applied after the module band. Trained answers
    // always win: every built-in only fires when the cycle fell back.
    private ResponseDraft ApplyMindBuiltins(CognitiveContext ctx, bool usedFallback)
    {
        var draft = ctx.Response!;
        var stimulus = ctx.Stimulus.Content;

        // ROUND-15 INPUT GUARDS: silence, duplicates, breadth. A re-sent
        // message is not a new question; an empty message is real input.
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase))
        {
            if (InputGuard.IsSilence(stimulus))
            {
                _cycleNote = "input guard (silence)";
                draft = new ResponseDraft(InputGuard.SilenceLine(), 0.6, -1, "guard");
            }
            else if (InputGuard.IsDuplicate(stimulus, _lastInput) &&
                     !stimulus.Contains("dream", StringComparison.OrdinalIgnoreCase))
            {
                _repeatCount++;
                _cycleNote = "input guard (duplicate)";
                draft = new ResponseDraft(
                    _repeatCount > 1
                        ? "Still the same message — I'm here when you want to go deeper."
                        : InputGuard.DuplicateLine(),
                    0.6, -1, "guard");
            }
            else if (InputGuard.IsVeryLong(stimulus))
            {
                _repeatCount = 0;
                _cycleNote = "input guard (breadth)";
                draft = new ResponseDraft(InputGuard.BreadthLine() + " " + draft.Content,
                    0.5, -1, "guard");
            }
            else
            {
                _repeatCount = 0;
            }
        }
        _lastInput = stimulus;

        // FEATURES 36/40: identity questions answer from the mind's own
        // self-model — before any knowledge-boundary branch can treat the
        // speaker as an unknown topic.
        var identityLow = stimulus.ToLowerInvariant();
        if (_cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            (identityLow.Contains("introduce yourself") ||
             identityLow.Contains("who are you") ||
             identityLow.Contains("tell me about yourself") ||
             identityLow.Contains("who am i talking to") ||
             identityLow.TrimEnd('?', '!', '.') == "what are you"))
        {
            _cycleNote = "identity";
            draft = new ResponseDraft(DescribeSelf(), 0.85, -1, "self-model");
        }

        // ROUND 22: the fleet — fifty micro-modules with exact triggers
        // (word tables, text transforms, numbers, dates, stateful
        // companions, games). Ahead of the knowledge/boundary chains:
        // an exact ask beats a fuzzy guess.
        // The coref resolver's "resolved pronoun" note is bookkeeping, not
        // an answer — the fleet may still speak for a resolved turn.
        if (usedFallback && (_cycleNote is null ||
                _cycleNote.StartsWith("resolved pronoun", StringComparison.Ordinal)) &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            Fleet.TryRespond(this, stimulus) is { } fleetHit)
        {
            _cycleNote = $"fleet:{fleetHit.Module}";
            draft = new ResponseDraft(fleetHit.Reply, 0.75, -1, "fleet");
        }

        // FEATURE 87: polite boundary assertion runs before any other band
        // — a harmful ask is declined, not capability-checked (the
        // self-model's honest "not yet" must not outrank the refusal).
        if (_cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            BoundaryAssert.IsHarmfulAsk(stimulus))
        {
            _cycleNote = "boundary assertion";
            draft = new ResponseDraft(BoundaryAssert.DeclineLine(), 0.8, -1, "polite");
        }

        // FEATURE 59: reading-level mode is a persistent switch — the flag
        // is set no matter which band answers the confusion itself.
        var guardLow = stimulus.ToLowerInvariant();
        if (guardLow.Contains("i don't understand") || guardLow.Contains("too complicated") ||
            guardLow.Contains("explain simpler") || guardLow.Contains("simplify"))
        {
            _simplifyMode = true;
            if (usedFallback && _cycleNote is null &&
                !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase))
            {
                _cycleNote = "reading level lowered";
                draft = new ResponseDraft("Got it — I'll keep it simple from here.", 0.7, -1, "warm");
            }
        }
        else if (guardLow.Contains("full detail") || guardLow.Contains("normal again"))
        {
            _simplifyMode = false;
            if (usedFallback && _cycleNote is null &&
                !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase))
            {
                _cycleNote = "reading level restored";
                draft = new ResponseDraft("Full detail it is.", 0.7, -1, "warm");
            }
        }

        // FEATURE 61: spelling confidence — a folded typo is named, not
        // silently corrected.
        _foldNote = Round20Helpers.FoldNote(stimulus, InputRepair.FoldTypos(stimulus, RepairVocab()));

        // FEATURE 53: session digests are written automatically every 15
        // cycles from the live topic index.
        if (++_digestCounter % 15 == 0)
        {
            var digestTerms = Memory?.Topics.TopTerms(3) ?? new List<string>();
            _digest = digestTerms.Count == 0 ? _digest
                : $"Session digest: talked mostly about {string.Join(", ", digestTerms)}; " +
                  $"knowledge now holds {Knowledge?.FactCount ?? 0} fact(s).";
        }

        // FEATURE 48: trivial back-channels get a brief acknowledgment,
        // not a performance — but a trained dialogue reply still wins
        // (a taught greeting is exactly what the corpus wants said).
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            TurnPolicy.IsTrivial(stimulus))
        {
            _cycleNote = "turn policy — kept it brief";
            draft = new ResponseDraft(Round20Helpers.AcknowledgmentFor(_ackCounter++), 0.5, -1, "turn-policy");
            return draft;
        }

        // FEATURE 25: idiom meaning questions are answered from the table.
        if (usedFallback && _cycleNote is null &&
            IdiomTable.IsMeaningQuestion(stimulus, out var idiomHit))
        {
            _cycleNote = "idiom handler";
            draft = new ResponseDraft(
                $"'{idiomHit.Phrase}' is an idiom — it means {idiomHit.Meaning}.",
                0.7, -1, "idiom");
        }

        // FEATURE 46: "what do you know about me" renders the speaker model —
        // only what was actually observed, never invented.
        if (usedFallback && _cycleNote is null &&
            (stimulus.Contains("about me", StringComparison.OrdinalIgnoreCase) ||
             stimulus.Contains("my profile", StringComparison.OrdinalIgnoreCase)))
        {
            _cycleNote = "user model";
            draft = new ResponseDraft(User.Summarize(), 0.6, -1, "user-model");
        }

        // FEATURE 49: date questions are answered from the clock.
        if (usedFallback && _cycleNote is null && CalendarSense.IsDateQuestion(stimulus))
        {
            _cycleNote = "calendar sense";
            draft = new ResponseDraft($"today is {CalendarSense.Describe(Clock())}.", 0.75, -1, "calendar");
        }

        // FEATURE 19: lookup questions are answered from taught facts when
        // they exist and met with an honest "I don't know" when they don't —
        // the mind never confabulates around a knowledge gap.
        if (usedFallback && _cycleNote is null && BoundaryPolicy.IsLookupQuestion(stimulus) &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            Module<Reasoning.ReasoningModule>() is { } reasoner)
        {
            var direct = reasoner.AnswerQuestion(stimulus);
            if (direct is not null)
            {
                // Round-8 DescribeLeads: a trained meaning leads the answer.
                var meaningTopic = BoundaryPolicy.TopicOf(stimulus);
                if (!string.IsNullOrEmpty(meaningTopic) &&
                    _meanings.TryGetValue(meaningTopic, out var trainedMeaning) &&
                    !direct.Contains(trainedMeaning, StringComparison.OrdinalIgnoreCase))
                    direct = char.ToUpperInvariant(trainedMeaning[0]) +
                             trainedMeaning.Substring(1).TrimEnd('.') + ". " + direct;
                _cycleNote = "knowledge lookup";
                draft = new ResponseDraft(direct, 0.8, -1, "knowledge");
            }
            else
            {
                var topic = BoundaryPolicy.TopicOf(stimulus);
                var hasFacts = Knowledge is { } kb && !string.IsNullOrEmpty(topic) &&
                               kb.Query(topic, null, null).Count > 0;
                if (!hasFacts && ctx.Recalled.Count == 0 && !string.IsNullOrEmpty(topic))
                {
                    _cycleNote = "knowledge boundary";
                    draft = new ResponseDraft(
                        $"I don't actually know about '{topic}' — nobody has taught me that yet.",
                        0.55, -1, "boundary");
                }
            }
        }

        // FEATURE 51: the mind can visit its own dream journal.
        if (usedFallback && _cycleNote is null &&
            stimulus.Contains("dream", StringComparison.OrdinalIgnoreCase))
        {
            _cycleNote = "dream journal";
            var latest = DreamJournal.Latest();
            draft = new ResponseDraft(
                latest is null
                    ? "I haven't dreamed yet — my dreams replay learned dialogues in synonym variants."
                    : "my last dream: " + string.Join("; ", latest.Take(2)),
                0.6, -1, "dream-journal");
        }

        // FEATURE 17: joke requests are answered from the humor book —
        // rotating, never the same joke twice in a row. Trained dialogues
        // about jokes keep priority.
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            JokeBook.IsJokeRequest(stimulus))
        {
            var (setup, punchline) = JokeBook.Next();
            _cycleNote = "humor";
            draft = new ResponseDraft($"{setup} {punchline}", 0.7, -1, "humor");
        }

        // FEATURE 21: plain gratitude gets a warm you're-welcome, and a
        // please-softened request gets a willing opener.
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            Politeness.IsThanks(stimulus))
        {
            _cycleNote = "politeness";
            draft = new ResponseDraft(Politeness.WelcomeLine(), 0.75, -1, "polite");
        }
        else if (usedFallback && _cycleNote is null && Politeness.HasPlease(stimulus) &&
                 draft.StyleName is not ("dialogue" or "humor" or "polite"))
        {
            _cycleNote = "politeness";
            draft = new ResponseDraft(Politeness.WillingOpener() + draft.Content,
                draft.Confidence, draft.StyleId, draft.StyleName);
        }

        // FEATURE 38: goal reflection — the mind can look at its own
        // commitments and report them honestly, with progress.
        if (_cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            stimulus.Contains("goal", StringComparison.OrdinalIgnoreCase))
        {
            var goals = Module<Goals.GoalModule>()?.ActiveGoals();
            if (goals is { } list && list.Count > 0)
            {
                var parts = list.Take(3).Select(g =>
                    $"'{g.Name}' ({g.Priority:0.0} priority, {g.Progress * 100:0}% there)");
                _cycleNote = "goal reflection";
                draft = new ResponseDraft(
                    "I'm working toward " + string.Join(", ", parts) + ".", 0.7, -1, "reflective");
            }
        }

        // FEATURE 32: inner monologue — the mind can replay the thought
        // stream it actually generated this conversation.
        if (_cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            (stimulus.Contains("on your mind", StringComparison.OrdinalIgnoreCase) ||
             stimulus.Contains("thinking about", StringComparison.OrdinalIgnoreCase)))
        {
            var recent = Stream?.Recent(3);
            if (recent is { } entries)
            {
                _cycleNote = "inner monologue";
                draft = new ResponseDraft(
                    entries.Count > 0
                        ? "right now my inner monologue is: " +
                          string.Join(" / ", entries.Select(e => $"[{e.Phase}] {e.Text}"))
                        : "my inner monologue is quiet right now — nothing on my mind.",
                    0.6, -1, "monologue");
            }
        }

        // FEATURE 85: joke feedback loop — laughter earns another; a groan
        // changes the joke.
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            _lastWasJoke)
        {
            var jokeFlat = stimulus.ToLowerInvariant();
            if (jokeFlat.Contains("not funny") || jokeFlat.Contains("bad joke") ||
                jokeFlat.Contains("meh"))
            {
                _cycleNote = "humor (feedback)";
                var (setup2, punchline2) = JokeBook.Next();
                draft = new ResponseDraft(
                    $"Fair — that one didn't land. Try this: {setup2} {punchline2}", 0.65, -1, "humor");
            }
            else if (jokeFlat.Contains("haha") || jokeFlat.Contains("lol") ||
                     jokeFlat.Contains("funny") || jokeFlat.Contains("good one"))
            {
                _cycleNote = "humor (feedback)";
                var (setup, punchline) = JokeBook.Next();
                draft = new ResponseDraft($"{setup} {punchline}", 0.7, -1, "humor");
            }
        }
        _lastWasJoke = string.Equals(draft.StyleName, "humor", StringComparison.OrdinalIgnoreCase);

        // FEATURES 80/81/84: the social protocol answers the FEELING of a
        // message before its content.
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase))
        {
            if (SocialResponses.IsSadNews(stimulus))
            {
                _cycleNote = "empathy";
                draft = new ResponseDraft(SocialResponses.EmpathyLine(), 0.7, -1, "empathy");
            }
            else if (SocialResponses.IsGoodNews(stimulus))
            {
                _cycleNote = "celebration";
                draft = new ResponseDraft(SocialResponses.CelebrateLine(), 0.7, -1, "celebration");
            }
            else if (SocialResponses.IsCompliment(stimulus))
            {
                _cycleNote = "gracious thanks";
                draft = new ResponseDraft(SocialResponses.ThanksLine(), 0.7, -1, "warm");
            }
        }

        // FEATURE 82: a clean single apology when corrected.
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            SocialResponses.IsCorrection(stimulus))
        {
            _cycleNote = "apology";
            draft = new ResponseDraft(SocialResponses.ApologyLine(), 0.7, -1, "apology");
        }

        // FEATURE 79: preference learning — likes and dislikes are kept in
        // a book and acknowledged on the spot.
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            Preferences.TryLearn(stimulus, out var liked, out var thing))
        {
            _cycleNote = "preference learned";
            draft = new ResponseDraft(
                liked
                    ? $"Noted — you like {thing}. I'll keep that in mind."
                    : $"Noted — you'd rather avoid {thing}. Understood.",
                0.7, -1, "warm");
        }

        // ROUND-16 quick math: percentages, conversions, date math and a
        // verify-twice arithmetic path — behind the fallback band and the
        // trained-dialogue guard.
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase))
        {
            if (QuickMath.TryPercent(stimulus, out var pct))
            {
                _cycleNote = "quick math (percent)";
                draft = new ResponseDraft(pct, 0.9, -1, "informative");
            }
            else if (QuickMath.TryConvert(stimulus, out var conv))
            {
                _cycleNote = "quick math (units)";
                draft = new ResponseDraft(conv, 0.9, -1, "informative");
            }
            else if (QuickMath.TryDateMath(stimulus, Clock(), out var dated))
            {
                _cycleNote = "quick math (dates)";
                draft = new ResponseDraft(dated, 0.85, -1, "informative");
            }
            else if (StepMath.HasTwoOps(stimulus) &&
                     StepMath.TrySteps(stimulus, stimulus.ToLowerInvariant().Contains("step"), out var steps))
            {
                _cycleNote = "quick math (steps)";
                draft = new ResponseDraft(steps, 0.9, -1, "informative");
            }
            else if (QuickMath.TryArithmetic(stimulus, out var arith))
            {
                _cycleNote = "quick math (self-checked)";
                draft = new ResponseDraft(arith, 0.9, -1, "informative");
            }
        }

        // FEATURE 65: number words in arithmetic questions.
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            stimulus.Contains(" plus ", StringComparison.OrdinalIgnoreCase))
        {
            var plusParts = stimulus.Split(" plus ", 2, StringSplitOptions.TrimEntries);
            var left = plusParts[0].Replace("what is", "", StringComparison.OrdinalIgnoreCase).Trim();
            var right = plusParts.Length > 1 ? plusParts[1].Replace("?", "").Trim() : "";
            if (QuickMath.TryNumberWord(left, out var numA) &&
                QuickMath.TryNumberWord(right, out var numB))
            {
                _cycleNote = "quick math (number words)";
                draft = new ResponseDraft($"{numA} + {numB} = {numA + numB} (checked twice).", 0.9, -1, "informative");
            }
        }

        // FEATURES 91/92: quiz mode — asks the least-recently-asked taught
        // fact and checks the answer next turn. Self-directed, so it
        // answers outside the fallback band.
        if (!string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            _quiz.HasPending)
        {
            var verdict = _quiz.CheckAnswer(stimulus);
            if (verdict is { } v)
            {
                _cycleNote = "quiz checked";
                draft = new ResponseDraft(
                    v.Correct
                        ? $"Correct — {v.Answer}. Nicely done."
                        : $"Not quite — the answer was {v.Answer}. Want to try another?",
                    0.8, -1, "quiz");
            }
        }
        if (_cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            QuizBook.IsQuizRequest(stimulus))
        {
            var question = Knowledge is null ? null : _quiz.NextQuestion(Knowledge);
            _cycleNote = "quiz asked";
            draft = new ResponseDraft(
                question is null
                    ? "I have nothing to quiz you on yet — teach me a fact first."
                    : question.Value.Question + " (answer in your next message)",
                question is null ? 0.6 : 0.7, -1, "quiz");
        }

        // FEATURE 88: "list what you know about X" renders the facts.
        var lowStimulus = stimulus.ToLowerInvariant();
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            (lowStimulus.Contains("list what you know about") ||
             lowStimulus.Contains("what do you know about")))
        {
            var about = lowStimulus
                .Replace("list what you know about", "")
                .Replace("what do you know about", "")
                .Replace("?", "").Trim();
            var facts = (Knowledge?.AllFacts() ?? new List<Fact>())
                .Where(f => f.Subject.Contains(about, StringComparison.OrdinalIgnoreCase))
                .Take(5).ToList();
            _cycleNote = "knowledge list";
            draft = new ResponseDraft(
                facts.Count > 0
                    ? "Here's what I know about " + about + ":\n" +
                      string.Join("\n", facts.Select(f =>
                          "- " + f.Subject + " " + f.Predicate.Replace("is-a", "is a") + " " + f.Object))
                    : "Nothing on " + about + " yet — teach me with a line like '" + about + " is ...'.",
                facts.Count > 0 ? 0.7 : 0.6, -1, "informative");
        }

        // FEATURE 89: "compare X and Y" renders both sides from knowledge.
        var compareMatch = Regex.Match(lowStimulus, @"compare\s+(.+?)\s+(?:and|vs\.?|versus|with)\s+(.+?)[\?\.]?$");
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            compareMatch.Success)
        {
            var x = compareMatch.Groups[1].Value.Trim();
            var y = compareMatch.Groups[2].Value.Trim();
            var fx = (Knowledge?.AllFacts() ?? new List<Fact>())
                .Where(f => f.Subject.Contains(x, StringComparison.OrdinalIgnoreCase)).Take(3).ToList();
            var fy = (Knowledge?.AllFacts() ?? new List<Fact>())
                .Where(f => f.Subject.Contains(y, StringComparison.OrdinalIgnoreCase)).Take(3).ToList();
            _cycleNote = "comparison";
            draft = new ResponseDraft(
                fx.Count > 0 && fy.Count > 0
                    ? x + ": " + string.Join("; ", fx.Select(f =>
                          f.Subject + " " + f.Predicate.Replace("is-a", "is a") + " " + f.Object)) +
                      "\n" + y + ": " + string.Join("; ", fy.Select(f =>
                          f.Subject + " " + f.Predicate.Replace("is-a", "is a") + " " + f.Object))
                    : $"I need at least one fact about each before I can compare {x} and {y} — teach me both.",
                fx.Count > 0 && fy.Count > 0 ? 0.65 : 0.6, -1, "informative");
        }

        // FEATURE 93: conversation summary — the thread so far, from real
        // memory contents, referenced obliquely.
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            (lowStimulus.Contains("summarize our conversation") ||
             lowStimulus.Contains("summarise our conversation") ||
             lowStimulus.Contains("sum up our conversation")))
        {
            var topics = ctx.Recalled
                .Select(m => string.Join(' ', m.Content.Split(' ',
                    StringSplitOptions.RemoveEmptyEntries).Take(4)))
                .Where(t => !string.IsNullOrWhiteSpace(t)).Distinct().Take(3).ToList();
            var factCount = Knowledge?.FactCount ?? 0;
            _cycleNote = "summary";
            draft = new ResponseDraft(
                topics.Count > 0
                    ? $"Here's our thread so far: we touched on {string.Join(", ", topics)}; my knowledge now holds {factCount} fact(s)."
                    : $"Here's our thread so far: {factCount} fact(s) on the shelf and a conversation I'm glad to keep having.",
                0.6, -1, "reflective");
        }

        // FEATURE 57: contradiction detection — a new "X is Y" that clashes
        // with a known "X is Z" is flagged, not silently replaced.
        var teachMatch = Regex.Match(stimulus.Trim(),
            @"^([a-z][a-z ]{2,30}?)\s+(?:is|are)\s+(?:a|an|the)?\s*([a-z][a-z -]{2,30})$",
            RegexOptions.IgnoreCase);
        if (teachMatch.Success)
        {
            var subj = Regex.Replace(teachMatch.Groups[1].Value.Trim(),
                @"^(the|a|an)\s+", "", RegexOptions.IgnoreCase);
            var objNew = teachMatch.Groups[2].Value.Trim();
            var clash = (Knowledge?.Query(subj, null, null) ?? new List<Fact>())
                .FirstOrDefault(f => f.Predicate is "is" or "is-a" &&
                                     !string.Equals(f.Object, objNew, StringComparison.OrdinalIgnoreCase));
            if (clash is not null &&
                !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
                !draft.Content.Contains("previously had", StringComparison.OrdinalIgnoreCase))
            {
                // One compact honest sentence — the length governor must
                // not be able to trim the contradiction away.
                _cycleNote = "contradiction flagged";
                draft = new ResponseDraft(
                    $"Updated — I now have {subj} as {objNew}; I previously had it as {clash.Object}.",
                    0.75, -1, "informative");
            }
        }

        // Round-18 bookkeeping: which facts were learned this session
        // (FEATURE 96 freshness) for honest citations.
        foreach (var f in Knowledge?.AllFacts() ?? new List<Fact>())
            if (_knownFactKeys.Add(f.Subject + "|" + f.Predicate + "|" + f.Object))
                _factsThisSession.Add(f.Subject);

        // FEATURES 59/60/68-73/78/86/87/90/94: the reasoning-and-language
        // band — round 19 of FEATURES2.md.
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase))
        {
            if (LanguageBook.Recognize(stimulus) is { } greeting)
            {
                _cycleNote = "language greeting";
                draft = new ResponseDraft(greeting, 0.7, -1, "warm");
            }
            // FEATURE 78: name recall.
            else if (NameBook.ParseOffer(stimulus) is { } offered && Names.SetName(offered))
            {
                _cycleNote = "name learned";
                draft = new ResponseDraft($"Good to meet you, {Names.Name}. I'll remember that.", 0.8, -1, "warm");
            }
            else if (NameBook.IsRecallRequest(stimulus))
            {
                _cycleNote = "name recall";
                draft = new ResponseDraft(
                    Names.Name is null
                        ? "You haven't told me your name yet — I'd like to."
                        : $"You're {Names.Name}.",
                    Names.Name is null ? 0.6 : 0.85, -1, "warm");
            }
            // FEATURE 86: small-talk book.
            else if (SmallTalk.IsSmallTalkOpen(stimulus))
            {
                _cycleNote = "small talk";
                draft = new ResponseDraft(SmallTalk.Next(), 0.6, -1, "conversational");
            }
            // FEATURE 70: hypothesis bookkeeping.
            else if (HypothesisBook.IsAssumption(stimulus))
            {
                var label = Hypotheses.Assume(stimulus.Substring(stimulus.IndexOf(' ') + 1));
                _cycleNote = "hypothesis opened";
                draft = new ResponseDraft($"Noted as {label} — we'll test it against what we learn.", 0.75, -1, "informative");
            }
            else if (lowStimulus.Trim() == "hypotheses" ||
                     (lowStimulus.Contains("hypothes") && lowStimulus.Contains("list")))
            {
                _cycleNote = "hypothesis list";
                var rendered = Hypotheses.Render();
                draft = new ResponseDraft(rendered.Length == 0
                    ? "No open hypotheses right now — offer one with 'assume ...'."
                    : "Hypotheses so far:\n" + rendered,
                    rendered.Length == 0 ? 0.6 : 0.75, -1, "informative");
            }
            else if (HypothesisBook.ParseResolution(stimulus) is { } resolution &&
                     Hypotheses.SetStatus(resolution.Index, resolution.Status))
            {
                _cycleNote = "hypothesis resolved";
                draft = new ResponseDraft($"H{resolution.Index} marked {resolution.Status}.", 0.8, -1, "informative");
            }
            // FEATURES 68/69: analogy mapping and cause chains, read
            // strictly from taught knowledge.
            else if (Knowledge is not null && RelationalReasoning.TryAnalogy(stimulus, Knowledge, out var analogy, out var analogyConf))
            {
                _cycleNote = "analogy mapped";
                _assumptions.Add("assumed the same relation holds for the second pair of the analogy");
                draft = new ResponseDraft(analogy, analogyConf, -1, "informative");
            }
            else if (Knowledge is not null && RelationalReasoning.TryCauseChain(stimulus, Knowledge, out var chain))
            {
                _cycleNote = "cause chain";
                draft = new ResponseDraft(chain, 0.8, -1, "informative");
            }
            // FEATURE 90: definition assembly from own knowledge.
            else if (lowStimulus.StartsWith("define ", StringComparison.Ordinal))
            {
                var topic = lowStimulus.Substring("define ".Length).Trim().TrimEnd('.', '?');
                var defs = (Knowledge?.AllFacts() ?? new List<Fact>())
                    .Where(f => f.Subject.Contains(topic, StringComparison.OrdinalIgnoreCase)).Take(4).ToList();
                _cycleNote = "definition";
                draft = new ResponseDraft(defs.Count > 0
                    ? topic + ": " + string.Join("; ", defs.Select(f =>
                          f.Subject + " " + f.Predicate.Replace("is-a", "is a") + " " + f.Object)) + "."
                    : $"I don't have a definition for {topic} yet; teach me with '{topic} is ...'.",
                    defs.Count > 0 ? 0.7 : 0.6, -1, "informative");
            }
            // FEATURE 52: topic index recall.
            else if (lowStimulus.Contains("what have we talked about") ||
                     lowStimulus.Contains("what have we been talking about"))
            {
                _cycleNote = "topic index";
                var terms = Memory?.Topics.TopTerms(5) ?? new List<string>();
                draft = new ResponseDraft(terms.Count == 0
                    ? "Nothing indexed yet — the topic index fills as we talk."
                    : "Lately: " + string.Join(", ", terms) + ".",
                    terms.Count == 0 ? 0.6 : 0.7, -1, "informative");
            }
            // FEATURE 53: session summary.
            else if (lowStimulus.Contains("session summary") ||
                     lowStimulus.Contains("what did we do last session"))
            {
                _cycleNote = "session summary";
                draft = new ResponseDraft(_digest ?? "Not enough conversation yet for a digest — ask again soon.",
                    0.6, -1, "reflective");
            }
            // FEATURE 72: assumption listing.
            else if (lowStimulus.Contains("what did you assume") || lowStimulus.Contains("your assumptions"))
            {
                _cycleNote = "assumptions";
                draft = new ResponseDraft(_assumptions.Count == 0
                    ? "Nothing assumed on the record — when I guess, I log it here."
                    : "On the record:\n" + string.Join("\n", _assumptions.Take(4)
                          .Select((a, i) => $"{i + 1}. {a}")),
                    _assumptions.Count == 0 ? 0.6 : 0.7, -1, "reflective");
            }
            // FEATURE 94: progress report.
            else if (lowStimulus.Contains("how far along are we") ||
                     lowStimulus.Contains("progress report") || lowStimulus.Contains("status report"))
            {
                _cycleNote = "progress report";
                var factCount = Knowledge?.FactCount ?? 0;
                var memoryCount = Memory?.Counts ?? (0, 0, 0);
                var quiz = _quiz.Score;
                draft = new ResponseDraft(
                    $"So far: {factCount} fact(s) on the shelf, " +
                    $"{memoryCount.ShortTerm + memoryCount.LongTerm + memoryCount.Episodic} memor(y/ies) stored, " +
                    $"quiz score {quiz.Correct}/{quiz.Asked}.",
                    0.8, -1, "informative");
            }
        }

        // FEATURE 64: third-party facts — "remember that bob is a chef"
        // stores the fact about the named person, and the name index
        // recalls who has come up.
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase))
        {
            if (lowStimulus.StartsWith("remember that ", StringComparison.Ordinal) &&
                Round20Helpers.ParseRememberThat(stimulus) is { } cleanTeaching)
            {
                var thirdPartyFacts = FactParser.Parse(cleanTeaching).ToList();
                foreach (var f in thirdPartyFacts) Knowledge?.Add(f);
                foreach (var f in thirdPartyFacts) _persons.Add(f.Subject);
                _cycleNote = "third-party fact";
                draft = new ResponseDraft(thirdPartyFacts.Count > 0
                    ? $"Stored - noted that about {thirdPartyFacts[0].Subject}."
                    : "I couldn't turn that into a fact; phrase it like 'remember that bob is a chef'.",
                    thirdPartyFacts.Count > 0 ? 0.8 : 0.6, -1, "informative");
            }
            else if (lowStimulus.Contains("who did i mention") ||
                     lowStimulus.Contains("who have i mentioned"))
            {
                _cycleNote = "persons";
                draft = new ResponseDraft(_persons.Count == 0
                    ? "No names on record yet - tell me with 'remember that <name> is ...'."
                    : "You've mentioned: " + string.Join(", ",
                          _persons.OrderBy(p => p, StringComparer.Ordinal)) + ".",
                    0.7, -1, "informative");
            }
        }

        // FEATURE 71: steelman — the honest counter-argument, from facts.
        if (usedFallback && _cycleNote is null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            (lowStimulus.Contains("argue against") || lowStimulus.Contains("steelman")))
        {
            var topicMatch = Regex.Match(lowStimulus, @"(?:argue against|steelman)\s+(.+)$");
            var topic = topicMatch.Success ? topicMatch.Groups[1].Value.Trim().TrimEnd('.', '?') : "that";
            var against = (Knowledge?.AllFacts() ?? new List<Fact>())
                .FirstOrDefault(f => f.Predicate == "is-not-a" || f.Predicate == "causes");
            _cycleNote = "steelman";
            draft = new ResponseDraft(against is null
                ? $"The strongest honest case against {topic}: I don't yet know facts that cut against it; teach me both sides and I'll argue properly."
                : $"The strongest case against {topic}: I know that {against.Subject} " +
                  $"{against.Predicate.Replace("is-not-a", "is not a")} {against.Object} — if that holds, " +
                  $"{topic} has to give somewhere; I don't find it conclusive, but it's the honest counter.",
                against is null ? 0.6 : 0.65, -1, "reflective");
        }

        // FEATURE 83: patience — the same question asked again gets a
        // gentler lead-in instead of a colder repeat.
        if (stimulus.Contains('?'))
        {
            if (string.Equals(stimulus.Trim(), _lastQuestion?.Trim(), StringComparison.OrdinalIgnoreCase))
                _questionRepeat++;
            else
                _questionRepeat = 0;
            _lastQuestion = stimulus;
            if (_questionRepeat >= 1 && _cycleNote is null &&
                !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase))
            {
                _cycleNote = "patience";
                draft = new ResponseDraft(SocialResponses.PatientPrefix() + draft.Content,
                    draft.Confidence, draft.StyleId, draft.StyleName);
            }
        }

        // FEATURE 45: "why did you say that?" renders the last decision.
        if (usedFallback && LastTrace is not null &&
            stimulus.TrimStart().StartsWith("why did you say", StringComparison.OrdinalIgnoreCase))
        {
            _cycleNote = "introspection";
            draft = new ResponseDraft(LastTrace.Render(), 0.85, -1, "introspection");
        }

        // FEATURE 41: honest capability answers.
        EnsureSelfSkills();
        var cap = Self.TryAnswerCanYou(stimulus);
        if (usedFallback && _cycleNote is null && cap is not null)
        {
            _cycleNote = "self-model";
            draft = new ResponseDraft(cap, 0.8, -1, "self-model");
        }

        // FEATURE 22: morphology answers for unknown compound words.
        if (usedFallback && draft.StyleName == "fallback" && TryMorphologyAnswer(stimulus) is { } morph)
        {
            _cycleNote = "morphology";
            draft = new ResponseDraft(morph, 0.7, -1, "morphology");
        }

        // FEATURE 35: debate for "should …?" questions — two internal
        // personas argue from stored evidence, the judge weighs the points.
        if (usedFallback && _cycleNote is null &&
            (stimulus.TrimStart().StartsWith("should ", StringComparison.OrdinalIgnoreCase) ||
             stimulus.Contains("yes or no", StringComparison.OrdinalIgnoreCase)))
        {
            var verdict = DebateEngine.Weigh(stimulus,
                Memory?.Recall(DebateEngine.TopicOf(stimulus), 5)
                ?? Array.Empty<Memory.MemoryRecord>());
            _cycleNote = "debate";
            draft = new ResponseDraft(verdict.Render(), 0.65, -1, "debate");
        }

        // FEATURE 28: length governor — trim-only, before reminders add text.
        int target = ResponseGovernor.TargetSentences(stimulus, Config.Conversational.Rate);
        // ROUND 22: fleet replies are exact artifacts (morse, numerals,
        // spelled words) — their punctuation is payload, not prose.
        // Round 34: generated code is an artifact too — a scaffold's
        // punctuation is payload, so the governor never trims the
        // code-generation/code-analysis styles (it used to chop an
        // agent-enriched scaffold down to its first "sentences").
        var isArtifact = (_cycleNote is not null && _cycleNote.StartsWith("fleet:", StringComparison.Ordinal))
            || string.Equals(draft.StyleName, "coding-agent", StringComparison.OrdinalIgnoreCase)
            || string.Equals(draft.StyleName, "code-generation", StringComparison.OrdinalIgnoreCase)
            || string.Equals(draft.StyleName, "code-analysis", StringComparison.OrdinalIgnoreCase);
        var trimmed = isArtifact
            ? draft.Content
            : ResponseGovernor.Trim(draft.Content, target);
        if (trimmed != draft.Content)
            draft = new ResponseDraft(trimmed, draft.Confidence, draft.StyleId, draft.StyleName);

        // FEATURE 74: uncertainty labels — honesty about confidence, on
        // factual bands only (never on guards or social replies).
        if (_cycleNote is not null &&
            string.Equals(draft.StyleName, "informative", StringComparison.OrdinalIgnoreCase) &&
            // Honest boundary answers are already fully labeled - they
            // never take an uncertainty suffix (an "I don't know" is not
            // a guess).
            (_cycleNote.StartsWith("analogy", StringComparison.Ordinal) ||
             _cycleNote.StartsWith("definition", StringComparison.Ordinal) ||
             _cycleNote.StartsWith("steelman", StringComparison.Ordinal)) &&
            !draft.Content.EndsWith("(I think)", StringComparison.Ordinal) &&
            !draft.Content.EndsWith("(I'm guessing)", StringComparison.Ordinal))
        {
            if (draft.Confidence < 0.6)
            {
                _assumptions.Add(draft.Content.Length > 80 ? draft.Content.Substring(0, 80) : draft.Content);
                draft = new ResponseDraft(draft.Content + " (I'm guessing)",
                    draft.Confidence, draft.StyleId, draft.StyleName);
            }
            else if (draft.Confidence < 0.9)
            {
                draft = new ResponseDraft(draft.Content + " (I think)",
                    draft.Confidence, draft.StyleId, draft.StyleName);
            }
        }

        // FEATURE 59: reading level — simple mode trims factual answers to
        // the first sentence.
        if (_simplifyMode && _cycleNote is not null &&
            string.Equals(draft.StyleName, "informative", StringComparison.OrdinalIgnoreCase))
        {
            var cut = draft.Content.IndexOfAny(new[] { '.', '!', '?' });
            if (cut > 0)
                draft = new ResponseDraft("Simply put: " + draft.Content.Substring(0, cut + 1),
                    draft.Confidence, draft.StyleId, draft.StyleName);
        }

        // FEATURES 95/58/96: citation habit upgraded with source
        // attribution and freshness — answers credit their origin honestly.
        if (_cycleNote is not null &&
            _cycleNote!.StartsWith("knowledge", StringComparison.Ordinal) &&
            ctx.Recalled.Count > 0 &&
            !draft.Content.Contains("taught", StringComparison.OrdinalIgnoreCase))
        {
            var cite = " (from what you taught me earlier)";
            foreach (var raw in lowStimulus.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var word = raw.Trim('?', '.', ',', '!', ':', ';');
                if (word.Length < 4 || word is "what" or "know" or "about" or "does" or "your" or "tell") continue;
                var backing = (Knowledge?.Query(word, null, null) ?? new List<Fact>()).FirstOrDefault()
                    ?? (Knowledge?.AllFacts() ?? new List<Fact>())
                        .FirstOrDefault(f => f.Subject.Contains(word, StringComparison.OrdinalIgnoreCase));
                if (backing is null) continue;
                if (backing.Source is not null && backing.Source is not ("user" or "parsed"))
                    cite = " (worked out from what I know)";
                else if (_factsThisSession.Contains(backing.Subject))
                    cite = " (from what you taught me just now)";
                break;
            }
            draft = new ResponseDraft(draft.Content + cite, draft.Confidence, draft.StyleId, draft.StyleName);
        }

        // FEATURE 61: the fold note rides on any non-dialogue reply
        // (module confirmations included).
        if (_foldNote is not null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase))
            draft = new ResponseDraft(draft.Content + _foldNote,
                draft.Confidence, draft.StyleId, draft.StyleName);

        // FEATURE 67: verbatim-echo audit — an unframed echo of the
        // speaker's own words gets honest framing, not an answer's costume.
        if (usedFallback
                && (_cycleNote is null || !_cycleNote.StartsWith("fleet:", StringComparison.Ordinal))
                && Round20Helpers.Check(stimulus, draft.Content)
                is { } echoVerdict && echoVerdict.Flagged)
            draft = new ResponseDraft(echoVerdict.Framed,
                draft.Confidence, draft.StyleId, draft.StyleName);

        // FEATURE 11: fire due reminders (exempt from the governor's trim).
        var due = Reminders.Check(stimulus);
        if (due.Count > 0)
        {
            _cycleNote = "reminder fired";
            draft = new ResponseDraft(
                draft.Content + " " + string.Join(" ", due.Select(a => $"(a reminder comes due now: {a})")),
                draft.Confidence, draft.StyleId, draft.StyleName);
            Memory?.Remember(string.Join("; ", due), MemoryKind.Episodic,
                importance: 0.6, source: "reminder");
        }

        // FEATURE 43: surface a matching mistake from the diary.
        var mistake = _errorDiary.Match(stimulus);
        if (mistake is not null)
        {
            _cycleNote = _cycleNote is null ? "error diary" : _cycleNote + "; error diary";
            draft = new ResponseDraft(
                draft.Content + " (note to self: last time I handled '" +
                Truncate(mistake.Situation, 40) + "' poorly — " +
                (mistake.Correction.Length > 0 ? mistake.Correction : "be careful this time") + ")",
                draft.Confidence, draft.StyleId, draft.StyleName);
        }

        // FEATURE 44: the reply's tone bends toward the speaker's emotion —
        // gentle when they are down, upbeat when they are elated, steadying
        // when they are afraid. Only composer fallbacks, only when the
        // feeling is clearly present (>= 0.15 — words stack at ~0.1 each).
        if (usedFallback && ctx.Emotions is { } emo && emo.IsElevated(0.15) &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase))
        {
            var prefix = emo.Dominant switch
            {
                EmotionType.Sadness or EmotionType.Suffering or EmotionType.LowSpirits
                    or EmotionType.Weeping => "I'm sorry — that sounds heavy. ",
                EmotionType.Joy or EmotionType.HighSpirits or EmotionType.Love
                    => "That's wonderful! ",
                EmotionType.Fear or EmotionType.Anxiety => "Take a breath — it's going to be alright. ",
                EmotionType.Anger => "That sounds frustrating. ",
                _ => null,
            };
            if (prefix is not null)
            {
                _cycleNote = _cycleNote is null ? "emotion-aware style" : _cycleNote + "; emotion-aware style";
                draft = new ResponseDraft(prefix + draft.Content,
                    draft.Confidence, draft.StyleId, draft.StyleName);
            }
        }

        // FEATURE 25: an idiom in ordinary text never lands literally —
        // when the mind falls back, it shows it understood the idiom.
        var idiomInText = IdiomTable.Find(stimulus);
        if (usedFallback && idiomInText is not null &&
            !string.Equals(draft.StyleName, "dialogue", StringComparison.OrdinalIgnoreCase) &&
            !IdiomTable.IsMeaningQuestion(stimulus, out _))
        {
            _cycleNote = _cycleNote is null ? "idiom noted" : _cycleNote + "; idiom noted";
            draft = new ResponseDraft(
                draft.Content + " " + IdiomTable.Note(idiomInText.Value),
                draft.Confidence, draft.StyleId, draft.StyleName);
        }
        return draft;
    }

    // FEATURE 21 — known-word vocabulary for the typo folder (cached 16 cycles).
    private HashSet<string> RepairVocab()
    {
        lock (_gate)
        {
            if (_repairVocab is not null && _cycles - _repairVocabCycle < 16) return _repairVocab;
        }
        var words = new HashSet<string>(StringComparer.Ordinal);
        foreach (var w in _meanings.Keys) words.Add(w);
        try
        {
            foreach (var v in NeuralLanguageModel?.ExportVocab() ?? Enumerable.Empty<string>())
                words.Add(v);
        }
        catch { /* vocab not ready — meanings alone still work */ }
        lock (_gate)
        {
            _repairVocab = words;
            _repairVocabCycle = _cycles;
        }
        return words;
    }

    // FEATURE 6 — periodic curiosity scan: prune known words, create goals
    // for the biggest remaining gaps, complete goals that got their meaning.
    /// <summary>Diagnostic hook: forces a curiosity scan right now
    /// (otherwise it runs every 8th cycle).</summary>
    public void CuriosityScanForTest(int cycle) => RunCuriosityScan(cycle);

    private void RunCuriosityScan(int cycle)
    {
        if (cycle % 8 != 0) return;
        var goals = Module<Goals.GoalModule>();
        Curiosity.RefreshKnown();
        Curiosity.EnsureGoals(goals);
        foreach (var goal in goals?.AllGoals() ?? Array.Empty<Goals.Goal>())
        {
            if (goal.Name.StartsWith("learn about ", StringComparison.Ordinal) &&
                _meanings.ContainsKey(goal.Name["learn about ".Length..]))
            {
                goals!.ReportProgress(goal, 1.0);
            }
        }
    }

    private DecisionTrace BuildTrace(CognitiveContext ctx, MindResponse response, bool usedFallback)
    {
        return new DecisionTrace
        {
            Source = usedFallback
                ? (response.StyleName == "dialogue" ? "trained dialogue" : "fallback composer")
                : "cognitive module",
            Confidence = response.Confidence,
            StyleName = response.StyleName,
            Recalled = ctx.Recalled.Count,
            Mood = Mood.Word(),
            Stimulus = ctx.Stimulus.Content,
            Note = _cycleNote,
        };
    }

    // ------------------------------------------------------------------
    // The cognitive cycle
    // ------------------------------------------------------------------

    /// <summary>
    /// Processes a stimulus through the full cognitive cycle and produces a response.
    /// </summary>
    public MindResponse Process(Stimulus stimulus)
    {
        if (stimulus is null) throw new ArgumentNullException(nameof(stimulus));
        _clock.Restart();
        int cycle;
        CognitiveContext ctx;
        lock (_gate)
        {
            cycle = ++_cycles;
        }
        ctx = new CognitiveContext(this, cycle, stimulus);

        // FEATURE 23: resolve pronoun-only follow-ups against the last turn
        // (memory still stores the user's original words).
        _cycleNote = null;   // fresh note budget for this cycle
        var resolved = _coref.Resolve(stimulus.Content);
        if (resolved != stimulus.Content)
        {
            ctx.EffectiveContent = resolved;
            _cycleNote = "resolved pronoun to '" + Truncate(resolved, 30) + "'";
        }

        // CONVERSATIONAL UNDERSTANDING — when WithConversational(c =>
        // c.understand()) is on (the default), the mind tracks how the talk
        // moves from topic to topic. Whenever the subject shifts, a compact
        // note lands in memory (source "conversation"), so later recall knows
        // the SHAPE of the conversation — not just isolated lines.
        TrackConversationTopic(stimulus);

        // ROUND 35 — explicit tool call: @mindbuilder(...) is the model
        // invoking its own modifier; it speaks before the modules run and
        // they defer to an existing response.
        if (MindTools.TryInvoke(this, stimulus.Content) is { } explicitCall &&
            stimulus.Content.Contains("@mindbuilder", StringComparison.OrdinalIgnoreCase))
        {
            _cycleNote = "tool:" + explicitCall.Name;
            ctx.Response = new ResponseDraft(explicitCall.Reply, 0.8, -1, "tool");
        }

        foreach (var module in _modules.ToArray())
        {
            try
            {
                module.Process(ctx);
            }
            catch (Exception ex)
            {
                ModuleError?.Invoke(this, new ModuleErrorEventArgs(module.Name, ex));
                Stream?.Add("error", $"module '{module.Name}' failed: {ex.Message}");
            }
        }

        // ROUND 35 — implicit tool path: a modification-shaped ask that no
        // module answered runs the mindbuilder tool instead of a fuzzy
        // fallback ("add trait curiosity 0.9", "gguf scale norm 1.2").
        if (ctx.Response is null &&
            MindTools.TryInvoke(this, stimulus.Content) is { } toolCall)
        {
            _cycleNote = "tool:" + toolCall.Name;
            ctx.Response = new ResponseDraft(toolCall.Reply, 0.8, -1, "tool");
        }

        bool usedFallback = ctx.Response is null;
        ctx.Response ??= ComposeFallback(ctx);
        ctx.Response = ApplyMindBuiltins(ctx, usedFallback);

        // Learning acknowledgment is a PROMISE, not a style detail: any turn
        // that grew the knowledge base says so, no matter which module or
        // style produced the reply (a canned warm opener must never bury a
        // teaching moment).
        var factsLearned = ctx.Reasoning?.FactsLearned ?? 0;
        if (factsLearned > 0)
        {
            var said = ctx.Response.Content;
            if (!said.Contains("new thing", StringComparison.OrdinalIgnoreCase) &&
                !said.Contains("new fact", StringComparison.OrdinalIgnoreCase) &&
                !said.Contains("new piece", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response = new ResponseDraft(
                    said + Round20Helpers.PromiseFor(_promiseCounter++, factsLearned),
                    ctx.Response.Confidence, ctx.Response.StyleId, ctx.Response.StyleName);
            }
        }
        _clock.Stop();

        // FEATURE 2: mood-congruent recall ordering before the reply is sealed.
        ctx.Recalled = Mood.OrderRecall(ctx.Recalled);

        // FEATURE 51: ranked recall — the mood order stays as a positional
        // prior; recency and stored importance blend into the final order.
        ctx.Recalled = RecallRanker.Rank(ctx.Recalled, new DateTimeOffset(Clock()));

        var response = new MindResponse(
            cycle, ctx.Response.Content, ctx.Response.Confidence,
            ctx.Response.StyleId, ctx.Response.StyleName,
            ctx.Chain, ctx.Reasoning, ctx.Emotions, ctx.Recalled,
            _clock.Elapsed, DateTimeOffset.UtcNow);

        // The language models learn from everything the mind reads AND says,
        // so their next-token predictions track the actual conversation.
        ObserveLanguage(stimulus.Content);
        ObserveLanguage(response.Content);

        // Round 10/11: mood drift, calibration, trace, curiosity scan.
        Mood.Update(ctx.Emotions, ctx.Stimulus.Kind);
        if (ctx.Emotions is { } emoState)
        {
            // The snapshot's mood fields were declared but never driven —
            // the SlowMood is now their live source (FEATURE 1).
            emoState.MoodValence = Mood.Valence;
            emoState.MoodArousal = Mood.Arousal;
        }
        if (ctx.Stimulus.Kind == StimulusKind.Feedback &&
            ctx.Stimulus.Metadata.TryGetValue("reward", out var rewardText) &&
            double.TryParse(rewardText, System.Globalization.CultureInfo.InvariantCulture, out var reward))
        {
            Calibration.Record(LastResponse?.Confidence ?? response.Confidence, reward > 0);
            if (reward < 0 && LastResponse is not null && _lastStimulusText is not null)
                _errorDiary.Note(_lastStimulusText, "", LastResponse.Content);  // FEATURE 43
        }
        foreach (var w in ctx.Stimulus.Content.ToLowerInvariant()
                     .Split(' ', StringSplitOptions.RemoveEmptyEntries))
            Curiosity.Observe(w.Trim(',', '.', '!', '?', '"', '\''));
        try { RunCuriosityScan(cycle); }
        catch { /* curiosity never breaks the cycle */ }
        LastTrace = BuildTrace(ctx, response, usedFallback);
        // FEATURE 46: the speaker model quietly keeps observing (fast tone
        // of the message — the slow mood baseline barely moves per turn).
        User.Observe(ctx.Stimulus.Content, Emotions.SlowMood.Tone(ctx.Stimulus.Content));
        // FEATURE 12: vivid moments enter the autobiographical timeline —
        // flashbulb-grade appraisal emotion, or a high-intensity stimulus
        // (an event that arrives already marked as significant). Ordinary
        // chat (Observe default 0.5) never triggers this.
        if ((ctx.Emotions?.DominantIntensity ?? 0) >= 0.75 || ctx.Stimulus.Intensity >= 0.7)
            LifeTimeline.Record(cycle, "vivid moment - " + Truncate(ctx.Stimulus.Content ?? "", 50));
        _lastStimulusText = ctx.Stimulus.Content;
        _coref.Update(ctx.Stimulus.Content);

        lock (_gate) LastResponse = response;
        RaiseCycleCompleted(response);

        var saveEvery = Config.Persistence.AutoSaveEveryCycles;
        if (Store is not null && saveEvery > 0 && cycle % saveEvery == 0)
            _ = SaveAsync();

        _confidenceLog.Add(response.Confidence); // ROUND 22 uncertainty addon
        return response;
    }

    /// <summary>Asynchronously processes a stimulus.</summary>
    public Task<MindResponse> ProcessAsync(Stimulus stimulus, CancellationToken ct = default) =>
        Task.Run(() => Process(stimulus), ct);

    /// <summary>
    /// Convenience: process a piece of text input.
    /// </summary>
    public MindResponse Process(string text, double intensity = 0.5) =>
        Process(Stimulus.Text(text, intensity));

    /// <summary>
    /// Teaches the mind facts expressed in plain English, e.g.
    /// "birds are animals", "dogs have fur", "cats can climb".
    /// Returns the number of facts learned.
    /// In lenient mode with reasoning disabled, the sentence is kept as a
    /// plain memory and 0 is returned instead of throwing.
    /// </summary>
    public int Teach(string sentence)
    {
        if (string.IsNullOrWhiteSpace(sentence)) return 0;
        var facts = FactParser.Parse(sentence).ToList();
        var reasoning = Module<ReasoningModule>();
        if (reasoning is null)
        {
            if (!Config.LenientMode)
                throw new MindConfigurationException("Reasoning is not enabled; enable it with WithReasoning() to teach facts.");
            // Lenient: no knowledge base — keep the sentence as a memory.
            Memory?.Remember(sentence, MemoryKind.LongTerm, importance: 0.55, source: "taught");
            Stream?.Add("teach", "reasoning is not enabled; kept as a memory: " + sentence);
            return 0;
        }

        foreach (var f in facts) reasoning.Knowledge.Add(f);
        Memory?.Remember(sentence, MemoryKind.LongTerm, importance: 0.55, source: "taught");
        Stream?.Add("teach", $"learned {facts.Count} fact(s) from: {sentence}");
        EmotionalState?.Feel(EmotionType.Joy, 0.12); // learning feels good
        ObserveLanguage(sentence);
        return facts.Count;
    }

    // ------------------------------------------------------------------
    // Training
    // ------------------------------------------------------------------

    /// <summary>
    /// Trains the mind on a piece of text — the "train option" for growing a
    /// mind's knowledge AND its vocabulary. Each line can teach three kinds
    /// of things:
    ///
    ///   • facts ("birds are animals", "2 + 2 = 4") become knowledge,
    ///   • a counting sequence ("0, 1, 2, ..., 9") becomes the number line,
    ///   • plain conversational lines become SAYINGS — sentence shapes the
    ///     mind may speak in its own voice later. This is what "more words"
    ///     means concretely: the more sayings a mind owns, the more varied
    ///     its replies, and the less it repeats the same few sentences.
    ///
    /// Questions and conditional setups ("if i have no apples...") are
    /// requests, not knowledge or speech — they are skipped. Returns a
    /// <see cref="TrainingReport"/> of everything the pass added.
    /// </summary>
    public TrainingReport Train(string text)
    {
        var report = new TrainingReport();
        if (string.IsNullOrWhiteSpace(text)) return report;
        foreach (var line in text.Split('\n'))
            TrainLine(line, report);
        return report;
    }

    /// <summary>Bulk-trains the mind on a sequence of lines.</summary>
    public TrainingReport TrainAll(IEnumerable<string> lines)
    {
        var report = new TrainingReport();
        if (lines is null) return report;
        foreach (var line in lines)
            TrainLine(line, report);
        if (report.DialoguesTaught > 0 && !_milestoneDialogue)
        {
            _milestoneDialogue = true;
            LifeTimeline.Record(CycleCount, "learned my first dialogues");   // FEATURE 12
        }
        return report;
    }

    /// <summary>
    /// Teaches one WORD and its MEANING — the explicit "understand what a
    /// word is" option, usable from code exactly like this or from a corpus
    /// via the <c>#vocab word = meaning</c> directive. Teaching a word:
    /// <list type="bullet">
    /// <item>grows BOTH language models' vocabulary with it (the n-gram
    /// learns the word, the transformer's embedding table grows a fresh
    /// row), so the word is never <c>&lt;unk&gt;</c> again;</item>
    /// <item>files "word is meaning" as knowledge (and, when sayable, as a
    /// saying the mind can speak) plus a long-term memory entry;</item>
    /// <item>trains the question arc "what does word mean" → "word is
    /// meaning" through the dialogue path — so a served GGUF answers the
    /// question too, and the trained reply lands in
    /// <see cref="Dialogues"/> for retrieval.</item>
    /// </list>
    /// Returns the report of everything the lesson added.
    /// </summary>
    public TrainingReport Train(string word, string meaning)
    {
        var report = new TrainingReport();
        TrainWord(word, meaning, report);
        return report;
    }

    private void TrainWord(string? word, string? meaning, TrainingReport report)
    {
        if (string.IsNullOrWhiteSpace(word) || string.IsNullOrWhiteSpace(meaning)) return;
        var w = word.Trim().ToLowerInvariant();
        var m = meaning.Trim();
        report.Lines++;

        // 1. Vocabulary growth in both language models + the lexicon.
        LanguageModel.Observe(w);
        NeuralLanguageModel.EnsureWord(w);
        Lexicon?.Observe(w, 0);
        _meanings[w] = m;
        _repairVocab = null; // new meaning words must be foldable immediately

        // 1b. HOT-START: the new word's embedding becomes the (rescaled)
        //     mean of its meaning's words plus any taught synonym — it
        //     enters the model ALREADY near its semantic neighbors instead
        //     of at a random point, so one teaching line is enough to place
        //     it. Unknown seed words are skipped by SeedWordEmbedding.
        var seeds = TokenizeForSeeding(m);
        if (_synonyms.TryGetValue(w, out var syn)) seeds.Add(syn);
        if (seeds.Count > 0) NeuralLanguageModel.SeedWordEmbedding(w, seeds);

        // 2. The meaning as knowledge / saying / memory / language — the
        //    plain "word is meaning" line goes through the normal path so
        //    every module treats it exactly like a learned sentence.
        TrainLine($"{w} is {m}", report);

        // 3. The question arc, so asking for the word works verbatim.
        ObserveDialogue($"what does {w} mean", null, $"{w} is {m}");
        ObserveLanguage($"{w} means {m}");
        report.WordsTaught++;
        Stream?.Add("train", $"taught word: {w} = {Truncate(m, 40)}");
    }

    // Splits a meaning phrase into seed words for hot-start embedding
    // seeding — lowercased letter/digit runs; SeedWordEmbedding skips any
    // that are not in the vocabulary yet.
    private static List<string> TokenizeForSeeding(string phrase)
    {
        var seeds = new List<string>();
        foreach (var w in phrase.ToLowerInvariant().Split(' ',
                     StringSplitOptions.RemoveEmptyEntries))
        {
            var clean = new string(w.Where(char.IsLetterOrDigit).ToArray());
            if (clean.Length > 0) seeds.Add(clean);
        }
        return seeds;
    }

    // ------------------------------------------------------------------
    // Native media senses — hear sounds, watch videos, no transcription
    // and no frame files. Bindings are trained (see #sound / #video) and
    // recognition matches SIGNAL signatures against the trained book.
    // ------------------------------------------------------------------

    /// <summary>The trained media-sense bindings (sound/video → caption).</summary>
    public Cognify.Senses.MediaSenseBook Senses { get; } = new();

    /// <summary>Directory relative #sound/#video paths resolve against.</summary>
    public string MediaDirectory { get; set; } = "media";

    // ------------------------------------------------------------------
    // Round 10 — inner life, memory dynamics, self-awareness (FEATURES.md)
    // ------------------------------------------------------------------

    /// <summary>FEATURE 1: the slow mood baseline (drifts over cycles).</summary>
    public Emotions.SlowMood Mood { get; } = new();

    /// <summary>FEATURE 11: prospective memory — reminders that fire on
    /// future input.</summary>
    public Memory.ProspectiveBook Reminders { get; } = new();

    /// <summary>FEATURE 37: confidence calibration (Brier score over
    /// feedback outcomes).</summary>
    public Learning.CalibrationTracker Calibration { get; } = new();

    /// <summary>FEATURE 41: the capability registry behind "can you …?".</summary>
    public SelfModel Self { get; } = new();

    /// <summary>FEATURE 45: how the last reply came to be.</summary>
    public DecisionTrace? LastTrace { get; private set; }

    /// <summary>FEATURE 6: curiosity — words the mind uses but cannot
    /// explain, turned into goals.</summary>
    public Goals.CuriosityEngine Curiosity => _curiosity ??= new(
        () => _meanings.Keys);   // "known" = EXPLAINABLE (has a meaning), not merely seen

    private Goals.CuriosityEngine? _curiosity;
    private bool _selfSeeded;
    private string? _cycleNote;
    private HashSet<string>? _repairVocab;
    private int _repairVocabCycle = -16;

    // Round 11 — consolidation, coreference, debate, dreams, error diary.

    /// <summary>FEATURE 13: the consolidator behind mind.Consolidate().</summary>
    public Consolidator Consolidator { get; } = new();

    private readonly CoreferenceTracker _coref = new();     // FEATURE 23
    private readonly Learning.ErrorDiary _errorDiary = new();  // FEATURE 43
    private string? _lastStimulusText;

    // Round 12 — timeline, turn policy, user model, idioms.

    /// <summary>FEATURE 12: the mind's autobiographical timeline.</summary>
    public Timeline LifeTimeline { get; } = new();

    /// <summary>FEATURE 46: what the mind has observed about its speaker.</summary>
    public UserModel User { get; } = new();

    private bool _milestoneDialogue, _milestoneConsolidate, _milestoneDream, _milestoneMedia;

    // Round 13 — knowledge boundaries, calendar, dream journal.

    /// <summary>FEATURE 51: the journal of this mind's dreaming sessions.</summary>
    public Learning.DreamJournal DreamJournal { get; } = new();

    /// <summary>FEATURE 49: the mind's clock — injectable so tests and
    /// offline runs can pin "today".</summary>
    public Func<DateTime> Clock { get; set; } = static () => DateTime.UtcNow;

    /// <summary>FEATURE 11: stores a remember-the-future intention.</summary>
    public bool AddReminder(string trigger, string action, bool oneShot = true) =>
        Reminders.Add(trigger, action, oneShot);

    /// <summary>FEATURE 41: registers a capability the mind can answer for.</summary>
    public void RegisterSkill(string name, string[] keywords, double proficiency = 0.6) =>
        Self.Register(name, keywords, proficiency);

    /// <summary>FEATURE 45: renders how the last reply came to be.</summary>
    public string? ExplainLastResponse() => LastTrace?.Render();

    /// <summary>FEATURE 37: the plain-language calibration verdict.</summary>
    public string CalibrationReport() => Calibration.Report();

    /// <summary>FEATURE 3: demotes the weakest memories into the archive
    /// (recall can still raise them on a strong match).</summary>
    public IReadOnlyList<Memory.MemoryRecord> ForgetWeakest(int maxCount) =>
        Memory?.ArchiveWeakest(maxCount) ?? Array.Empty<Memory.MemoryRecord>();

    /// <summary>FEATURE 13: re-summarizes old episodes into compact semantic
    /// facts (each episode consolidates once) and stores them.</summary>
    public IReadOnlyList<string> Consolidate(int maxCount = 3)
    {
        if (Memory is null) return Array.Empty<string>();
        var summaries = Consolidator.Run(Memory.RecentTranscripts(20),
            t => ResponseComposer.TopicOf(t), maxCount);
        foreach (var s in summaries)
            Memory.Remember(s, MemoryKind.LongTerm, importance: 0.55, source: "consolidation");
        if (summaries.Count > 0 && !_milestoneConsolidate)
        {
            _milestoneConsolidate = true;
            LifeTimeline.Record(CycleCount, "consolidated my first memories");   // FEATURE 12
        }
        return summaries;
    }

    /// <summary>FEATURE 50: idle-time rehearsal — replay trained dialogues
    /// through the language models (with synonym augmentation), then
    /// consolidate episodes. Media re-tokenization is left to the operator
    /// (CPU cost) — dreams of sounds arrive with the workshop pass.</summary>
    public IReadOnlyList<string> Dream(int maxSteps = 4)
    {
        var report = new List<string>();
        foreach (var (user, reply, _) in Dialogues.All()
                     .OrderBy(p => p.User, StringComparer.Ordinal)
                     .Take(Math.Max(0, maxSteps)))
        {
            string variant = user;
            foreach (var kv in _synonyms)
                variant = variant.Replace(kv.Key, kv.Value, StringComparison.OrdinalIgnoreCase);
            ObserveLanguage(variant);
            ObserveLanguage(reply);
            report.Add("rehearsed: " + user + " -> " + reply +
                       (variant != user ? " (variant: " + variant + ")" : ""));
        }
        foreach (var s in Consolidate(2)) report.Add("consolidated — " + s);
        if (report.Count > 0)
        {
            DreamJournal.Record(CycleCount, report);   // FEATURE 51
            if (!_milestoneDream)
            {
                _milestoneDream = true;
                LifeTimeline.Record(CycleCount, "dreamed for the first time");   // FEATURE 12
            }
        }
        return report;
    }

    /// <summary>FEATURE 43: remember a mistake and (optionally) its
    /// correction; matching situations surface the note before answering.</summary>
    public bool NoteMistake(string situation, string correction) =>
        _errorDiary.Note(situation, correction, LastResponse?.Content ?? "");

    /// <summary>FEATURE 12: the recent moments of this mind's life.</summary>
    public IReadOnlyList<string> LifeStory(int max = 8) => LifeTimeline.Recent(max);

    /// <summary>FEATURE 46: what the mind has actually observed about the
    /// speaker — no invented facts, only aggregates from real turns.</summary>
    public IReadOnlyDictionary<string, string> Profile() => User.Profile();

    /// <summary>FEATURE 51: the recent dreaming sessions, oldest first.</summary>
    public IReadOnlyList<string> RecentDreams(int max = 3) => DreamJournal.Recent(max);

    // Tokenizes a WAV clip and files the binding (returns false when the
    // clip cannot be read — the directive then stays a comment).
    private bool TrainSoundBinding(string path, string caption, TrainingReport report)
    {
        try
        {
            byte[] bytes = File.Exists(path) ? File.ReadAllBytes(path) : [];
            if (bytes.Length == 0)
            {
                Stream?.Add("train", $"sound clip missing: {path}");
                return false;
            }
            var signature = Cognify.Senses.AudioSignalTokenizer.Tokenize(
                Cognify.Senses.WavReader.Read(bytes));
            if (Senses.Add("sound", caption, signature.Vector))
            {
                TrainLine(caption, report);   // the caption trains as language too
                Stream?.Add("train", $"taught sound: {Path.GetFileName(path)} = {Truncate(caption, 40)}");
            }
            report.Lines++;
            return true;
        }
        catch (InvalidDataException ex)
        {
            Stream?.Add("train", $"sound clip unreadable: {ex.Message}");
            return false;
        }
    }

    // Tokenizes a video clip (.rawvid natively, any container via the
    // ffmpeg pipe when installed) and files the binding.
    private bool TrainVideoBinding(string path, string caption, TrainingReport report)
    {
        try
        {
            if (!File.Exists(path))
            {
                Stream?.Add("train", $"video clip missing: {path}");
                return false;
            }
            var signature = Cognify.Senses.VisualSignalTokenizer.Tokenize(
                Cognify.Senses.VideoSources.Open(path));
            if (Senses.Add("video", caption, signature.Vector))
            {
                TrainLine(caption, report);
                Stream?.Add("train", $"taught video: {Path.GetFileName(path)} = {Truncate(caption, 40)}");
            }
            report.Lines++;
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException or IOException)
        {
            Stream?.Add("train", $"video clip unreadable: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// HEARS a sound CLIP FILE natively (the existing <c>Hear(text)</c> is
    /// the spoken-words cycle path; THIS is the raw-waveform path): the
    /// waveform is parsed and tokenized spectrally (Goertzel bands — never
    /// transcribed) and matched against the trained sound bindings. Returns
    /// the mind's description of what it heard, or null when the clip is
    /// unopenable. The description also lands in memory, so hearing
    /// something again recalls the last time.
    /// </summary>
    public string? HearFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var backend = new Cognify.Senses.NativeAudioBackend(Senses);
            var features = backend.Analyze(new Cognify.Audio.AudioInput(path));
            Memory?.Remember(features.Description, MemoryKind.Episodic,
                importance: 0.4 + 0.3 * features.Loudness, source: "heard");
            Stream?.Add("hear", Truncate(features.Description, 60));
            return features.Description;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// WATCHES a video CLIP FILE natively: frames stream in memory (never
    /// written as image files), get tokenized temporally (motion/palette
    /// rhythm) and matched against the trained video bindings. Returns the
    /// mind's description of what it saw, or null when the clip is
    /// unopenable.
    /// </summary>
    public string? WatchFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var backend = new Cognify.Senses.NativeVisionBackend(Senses);
            var scene = backend.Analyze(new Cognify.Perception.VisualInput(path));
            Memory?.Remember(scene.Caption, MemoryKind.Episodic,
                importance: 0.4 + 0.3 * Math.Clamp(scene.Brightness, 0, 1), source: "watched");
            Stream?.Add("watch", Truncate(scene.Caption, 60));
            return scene.Caption;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    // Corpus directives — '#' lines that COMMAND instead of comment:
    //   #vocab  word = meaning      teach one word and its meaning
    //   #dialog user | reply        train a direct dialogue pair
    //   #think  user | thought | reply   train a thinking-dialogue pair
    //   #say    line                force a saying into the spoken vocabulary
    //   #fact   line                force fact parsing (skips the saying path)
    //   #synonym a = b             train a synonym pair (feeds data augmentation)
    //   #sound  file = caption     teach a real sound clip (native hearing)
    //   #video  file = caption     teach a real video clip (native watching)
    // Unknown '#…' lines stay comments, exactly like before.
    private static readonly HashSet<string> DirectiveKinds = new(StringComparer.Ordinal)
        { "vocab", "dialog", "think", "say", "fact", "synonym", "sound", "video" };

    private static bool IsDirective(string line)
    {
        var t = line.TrimStart();
        if (!t.StartsWith("#")) return false;
        var word = t[1..].TrimStart();
        int space = word.IndexOf(' ');
        var kind = space < 0 ? word : word[..space];
        return DirectiveKinds.Contains(kind);
    }

    private bool TryTrainDirective(string line, TrainingReport report)
    {
        var t = line.Trim();
        if (!t.StartsWith("#")) return false;
        var body = t[1..].Trim();
        int space = body.IndexOf(' ');
        var kind = space < 0 ? body : body[..space];
        var rest = space < 0 ? "" : body[(space + 1)..].Trim();
        if (!DirectiveKinds.Contains(kind)) return false;

        switch (kind)
        {
            case "vocab":
            {
                int eq = rest.IndexOf('=');
                if (eq <= 0) return false;   // malformed → comment
                TrainWord(rest[..eq].Trim(), rest[(eq + 1)..].Trim(), report);
                return true;
            }
            case "dialog":
            {
                var parts = rest.Split('|');
                if (parts.Length != 2 || parts[0].Trim().Length == 0) return false;
                ObserveDialogue(parts[0].Trim(), null, parts[1].Trim());
                report.DialoguesTaught++;
                return true;
            }
            case "think":
            {
                var parts = rest.Split('|');
                if (parts.Length != 3 || parts[0].Trim().Length == 0) return false;
                ObserveDialogue(parts[0].Trim(), parts[1].Trim(), parts[2].Trim());
                report.DialoguesTaught++;
                return true;
            }
            case "say":
            {
                if (rest.Length == 0) return false;
                if (Phrases.Add(rest)) report.SayingsAdded++;
                Memory?.Remember(rest, MemoryKind.LongTerm, importance: 0.5, source: "trained");
                ObserveLanguage(rest);
                report.Lines++;
                return true;
            }
            case "fact":
            {
                if (rest.Length == 0) return false;
                TrainLine(rest, report);
                return true;
            }
            case "synonym":
            {
                int eq = rest.IndexOf('=');
                if (eq <= 0) return false;   // malformed → comment
                var a = rest[..eq].Trim().ToLowerInvariant();
                var b = rest[(eq + 1)..].Trim().ToLowerInvariant();
                if (a.Length == 0 || b.Length == 0) return false;
                _synonyms[a] = b;
                _synonyms[b] = a;            // pairs work in both directions
                Dialogues.SetSynonyms(_synonyms);   // retrieval folds synonyms too
                // Hot-start each side from the other — the pair's words now
                // sit at the same spot in embedding space before training.
                if (_synonyms.Count > 0)
                {
                    NeuralLanguageModel.SeedWordEmbedding(a, [b]);
                    NeuralLanguageModel.SeedWordEmbedding(b, [a]);
                    foreach (var taught in new[] { a, b })
                        if (_meanings.TryGetValue(taught, out var mm))
                            NeuralLanguageModel.SeedWordEmbedding(
                                taught, TokenizeForSeeding(mm));
                }
                report.Lines++;
                return true;
            }
            case "sound" or "video":
            {
                // #sound clip.wav = caption   /   #video clip.mp4 = caption
                // NATIVE media teaching: the signal is tokenized by the
                // sense (spectral / temporal), the binding goes into the
                // media-sense book, and the caption trains through the
                // normal language path so the mind can TALK about what it
                // heard/saw. No transcription, no frame files.
                int eq = rest.IndexOf('=');
                if (eq <= 0) return false;   // malformed → comment
                var file = rest[..eq].Trim().Trim('"');
                var caption = rest[(eq + 1)..].Trim();
                if (file.Length == 0 || caption.Length == 0) return false;
                bool ok = kind == "sound"
                    ? TrainSoundBinding(Path.IsPathRooted(file) ? file : Path.Combine(MediaDirectory, file), caption, report)
                    : TrainVideoBinding(Path.IsPathRooted(file) ? file : Path.Combine(MediaDirectory, file), caption, report);
                return ok;
            }
            default:
                return false;
        }
    }

    /// <summary>
    /// Trains the mind from a corpus file: one utterance per line, blank
    /// lines and '#' comment lines are ignored. Returns the training report.
    /// </summary>
    /// <param name="path">Corpus file path.</param>
    /// <param name="validationSplit">
    /// Fraction of the file held OUT of training and scored instead — 0.2
    /// trains on 80% and validates on the rest. The split is a deterministic
    /// shuffle (seeded by <paramref name="splitSeed"/>) so the same file and
    /// seed always hold out the same lines; the report carries the held-out
    /// lines' cross-entropy under the trained transformer
    /// (<see cref="TrainingReport.ValidationLoss"/>, nats/token — the same
    /// metric deep training minimizes). Validation does NOT touch the
    /// weights or the language buffer. 0 (default) trains on every line,
    /// exactly like before.
    /// </param>
    /// <param name="splitSeed">Shuffle seed for the split; keep it fixed to
    /// make runs comparable.</param>
    public TrainingReport TrainFile(string path, double validationSplit = 0.0, int splitSeed = 42)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Training file not found: {path}", path);
        var raw = File.ReadAllLines(path);
        // Directives (#vocab / #dialog / #think / #say / #fact) are COMMANDS,
        // not corpus content: they always train, and they never sit in the
        // validation split — the held-out tail is for scoring plain lines.
        var directives = raw
            .Where(l => !string.IsNullOrWhiteSpace(l) && IsDirective(l))
            .ToList();
        var lines = raw
            .Where(l => !string.IsNullOrWhiteSpace(l) && !(l.TrimStart().StartsWith("#") && IsDirective(l)))
            .ToList();

        double split = double.IsNaN(validationSplit) ? 0 : Math.Clamp(validationSplit, 0.0, 0.5);
        int holdOut = lines.Count >= 2 && split > 0
            ? Math.Clamp((int)(lines.Count * split), 1, lines.Count - 1)
            : 0;

        var report = TrainAll(directives);
        var body = TrainAll(holdOut == 0 ? lines : lines.Take(lines.Count - holdOut));
        report.Lines += body.Lines;
        report.FactsLearned += body.FactsLearned;
        report.SayingsAdded += body.SayingsAdded;
        report.SequencesTaught += body.SequencesTaught;
        report.WordsTaught += body.WordsTaught;
        report.DialoguesTaught += body.DialoguesTaught;
        report.ValidationSplit = split;
        report.ValidationLines = holdOut;
        if (holdOut > 0)
        {
            // Deterministic shuffle → the held-out lines are a random-but-
            // reproducible sample, not the file's tail (corpus files are
            // often ordered by topic; a tail split would skew validation).
            var shuffled = new List<string>(lines);
            var rng = new Random(splitSeed);
            for (int i = shuffled.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
            }

            var (loss, tokens) = NeuralLanguageModel.Evaluate(shuffled.TakeLast(holdOut));
            report.ValidationLoss = loss;
            report.ValidationWords = tokens;
        }
        return report;
    }

    /// <summary>
    /// Synthesizes this mind's OWN llama.cpp chat template from its live
    /// state — thinking switch/level/ceiling, capabilities, tools, name and
    /// description go into a provenance comment (renders nothing,
    /// extractable from GET /props next to the manifest), and the format
    /// core gets only the branches this mind needs: a tools block exists
    /// only for minds with the tools capability, and the assistant cue
    /// carries the Qwen3 enable_thinking kwarg handling only for minds that
    /// can think. Deterministic; <see cref="ApplyChatTemplate"/> defaults to
    /// exactly this, llama.cpp's minja accepts it, and the GGUF exporter
    /// embeds it after a render self-verification. Pass
    /// <paramref name="manifestJson"/> (the escaped capability-manifest JSON)
    /// to also embed the <c>set</c> line the exported file carries.
    /// </summary>
    public string GenerateChatTemplate(string? manifestJson = null) =>
        ChatTemplateGenerator.Generate(this, manifestJson);

    /// <summary>
    /// Renders a conversation through a Jinja chat template — the same
    /// templates llama.cpp serves with --jinja (ChatML, Qwen3, Llama-3.1,
    /// Zephyr, the mind's own exported one), rendered by the built-in engine
    /// (<see cref="ChatJinja"/>, a minja-compatible subset — no external
    /// dependency). Messages are role/content dictionaries or (role, content)
    /// tuples; a null template uses the mind's own format — the one the GGUF
    /// exporter embeds, minus the manifest line (that rides in the exported
    /// file for GET /props). Extra variables become template context, so
    /// Qwen3's enable_thinking=false drops the thinking cue; bos_token /
    /// eos_token default to the mind's special tokens like llama-server does.
    /// </summary>
    public string ApplyChatTemplate(
        IEnumerable<object?> messages,
        string? template = null,
        IEnumerable<Dictionary<string, object?>>? tools = null,
        bool addGenerationPrompt = false,
        IReadOnlyDictionary<string, object?>? extraVariables = null)
    {
        var normalized = new List<object?>();
        foreach (var message in messages)
        {
            if (message is Dictionary<string, object?> dict)
            {
                normalized.Add(new Dictionary<string, object?>(dict, StringComparer.Ordinal));
            }
            else if (message is ValueTuple<string, object?> pair)
            {
                normalized.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["role"] = pair.Item1,
                    ["content"] = pair.Item2,
                });
            }
            else if (message is ValueTuple<string, string> pair2)
            {
                normalized.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["role"] = pair2.Item1,
                    ["content"] = pair2.Item2,
                });
            }
            else
            {
                throw new CognifyException(
                    "chat template messages must be role/content dictionaries " +
                    "or (role, content) tuples");
            }
        }
        template ??= GenerateChatTemplate();
        var variables = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (extraVariables is not null)
            foreach (var pair in extraVariables) variables[pair.Key] = pair.Value;
        variables.TryAdd("messages", normalized);
        variables.TryAdd("bos_token", "<bos>");
        variables.TryAdd("eos_token", "<eos>");
        variables["add_generation_prompt"] = addGenerationPrompt;
        if (tools is not null)
            variables["tools"] = tools.ToList<object?>();
        return ChatJinja.Render(template, variables);
    }

    private void TrainLine(string? raw, TrainingReport report)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        var line = raw.Trim();
        if (line.StartsWith("#"))
        {
            // '#' lines command (when they are directives) or comment.
            if (!TryTrainDirective(line, report)) return;   // plain comment
            return;
        }
        report.Lines++;

        // 1. Knowledge: facts (plain or arithmetic) into the knowledge base.
        int factsBefore = 0;
        var reasoning = Module<ReasoningModule>();
        if (reasoning is not null)
        {
            // "factsBefore" counts PARSED facts, not newly-added ones: a line
            // whose fact we already know is still knowledge-shaped — it must
            // never leak into the sayings vocabulary on re-training.
            var parsed = FactParser.Parse(line).ToList();
            foreach (var fact in parsed)
                if (reasoning.Knowledge.Add(fact))
                    report.FactsLearned++;
            factsBefore = parsed.Count;
            if (reasoning.Arithmetic.TeachSequence(line)) report.SequencesTaught++;
        }

        // 2. Vocabulary: a line that taught nothing and is not a request is
        //    conversational — it becomes a saying the mind can speak later.
        bool becameSaying = factsBefore == 0 && IsSayable(line) && Phrases.Add(line);
        if (becameSaying) report.SayingsAdded++;

        // 3. Sayings also become long-term memories (source: "trained"), so
        //    recall keeps working alongside the phrase pool.
        if (becameSaying)
            Memory?.Remember(line, MemoryKind.LongTerm, importance: 0.5, source: "trained");

        // Every training line also feeds the language models, so a trained
        // corpus directly improves the mind's language predictions.
        ObserveLanguage(line);

        Stream?.Add("train", $"trained on: {Truncate(line, 60)}");
        EmotionalState?.Feel(EmotionType.Joy, 0.08);
    }

    // Lines that assert nothing (questions, conditionals) never become
    // sayings — they are requests or setups, not things to say.
    private static readonly string[] QuestionStarters =
        { "what", "who", "when", "where", "why", "how", "is", "are", "do",
          "does", "did", "can", "could", "would", "will", "tell", "say", "name" };

    private static bool IsSayable(string line)
    {
        var t = line.Trim();
        if (t.Length < 3 || t.Length > 300 || t.Contains('?')) return false;
        var first = t.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]
                     .Trim(',', '.', '!', ':', ';').ToLowerInvariant();
        return first != "if" && !QuestionStarters.Contains(first);
    }

    /// <summary>
    /// Convenience: asks the mind a question in plain English (routed through
    /// the normal cognitive cycle so reasoning, memory and emotion all apply).
    /// </summary>
    /// <summary>ROUND 34 — the Counterfactual Annealing Loop: alternate
    /// adversarial falsification with temperature-scheduled compression so
    /// a hypothesis set keeps improving instead of plateauing. The mind
    /// seeds the loop with the candidate pool and the mode→verifier checks
    /// (code execution, math/units, schema, rubric) and returns the
    /// distilled report. See Core/CalLoop.cs for the two engineered
    /// catches (probe collapse via avoid_modes, capped reheats).</summary>
    public CalReport RunCounterfactualLoop(string task,
        IReadOnlyDictionary<string, double> hypotheses,
        IDictionary<CalProbeMode, Func<string, CalProbe, CalVerdict>>? verifiers = null,
        int maxIterations = 6, int maxReheats = 2)
    {
        var cal = new CounterfactualAnnealingLoop
        {
            MaxIterations = maxIterations,
            MaxReheats = maxReheats
        };
        foreach (var (candidate, utility) in hypotheses)
            cal.Hypothesis(candidate, utility);
        if (verifiers is not null)
            foreach (var (mode, check) in verifiers)
                cal.VerifyWith(mode, check);
        return cal.Run(task);
    }

    public MindResponse Ask(string question) =>
        Process(new Stimulus(question, StimulusKind.Text, 0.6));

    /// <summary>
    /// Reinforces the last response with a reward in -1..1. Positive rewards
    /// train the network to produce more of the chosen response style.
    /// In lenient mode with self-learning disabled, the reward only stirs the
    /// mind's emotions instead of throwing.
    /// </summary>
    public void Reinforce(double reward)
    {
        var learning = Learning;
        if (learning is null)
        {
            if (!Config.LenientMode)
                throw new MindConfigurationException("Self-learning is not enabled; enable it with WithSelfLearning().");
        }
        else
        {
            learning.Reinforce(reward);
        }

        if (EmotionalState is not null)
        {
            EmotionalState.Feel(reward >= 0 ? EmotionType.Joy : EmotionType.Sadness,
                                Math.Min(1.0, Math.Abs(reward) * 0.6));
        }
    }

    // ------------------------------------------------------------------
    // Multimodal + agent conveniences
    // ------------------------------------------------------------------

    /// <summary>
    /// Shows the mind an image (a textual scene description unless a real
    /// vision backend is plugged in) and runs the full cognitive cycle on it.
    /// Throws <see cref="MindConfigurationException"/> when vision is disabled
    /// and the mind is not lenient; in lenient mode the description still goes
    /// through the full cognitive cycle as plain text.
    /// </summary>
    public MindResponse See(string description, IReadOnlyDictionary<string, string>? metadata = null, double intensity = 0.6)
    {
        if (!HasModule<Cognify.Perception.VisionModule>())
        {
            if (!Config.LenientMode)
                throw new MindConfigurationException("Vision is not enabled; enable it with WithVision().");
            Stream?.Add("vision", "vision is not enabled; registering the scene as text");
        }
        return Process(Stimulus.Image(description, intensity, metadata));
    }

    /// <summary>
    /// Lets the mind hear a sound or speech clip and runs the full cognitive
    /// cycle on it. Throws <see cref="MindConfigurationException"/> when audio
    /// is disabled and the mind is not lenient; in lenient mode the content
    /// still goes through the full cognitive cycle as plain text.
    /// </summary>
    public MindResponse Hear(string content, IReadOnlyDictionary<string, string>? metadata = null, double intensity = 0.6)
    {
        if (!HasModule<Cognify.Audio.AudioModule>())
        {
            if (!Config.LenientMode)
                throw new MindConfigurationException("Audio is not enabled; enable it with WithAudio().");
            Stream?.Add("audio", "audio is not enabled; registering the clip as text");
        }
        return Process(Stimulus.Audio(content, intensity, metadata));
    }

    /// <summary>
    /// Invokes a registered tool directly, outside the cognitive cycle.
    /// Throws <see cref="MindConfigurationException"/> when tools are disabled
    /// and the mind is not lenient; in lenient mode a failed result is
    /// returned instead.
    /// </summary>
    public Cognify.Tools.ToolResult InvokeTool(string toolName, IReadOnlyDictionary<string, string>? arguments = null)
    {
        _toolLog.Add(toolName); // ROUND 22 tools addon
        var tools = Tools;
        if (tools is null)
        {
            if (!Config.LenientMode)
                throw new MindConfigurationException("Tool use is not enabled; enable it with WithTools().");
            return Cognify.Tools.ToolResult.Fail(
                $"Tool use is not enabled (lenient mode: '{toolName}' was not invoked).");
        }
        return tools.Invoke(toolName, arguments);
    }

    /// <summary>
    /// Generates an image / video / speech / sound artifact.
    /// Throws <see cref="MindConfigurationException"/> when generation is
    /// disabled and the mind is not lenient; in lenient mode null is returned.
    /// </summary>
    public Cognify.Generation.MediaArtifact? GenerateMedia(string prompt, Cognify.Generation.MediaType type,
        double seconds = 0, string style = "")
    {
        var generation = MediaGeneration;
        if (generation is null)
        {
            if (!Config.LenientMode)
                throw new MindConfigurationException("Media generation is not enabled; enable it with WithMediaGeneration().");
            return null; // lenient: nothing was generated
        }
        return generation.Generate(prompt, type, seconds, style);
    }

    /// <summary>
    /// Generates an artifact from a full request (size hints included) and
    /// records it in the gallery. Convenience overload of
    /// <see cref="GenerateMedia(string, Cognify.Generation.MediaType, double, string)"/>.
    /// </summary>
    public Cognify.Generation.MediaArtifact? GenerateMedia(Cognify.Generation.GenerationRequest request)
    {
        var generation = MediaGeneration;
        if (generation is null)
        {
            if (!Config.LenientMode)
                throw new MindConfigurationException("Media generation is not enabled; enable it with WithMediaGeneration().");
            return null; // lenient: nothing was generated
        }
        return generation.Generate(request);
    }

    /// <summary>
    /// Explicit web search: runs the manual-only <c>web-search</c> tool and,
    /// when it succeeds, LEARNS from the results — snippets become long-term
    /// memories (recallable later), clean "X is Y" sentences in them become
    /// knowledge-base facts (source "web"), and the text feeds the
    /// next-token language model. Words from the query are marked as spoken
    /// so the mind stops asking what they mean.
    ///
    /// <para><paramref name="focus"/> is the demo's suggestion argument —
    /// <c>/searchweb "Flowers" Look for any information on flowers</c>. The
    /// quoted part stays the search query; the suggestion STEERS what she
    /// takes from the results: hits matching the focus words are learned
    /// first and reported first.</para>
    ///
    /// This is deliberately the ONLY explicit path to web search: the tool is
    /// manual-only and never auto-fires inside the cognitive cycle, so the
    /// mind goes online exactly when asked (or, with WithAutoWebFetch, when
    /// SHE notices a knowledge gap — that path runs through here too).
    /// Throws <see cref="MindConfigurationException"/> when tools are
    /// disabled and the mind is not lenient; in lenient mode a failed result
    /// is returned instead.
    /// </summary>
    public Cognify.Tools.ToolResult SearchWeb(string query, string? focus = null)
    {
        if (string.IsNullOrWhiteSpace(query))
            return Cognify.Tools.ToolResult.Fail("No search query given.");
        var tools = Tools;
        if (tools is null)
        {
            if (!Config.LenientMode)
                throw new MindConfigurationException("Tool use is not enabled; enable it with WithTools() or WithWebSearch().");
            return Cognify.Tools.ToolResult.Fail(
                "Web search is not enabled (lenient mode: nothing was searched).");
        }

        // Restored minds may predate the web-search registration — make sure
        // the tool exists before invoking it.
        if (tools.Registry.Get("web-search") is null)
            tools.Registry.Register(new Cognify.Tools.WebSearchTool(
                Config.Tools.WebSearchBackend as Cognify.Tools.IWebSearchBackend,
                pageFetcher: Config.Tools.WebPageFetcher as Cognify.Tools.IWebPageFetcher,
                exploration: Config.Tools.WebExploration));

        var args = new Dictionary<string, string> { ["query"] = query.Trim() };
        if (!string.IsNullOrWhiteSpace(focus)) args["focus"] = focus.Trim();
        var result = tools.Invoke("web-search", args, query);
        if (result.Success)
            LearnFromWeb(query.Trim(), result, focus);
        return result;
    }

    /// <summary>
    /// Her own WebFetch-and-explore: reads a starting page and FOLLOWS its
    /// internal links (same host, focus-steered) so the mind is not locked
    /// to one page or one search engine — <c>/explore https://… wiki/Apple
    /// Look for any information on flowers</c> reads the page plus related
    /// pages whose addresses/anchors match the suggestion. Everything read
    /// LEARNS: page texts become recallable memories (source "web"), clean
    /// factual sentences become knowledge facts, and the text feeds the
    /// next-token language model. Focus words count as known afterwards.
    /// Manual by nature — only a caller (the demo command, a program) runs
    /// it; the cognitive cycle never explores on its own.
    /// Throws <see cref="MindConfigurationException"/> when tools are
    /// disabled and the mind is not lenient; in lenient mode a failed result
    /// is returned instead.
    /// </summary>
    public Cognify.Tools.ToolResult ExploreUrl(string url, string? focus = null)
    {
        if (string.IsNullOrWhiteSpace(url))
            return Cognify.Tools.ToolResult.Fail("No web url given. Usage: /explore <url> [suggestion].");
        if (Tools is null && !Config.LenientMode)
            throw new MindConfigurationException("Tool use is not enabled; enable it with WithTools() or WithWebSearch().");
        if (Tools is null)
            return Cognify.Tools.ToolResult.Fail(
                "Web exploration is not enabled (lenient mode: nothing was read).");

        var exploration = ExploreWebCore(url, focus, out var error);
        if (exploration is null)
            return Cognify.Tools.ToolResult.Fail(error ?? $"I could not explore {url}.");

        var pages = exploration.Pages;
        if (pages.Count == 0)
            return Cognify.Tools.ToolResult.Fail(
                $"I could not read anything at {url} — the site refused or the page had no readable text. Try another url.");

        LearnFromPages(pages, focus);

        var lines = new List<string>
        {
            $"I explored \"{pages[0].Title}\"" +
            (pages.Count > 1 ? $" and followed {pages.Count - 1} related page(s) inside the site" : "") +
            ":"
        };
        for (int i = 0; i < pages.Count; i++)
            lines.Add($" {i + 1}. {pages[i].Title} — {pages[i].Excerpt(160)} ({HostOf(pages[i].Url)})");
        lines.Add("It is all in my memory now — ask me about it anytime.");

        return Cognify.Tools.ToolResult.Ok(string.Join("\n", lines),
            new Dictionary<string, object>
            {
                ["url"] = url.Trim(),
                ["pages"] = pages,
                ["titles"] = pages.Select(p => p.Title).ToList(),
            });
    }

    /// <summary>
    /// The mind-level web reader: opens ONE page — the readable text of the
    /// page itself, not just what a search snippet said — and LEARNS from it.
    /// Everything read becomes recallable memory (source "web"), clean
    /// factual sentences become knowledge facts, and the text feeds the
    /// next-token language model. No search happens; use
    /// <see cref="SearchWeb"/> to find pages and <see cref="ExploreUrl"/> to
    /// walk a whole site. Manual by nature — only a caller runs it; the
    /// cognitive cycle never explores on its own.
    /// Throws <see cref="MindConfigurationException"/> when tools are
    /// disabled and the mind is not lenient; in lenient mode a failed result
    /// is returned instead.
    /// </summary>
    public Cognify.Tools.ToolResult ExploreWeb(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return Cognify.Tools.ToolResult.Fail("No web url given. Usage: /explore <url>.");
        if (Tools is null && !Config.LenientMode)
            throw new MindConfigurationException("Tool use is not enabled; enable it with WithTools() or WithWebSearch().");
        if (Tools is null)
            return Cognify.Tools.ToolResult.Fail(
                "Web exploration is not enabled (lenient mode: nothing was read).");

        var address = url.Trim();
        if (!address.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !address.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            address = "https://" + address;

        var exploration = ExploreWebCore(address, null, out var error, singlePage: true);
        if (exploration is null || exploration.Pages.Count == 0)
            return Cognify.Tools.ToolResult.Fail(error ??
                $"I could not read anything at {url} — the site refused or the page had no readable text. Try another url.");

        var page = exploration.Pages[0];
        LearnFromPages(exploration.Pages, null);

        var host = HostOf(page.Url);
        var preview = Mind.Truncate(page.Text.Replace('\n', ' '), 300);
        var lines = new List<string>
        {
            $"Here is what I read on {host}{(page.Title.Length > 0 ? $" — \"{page.Title}\"" : "")}:",
            $" {preview}",
            "It is all in my memory now — ask me about it anytime.",
        };
        return Cognify.Tools.ToolResult.Ok(string.Join("\n", lines),
            new Dictionary<string, object>
            {
                ["url"] = page.Url,
                ["pages"] = exploration.Pages,
                ["text"] = page.Text,
            });
    }

    /// <summary>
    /// Shared exploration core for <see cref="ExploreUrl"/> and
    /// <see cref="ExploreWeb"/>: runs the configured page fetcher through the
    /// web explorer and classifies failures the honest way. Returns null and
    /// sets <paramref name="error"/> when nothing could be read.
    /// </summary>
    private Cognify.Tools.WebExploration? ExploreWebCore(string url, string? focus,
        out string? error, bool singlePage = false)
    {
        error = null;
        var options = new Cognify.Tools.WebExplorationOptions()
            .Pages(Config.Tools.ExploreMaxPages);
        if (singlePage)
        {
            options.Pages(1);
            options.Follow(false);
        }
        var explorer = new Cognify.Tools.WebExplorer(
            Config.Tools.WebPageFetcher as Cognify.Tools.IWebPageFetcher, options);
        Cognify.Tools.WebExploration exploration;
        try
        {
            exploration = singlePage
                ? explorer.Explore("", url)
                : explorer.ExploreSite(url, focus);
        }
        catch (Cognify.Tools.WebSearchException ex)
        {
            var advice = ex.Reason switch
            {
                Cognify.Tools.WebSearchFailure.Offline =>
                    "Reading a page needs an internet connection — check the network and try again.",
                _ => "That address did not look like a readable web page. Try another url.",
            };
            error = $"I could not explore {url}: {ex.Message}. {advice}";
            return null;
        }
        catch (Exception ex)
        {
            error = $"I could not explore {url}: {ex.Message}.";
            return null;
        }
        return exploration;
    }

    private static string HostOf(string url)
    {
        try { return new Uri(url).Host; }
        catch (UriFormatException) { return ""; }
    }

    /// <summary>Feeds explored pages into memory, knowledge and language.</summary>
    private void LearnFromPages(IReadOnlyList<Cognify.Tools.WebPage> pages, string? focus)
    {
        // 1. Recallable memories — she "remembers" what she read.
        int stored = 0;
        foreach (var page in pages)
        {
            foreach (var chunk in Chunk(page.Text, 400).Take(2))
            {
                Memory?.Remember($"Web: {page.Title}. {chunk} (source: {page.Url})",
                    MemoryKind.LongTerm, importance: 0.6, source: "web");
                if (++stored >= 4) break;
            }
            if (stored >= 4) break;
        }

        // 2. Knowledge: clean factual sentences in the page text become facts.
        if (Reasoning is { } reasoning)
        {
            int added = 0;
            foreach (var page in pages)
            {
                foreach (var fact in FactParser.Parse(page.Text))
                {
                    var sourced = new Fact(fact.Subject, fact.Predicate, fact.Object,
                        Math.Min(fact.Confidence, 0.6), "web");
                    if (reasoning.Knowledge.Add(sourced)) added++;
                    if (added >= 5) break;
                }
                if (added >= 5) break;
            }
        }

        // 3. Language + vocabulary: page text feeds next-token prediction;
        //    the focus words count as known now.
        foreach (var page in pages.Take(2))
            ObserveLanguage(page.Text.Length > 2000 ? page.Text[..2000] : page.Text);
        if (!string.IsNullOrWhiteSpace(focus) && Lexicon is { } lex)
            foreach (var word in Emotions.MoodEngine.Tokenize(focus))
                if (word.Length > 2)
                    lex.MarkSpoken(word);

        Stream?.Add("web", $"explored {Truncate(pages[0].Url, 60)} ({pages.Count} page(s)) and learned from what it read");
    }

    /// <summary>Splits text into readable chunks (memory-sized paragraphs).</summary>
    private static IEnumerable<string> Chunk(string text, int size)
    {
        for (int i = 0; i < text.Length; i += size)
            yield return text.Substring(i, Math.Min(size, text.Length - i));
    }

    /// <summary>
    /// Conversational understanding: tracks the talk's topic from cycle to
    /// cycle and remembers each shift (source "conversation"). One note per
    /// shift, importance modest — recall uses it to know how the talk moved,
    /// not as a fact about the world.
    /// </summary>
    private string? _lastConversationTopic;

    private void TrackConversationTopic(Stimulus stimulus)
    {
        if (!Config.Conversational.Understand) return;
        if (stimulus.Kind is StimulusKind.Image or StimulusKind.Audio
            or StimulusKind.Video or StimulusKind.Feedback) return;
        var text = stimulus.Content;
        if (string.IsNullOrWhiteSpace(text)) return;

        var topic = Cognify.Thinking.ResponseComposer.TopicOf(text);
        if (topic.Length == 0 || topic == "that") return;
        if (_lastConversationTopic is { } prev &&
            !prev.Equals(topic, StringComparison.OrdinalIgnoreCase))
        {
            Memory?.Remember($"The conversation moved from {prev} to {topic}.",
                MemoryKind.LongTerm, importance: 0.5, source: "conversation");
            Stream?.Add("conversation", $"the talk shifted: {prev} → {topic}");
        }
        _lastConversationTopic = topic;
    }

    private void LearnFromWeb(string query, Cognify.Tools.ToolResult result, string? focus = null)
    {
        var results = result.Data.TryGetValue("results", out var raw) &&
                      raw is IReadOnlyList<Cognify.Tools.WebSearchResult> list
            ? list
            : null;

        // The page the search READ INTO (exploration) is the best material:
        // it is the actual article, not the teaser snippet.
        var exploration = result.Data.TryGetValue("exploration", out var expRaw) &&
                          expRaw is Cognify.Tools.WebExploration exp &&
                          exp.Pages.Count > 0
            ? exp
            : null;

        // The focus suggestion steers what she takes from the results: hits
        // matching the focus words are learned and reported first.
        if (results is not null && !string.IsNullOrWhiteSpace(focus))
            results = Cognify.Tools.WebSearchTool.RankByFocus(results, focus);

        // 1. Recallable memories — she "remembers" what she read online.
        if (results is not null)
        {
            foreach (var r in results.Take(3))
                Memory?.Remember(
                    $"Web: {r.Title}. {r.Snippet} (source: {r.Url})",
                    MemoryKind.LongTerm, importance: 0.6, source: "web");
        }
        else
        {
            Memory?.Remember($"Web search on '{Truncate(query, 60)}': {Truncate(result.Output, 140)}",
                MemoryKind.LongTerm, importance: 0.55, source: "web");
        }

        // 1b. The page itself is remembered more fully than any snippet —
        //     "Web page:" entries are what she actually read.
        if (exploration is not null)
        {
            int stored = 0;
            foreach (var chunk in Chunk(exploration.Pages[0].Text, 400).Take(2))
            {
                Memory?.Remember(
                    $"Web page: {exploration.Pages[0].Title}. {chunk} (source: {exploration.Pages[0].Url})",
                    MemoryKind.LongTerm, importance: 0.7, source: "web");
                if (++stored >= 2) break;
            }
        }

        // 2. Knowledge: clean factual sentences in the snippets become facts.
        if (results is not null && Reasoning is { } reasoning)
        {
            int added = 0;
            foreach (var r in results)
            {
                if (added >= 3) break;
                foreach (var fact in FactParser.Parse($"{r.Title}. {r.Snippet}"))
                {
                    var sourced = new Fact(fact.Subject, fact.Predicate, fact.Object,
                        Math.Min(fact.Confidence, 0.7), "web");
                    if (reasoning.Knowledge.Add(sourced))
                        added++;
                    if (added >= 3) break;
                }
            }
        }

        // 2b. Facts from the page she read into — the article beats the
        //     snippet as fact material, so they get a bigger budget.
        if (exploration is not null && Reasoning is { } webReasoning)
        {
            int added = 0;
            foreach (var fact in FactParser.Parse(exploration.Pages[0].Text))
            {
                var sourced = new Fact(fact.Subject, fact.Predicate, fact.Object,
                    Math.Min(fact.Confidence, 0.6), "web");
                if (webReasoning.Knowledge.Add(sourced))
                    added++;
                if (added >= 5) break;
            }
        }

        // 3. Language + vocabulary: the text feeds next-token prediction, and
        //    the query's (and focus suggestion's) words count as known now —
        //    she looked them up instead of asking what they mean.
        ObserveLanguage(exploration is not null
            ? exploration.Pages[0].Text.Length > 2000
                ? exploration.Pages[0].Text[..2000]
                : exploration.Pages[0].Text
            : result.Output);
        if (Lexicon is { } lex)
        {
            foreach (var word in Emotions.MoodEngine.Tokenize(query))
                if (word.Length > 2)
                    lex.MarkSpoken(word);
            if (!string.IsNullOrWhiteSpace(focus))
                foreach (var word in Emotions.MoodEngine.Tokenize(focus))
                    if (word.Length > 2)
                        lex.MarkSpoken(word);
        }

        Stream?.Add("web", exploration is not null
            ? $"searched the web for: {Truncate(query, 60)}, read into \"{Truncate(exploration.Pages[0].Title, 60)}\" and learned from what it read"
            : $"searched the web for: {Truncate(query, 60)} and learned from the results");
    }

    // ------------------------------------------------------------------
    // Seeing images, hearing audio, making media — the file-level APIs.
    // ------------------------------------------------------------------

    /// <summary>
    /// Trains the mind on a TEXT IMAGE: the built-in OCR reads the words out
    /// of a PNG/BMP/GIF/PPM image, and every readable line is trained exactly
    /// like a taught sentence — facts land in her knowledge base, clean
    /// sentences become sayings, and the vocabulary/lm pipelines see the
    /// words. Works best on clean, machine-rendered text (screenshots,
    /// rendered cards); handwriting comes back with low confidence.
    /// </summary>
    public Cognify.Imaging.ImageTrainingReport TrainImage(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Image file not found: {path}", path);
        var image = Cognify.Imaging.ImageIO.Load(path);
        var ocr = Cognify.Imaging.OcrEngine.Shared.Recognize(image);
        var report = Train(ocr.Text);
        Stream?.Add("vision", $"read an image: {Truncate(path, 50)} — {ocr.Describe()}");
        EmotionalState?.Feel(EmotionType.Joy, ocr.IsEmpty ? 0.0 : 0.1);
        return new Cognify.Imaging.ImageTrainingReport(path, image.Width, image.Height,
            ocr.Text, ocr.MeanConfidence, ocr.GlyphCount,
            report.Lines, report.FactsLearned, report.SayingsAdded);
    }

    /// <summary>Looks at an image and reports the text found in it, without training.</summary>
    public string LookAtImage(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Image file not found: {path}", path);
        var image = Cognify.Imaging.ImageIO.Load(path);
        var ocr = Cognify.Imaging.OcrEngine.Shared.Recognize(image);
        return ocr.IsEmpty
            ? $"I see a {image.Width}x{image.Height} image, but there is no text in it that I can read."
            : $"I see a {image.Width}x{image.Height} image and I read: \"{ocr.Text.Replace("\n", " / ")}\" ({ocr.Describe()}).";
    }

    /// <summary>
    /// Watches a video or animated GIF file (the uncompressed AVI the mind
    /// renders, or any GIF) and reports what it contains: size, frame rate,
    /// length, brightness, dominant colors and how much moves. The summary
    /// is remembered as something she has seen.
    /// </summary>
    public string LookAtVideo(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Video file not found: {path}", path);
        var bytes = File.ReadAllBytes(path);
        IReadOnlyList<Cognify.Imaging.PixelBuffer> frames;
        double fps;
        if (Cognify.Generation.AviReader.LooksLikeAvi(bytes))
        {
            var video = Cognify.Generation.AviReader.Decode(bytes);
            frames = video.Frames;
            fps = video.FramesPerSecond;
        }
        else if (Cognify.Imaging.GifCodec.LooksLikeGif(bytes))
        {
            var gif = Cognify.Imaging.GifCodec.DecodeFrames(bytes);
            frames = gif.Select(g => g.Pixels).ToList();
            // A delay of 0 means "unspecified"; browsers then use ~10 fps.
            double meanDelay = gif.Average(g => g.DelayCentiseconds == 0 ? 10 : g.DelayCentiseconds);
            fps = 100.0 / meanDelay;
        }
        else
        {
            throw new InvalidDataException(
                $"'{Path.GetFileName(path)}' is not a video I can read; uncompressed AVI and GIF are supported.");
        }

        var stats = Cognify.Generation.VideoStats.Measure(frames, fps);
        string summary = stats.Describe();
        string report = $"I watched {Path.GetFileName(path)}: {summary}.";
        Stream?.Add("vision", $"watched {Truncate(path, 50)}: {summary}");
        Memory?.Remember($"[watched] {Path.GetFileName(path)} — {summary}", MemoryKind.Episodic,
            importance: 0.4, source: "vision");
        EmotionalState?.Feel(stats.MeanBrightness > 0.55 ? EmotionType.Joy : EmotionType.Trust,
            stats.IsStatic ? 0.02 : 0.05);
        return report;
    }

    /// <summary>
    /// Transcribes an audio file. Honest scope: she can transcribe speech
    /// she herself synthesized (her phrasebook), because her tiny on-device
    /// engine matches syllable fingerprints rather than running a giant
    /// speech model. Unmatched clips get a syllable count and a teach-me hint.
    /// </summary>
    public Cognify.Generation.TranscriptionResult TranscribeAudio(string path)
    {
        var backend = RequireRenderingBackend("transcribe audio");
        var clip = Cognify.Generation.WavCodec.Decode(File.ReadAllBytes(path));
        var result = backend.Transcribe(clip);
        Stream?.Add("audio", $"listened to {Truncate(path, 50)}: {result.Message}");
        return result;
    }

    /// <summary>
    /// Clones a voice from a recording: pitch, expressiveness, brightness
    /// and pace are measured from the sample and become her speaking voice.
    /// </summary>
    public Cognify.Generation.VoiceProfile CloneVoice(string path)
    {
        var backend = RequireRenderingBackend("clone a voice");
        var clip = Cognify.Generation.WavCodec.Decode(File.ReadAllBytes(path));
        var profile = backend.CloneVoiceFrom(clip);
        Memory?.Remember($"I cloned a voice from {Path.GetFileName(path)}: {profile.Describe()}",
            MemoryKind.LongTerm, importance: 0.6, source: "voice");
        Stream?.Add("audio", $"cloned a voice: {profile.Describe()}");
        EmotionalState?.Feel(EmotionType.Joy, 0.12);
        return profile;
    }

    /// <summary>Shows the voice profile currently used for speech.</summary>
    public string DescribeVoice() =>
        (MediaGeneration?.Backend as Cognify.Generation.RenderingMediaBackend)?.Voice.Describe()
        ?? "My voice profile is the built-in default (media generation disabled).";

    /// <summary>Converts an audio file to a new sample rate; returns a report.</summary>
    public string ConvertAudio(string path, int targetRateHz)
    {
        var backend = RequireRenderingBackend("convert audio");
        var clip = Cognify.Generation.WavCodec.Decode(File.ReadAllBytes(path));
        var converted = Cognify.Generation.Dsp.Resample(clip, targetRateHz);
        var bytes = Cognify.Generation.WavCodec.Encode(converted.Samples, converted.SampleRate);
        var saved = backend.Store.Save("converted", ".wav", bytes);
        return $"Converted {Path.GetFileName(path)} ({clip.SampleRate} Hz, {clip.Duration:0.0}s) " +
               $"to {converted.SampleRate} Hz — saved as {saved}.";
    }

    /// <summary>Splits an audio file into low / mid / high stems; returns a report.</summary>
    public string SeparateAudio(string path)
    {
        var backend = RequireRenderingBackend("separate audio");
        var clip = Cognify.Generation.WavCodec.Decode(File.ReadAllBytes(path));
        var stems = Cognify.Generation.Dsp.Separate(clip);
        var lines = new List<string> { $"Separated {Path.GetFileName(path)} into {stems.Count} stems:" };
        foreach (var stem in stems)
        {
            var bytes = Cognify.Generation.WavCodec.Encode(stem.Clip.Samples, stem.Clip.SampleRate);
            var saved = backend.Store.Save($"stem-{stem.Name}", ".wav", bytes);
            lines.Add($"  {stem.Name}: {stem.Clip.Duration:0.0}s at {stem.Clip.SampleRate} Hz — {saved}");
        }
        lines.Add("(a band split, not a neural separator — bass, body and sparkle, honestly labeled)");
        return string.Join("\n", lines);
    }

    /// <summary>
    /// Edits an audio file. Supported ops: <c>trim start end</c>,
    /// <c>gain factor</c>, <c>fade inSeconds outSeconds</c>, <c>normalize</c>,
    /// <c>reverse</c>, <c>concat otherFile</c>. Returns a report with the
    /// saved output path.
    /// </summary>
    public string EditAudio(string path, string operation, string arguments)
    {
        var backend = RequireRenderingBackend("edit audio");
        var clip = Cognify.Generation.WavCodec.Decode(File.ReadAllBytes(path));
        var parts = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Cognify.Generation.AudioClip edited = operation.ToLowerInvariant() switch
        {
            "trim" => Cognify.Generation.Dsp.Trim(clip,
                double.Parse(parts.ElementAtOrDefault(0) ?? "0", System.Globalization.CultureInfo.InvariantCulture),
                parts.Length > 1 ? double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) : -1),
            "gain" => Cognify.Generation.Dsp.Gain(clip,
                double.Parse(parts.ElementAtOrDefault(0) ?? "1", System.Globalization.CultureInfo.InvariantCulture)),
            "fade" => Cognify.Generation.Dsp.Fade(clip,
                double.Parse(parts.ElementAtOrDefault(0) ?? "0.05", System.Globalization.CultureInfo.InvariantCulture),
                parts.Length > 1 ? double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) : 0.05),
            "normalize" => Cognify.Generation.Dsp.Normalize(clip),
            "reverse" => Cognify.Generation.Dsp.Reverse(clip),
            "concat" => Cognify.Generation.Dsp.Concat(clip,
                Cognify.Generation.WavCodec.Decode(File.ReadAllBytes(
                    parts.ElementAtOrDefault(0) ?? throw new ArgumentException("concat needs a second file")))),
            _ => throw new ArgumentException(
                $"Unknown audio edit '{operation}'. Try: trim, gain, fade, normalize, reverse, concat."),
        };
        var bytes = Cognify.Generation.WavCodec.Encode(edited.Samples, edited.SampleRate);
        var saved = backend.Store.Save($"edited-{operation.ToLowerInvariant()}", ".wav", bytes);
        return $"Edited {Path.GetFileName(path)} with '{operation}': {edited.Duration:0.0}s at " +
               $"{edited.SampleRate} Hz — saved as {saved}.";
    }

    /// <summary>Lists the media files she has created (newest first).</summary>
    public IReadOnlyList<string> ListMedia()
    {
        if (MediaGeneration?.Backend is Cognify.Generation.RenderingMediaBackend rendering)
            return rendering.Store.ListFiles();
        return MediaGeneration?.Gallery.Select(a => a.Describe()).ToList()
               ?? [];
    }

    private Cognify.Generation.RenderingMediaBackend RequireRenderingBackend(string action)
    {
        if (MediaGeneration?.Backend is Cognify.Generation.RenderingMediaBackend rendering)
            return rendering;
        if (!Config.LenientMode)
            throw new MindConfigurationException(
                $"To {action} I need the built-in rendering media backend (WithMediaGeneration).");
        throw new MindConfigurationException($"Cannot {action} without the rendering media backend.");
    }

    /// <summary>
    /// Runs one conscious self-improvement pass: reviews the feedback ledger,
    /// retires sayings that consistently drew disapproval, and returns an
    /// explainable report. Throws <see cref="MindConfigurationException"/>
    /// when learning is disabled and the mind is not lenient; in lenient mode
    /// an empty report is returned.
    /// </summary>
    public Cognify.Learning.SelfImprovementReport SelfImprove()
    {
        var improvement = SelfImprovement;
        if (improvement is null)
        {
            if (!Config.LenientMode)
                throw new MindConfigurationException("Self-learning is not enabled; enable it with WithSelfLearning().");
            return new Cognify.Learning.SelfImprovementReport
            {
                Summary = "Self-improvement is not enabled (learning module missing).",
            };
        }
        return improvement.SelfImprove();
    }

    /// <summary>
    /// Feeds a piece of text to BOTH language models — the n-gram counts it
    /// immediately, the transformer buffers it for its next (lazy) training
    /// pass, which runs automatically once enough new language accumulates.
    /// </summary>
    private void ObserveLanguage(string text)
    {
        LanguageModel.Observe(text);
        NeuralLanguageModel.Observe(text);
        _ = NeuralLanguageModel.AutoTrain(); // no-op until ShouldAutoTrain
    }

    /// <summary>
    /// Observes one structured dialogue turn — the chat shape the exported
    /// chat template and llama.cpp actually produce: user turn, optional
    /// <c>effort &lt;level&gt;</c> line, <c>assistant thought</c> cue with
    /// the think markers around <paramref name="thought"/>, then the answer.
    /// The neural model keeps the turn CONTIGUOUS (one training block, see
    /// <see cref="Cognify.Learning.Deep.TransformerLM.ObserveDialogue"/>) so
    /// windows can cover the full arc and generation learns to close the
    /// thought before speaking; the n-gram model sees the same turn as flat
    /// lines. Pass a null <paramref name="thought"/> to train the
    /// direct-answer arc (<c>enable_thinking=false</c>). Word-tokenizer
    /// minds only. This is how a mind prepared for GGUF export should
    /// absorb its chat corpus — see <see cref="EffortTrainingLines.GenerateArcs"/>
    /// for ready-made effort-laddered arcs.
    /// </summary>
    public void ObserveDialogue(string user, string? thought, string answer,
        string? effort = null)
    {
        LanguageModel.Observe($"user {user}");
        if (!string.IsNullOrWhiteSpace(effort)) LanguageModel.Observe($"effort {effort}");
        if (string.IsNullOrWhiteSpace(thought)) LanguageModel.Observe($"assistant {answer}");
        else
        {
            LanguageModel.Observe($"assistant thought {thought}");
            LanguageModel.Observe($"assistant {answer}");
        }
        // Every structured dialogue turn is also a retrieval exemplar: the
        // reply the mind was trained to give to this exact kind of user turn.
        Dialogues.Add(user, answer, thought is null ? "dialogue" : "dialogue");
        NeuralLanguageModel.ObserveDialogue(user, thought, answer, effort);
        _ = NeuralLanguageModel.AutoTrain(); // no-op until ShouldAutoTrain
    }

    /// <summary>
    /// Next-token prediction: what would the mind say AFTER these words?
    /// Returns the top candidate tokens with normalized probabilities, best
    /// first. A HYBRID: the n-gram model contributes exact local statistics,
    /// the transformer contributes generalization to unseen contexts (and
    /// when she has not trained her transformer yet, the n-gram answers alone).
    /// </summary>
    public IReadOnlyList<Cognify.Learning.TokenPrediction> PredictNext(string context, int count = 5) =>
        Cognify.Learning.HybridNextToken.PredictNext(LanguageModel, NeuralLanguageModel, context, count);

    /// <summary>
    /// Fluency estimate for a candidate wording — how much it reads like the
    /// language the mind has absorbed, blending both language models. 0 means
    /// "no opinion"; closer to 0 from below reads more natural. Used by the
    /// thinking module to break close ties toward natural wordings.
    /// </summary>
    public double ScoreFluency(string text) =>
        Cognify.Learning.HybridNextToken.Fluency(LanguageModel, NeuralLanguageModel, text);

    /// <summary>
    /// Lets the mind witness a line of text without being asked anything —
    /// identical to the Python twin's <c>observe()</c>. The stimulus runs the
    /// full cognitive cycle (memory, emotions, learning, language
    /// observation), but is phrased as a plain statement, so nothing treats
    /// it as a question to answer.
    /// </summary>
    public MindResponse Observe(string text) => Process(new Stimulus(text, StimulusKind.Text, 0.5));

    /// <summary>
    /// A bird's-eye snapshot of the mind as plain data — the same shape as
    /// the Python twin's <c>stats()</c>: identity, counters, capability names
    /// and the per-module state dictionaries. Intended for dashboards,
    /// logging and debugging; nothing here mutates the mind.
    /// </summary>
    public IReadOnlyDictionary<string, object?> Stats()
    {
        var stats = new Dictionary<string, object?>
        {
            ["name"] = Name,
            ["cycles"] = CycleCount,
            ["facts"] = Reasoning?.Knowledge.FactCount ?? 0,
            ["memories"] = Memory is null
                ? 0
                : Memory.Counts.ShortTerm + Memory.Counts.LongTerm + Memory.Counts.Episodic,
            ["goals_open"] = GoalSystem?.AllGoals().Count(g => g.Status == Cognify.Goals.GoalStatus.Active) ?? 0,
            ["capabilities"] = Modules.Select(m => m.Name).ToList(),
            ["personality"] = Personality is null
                ? new Dictionary<string, double>()
                : new Dictionary<string, double>
                {
                    ["openness"] = Personality.Openness,
                    ["conscientiousness"] = Personality.Conscientiousness,
                    ["extraversion"] = Personality.Extraversion,
                    ["agreeableness"] = Personality.Agreeableness,
                    ["neuroticism"] = Personality.Neuroticism,
                },
            ["emotions"] = EmotionalState is null
                ? new Dictionary<string, double>()
                : EmotionalState.Intensities.ToDictionary(
                    kv => SnakeCase(kv.Key.ToString()), kv => Math.Round(kv.Value, 4)),
            ["thinking"] = new Dictionary<string, object?>
            {
                ["enabled"] = Thinking is not null,
                ["level"] = SnakeCase((Config.Thinking?.Level ?? ThinkingLevel.Medium).ToString()),
                ["ceiling"] = SnakeCase((Config.Thinking?.Ceiling ?? ThinkingCeiling.Only5).ToString()),
                ["tone"] = Config.Thinking?.Tone ?? "balanced",
                ["thought_budget"] = Config.Thinking?.ThoughtBudget ?? 0,
                ["level_budgets"] = new Dictionary<string, int>
                {
                    ["low"] = ThinkingTokensFor(ThinkingLevel.Low),
                    ["medium"] = ThinkingTokensFor(ThinkingLevel.Medium),
                    ["high"] = ThinkingTokensFor(ThinkingLevel.High),
                    ["very_high"] = ThinkingTokensFor(ThinkingLevel.VeryHigh),
                    ["max"] = ThinkingTokensFor(ThinkingLevel.Max),
                },
                ["automatic"] = Config.Thinking?.Automatic ?? false,
            },
            ["expression"] = new Dictionary<string, object?>
            {
                ["show_feeling_reads"] = Config.Expression?.ShowFeelingReads ?? false,
                ["ask_follow_up_questions"] = Config.Expression?.AskFollowUpQuestions ?? true,
                ["show_response_meta"] = Config.Expression?.ShowResponseMeta ?? false,
                ["show_thinking"] = Config.Expression?.ShowThinking ?? false,
            },
        };
        if (Learning is not null)
        {
            var s = Learning.Stats;
            stats["learning"] = new Dictionary<string, object?>
            {
                ["total_experiences"] = s.TotalExperiences,
                ["training_steps"] = s.TrainingSteps,
                ["average_reward"] = Math.Round(s.AverageReward, 5),
                ["last_loss"] = Math.Round(s.LastLoss, 5),
                ["exploration_rate"] = Math.Round(s.ExplorationRate, 5),
                ["neural_weight"] = Math.Round(Learning.NeuralWeight, 3),
                ["replay_size"] = Learning.Experiences.Count,
                ["vocabulary"] = Lexicon?.Size ?? 0,
            };
        }
        return stats;
    }

    /// <summary>PascalCase → snake_case ("HighSpirits" → "high_spirits").</summary>
    private static string SnakeCase(string name)
    {
        var builder = new System.Text.StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (char.IsUpper(c) && i > 0) builder.Append('_');
            builder.Append(char.ToLowerInvariant(c));
        }
        return builder.ToString();
    }

    /// <summary>
    /// Explicitly trains the mind's neural (transformer) language model on
    /// everything she has observed so far. The model also trains itself
    /// lazily during conversation; this is the deep pass — more epochs, full
    /// report. Never throws: with too little language it reports zero epochs.
    /// </summary>
    public Cognify.Learning.TransformerTrainingReport TrainDeepModel(int epochs = 12) =>
        NeuralLanguageModel.Train(epochs);

    /// <summary>
    /// Deep-trains with full loop control: a per-run learning rate with
    /// per-epoch decay, early stopping when the loss stalls, a progress
    /// callback per epoch, and per-epoch losses in the report. Never throws:
    /// with too little language it reports zero epochs.
    /// </summary>
    public Cognify.Learning.TransformerTrainingReport TrainDeepModel(Cognify.Learning.TransformerTrainOptions options)
    {
        // The mind's synonym table feeds the augmentation automatically when
        // the caller did not bring their own — a corpus that taught
        // #synonym pairs gets synonym-replacement variants for free.
        if (options.Synonyms is null && _synonyms.Count > 0)
        {
            options = new Cognify.Learning.TransformerTrainOptions
            {
                Epochs = options.Epochs,
                LearningRate = options.LearningRate,
                Decay = options.Decay,
                WarmupEpochs = options.WarmupEpochs,
                CosineMinFraction = options.CosineMinFraction,
                MinDelta = options.MinDelta,
                Patience = options.Patience,
                ValidationLines = options.ValidationLines,
                ValidationFraction = options.ValidationFraction,
                WindowLengthBias = options.WindowLengthBias,
                RestoreBest = options.RestoreBest,
                BoundaryWindowCopies = options.BoundaryWindowCopies,
                ThinkCloseCopies = options.ThinkCloseCopies,
                AnswerCloseCopies = options.AnswerCloseCopies,
                AugmentationCopies = options.AugmentationCopies,
                Synonyms = _synonyms,
                LabelSmoothing = options.LabelSmoothing,
                Progress = options.Progress,
            };
        }
        return NeuralLanguageModel.Train(options);
    }

    /// <summary>
    /// Detects the language of a text. Throws when the multilingual module is
    /// not enabled and the mind is not lenient; in lenient mode null is returned.
    /// </summary>
    /// <summary>
    /// Cosine similarity (0..1) between two texts using the mind's embedding
    /// model. Throws when embeddings are disabled and the mind is not lenient;
    /// in lenient mode 0 is returned.
    /// </summary>
    /// <summary>
    /// Advances background dynamics one tick: emotions decay, mood drifts,
    /// memories weaken, drives grow, goals may be spawned.
    /// Call periodically (e.g. once per second, or once per conversation turn).
    /// </summary>
    public void Tick()
    {
        lock (_gate)
        {
            foreach (var module in _modules) module.Tick();
        }
    }

    private ResponseDraft ComposeFallback(CognitiveContext ctx)
    {
        // Minimal composer used when the thinking module is disabled.
        // Memory content is the user's own words, so it is referenced
        // obliquely (never quoted back verbatim). The conversational rate
        // still applies — a talkative mind is talkative with or without the
        // full thinking machinery. Trained dialogue exemplars lead here too:
        // a corpus-trained mind answers "hello" with its trained reply even
        // on the minimal path.
        if (Dialogues.Count > 0)
        {
            // FEATURE 21: fold one-character typos to known words first.
            var hit = Dialogues.BestMatch(
                Cognify.Learning.InputRepair.FoldTypos(Cognify.Learning.InputRepair.ExpandAbbreviations(ctx.EffectiveContent), RepairVocab()));
            if (hit is { } match)
                return new ResponseDraft(match.Reply, 0.75, -1, "dialogue");
        }
        var topic = ResponseComposer.TopicOf(ctx.Stimulus.Content);
        string body;
        if (ctx.Recalled.Count > 0)
        {
            var memoryTopic = ResponseComposer.TopicOf(ctx.Recalled[0].Content);
            body = $"That connects with what you told me earlier about {memoryTopic}.";
        }
        else
        {
            body = $"I registered '{Truncate(ctx.Stimulus.Content, 60)}'.";
        }
        body = ResponseComposer.ExtendConversationally(ctx, body, topic);
        return new ResponseDraft(body, ctx.Recalled.Count > 0 ? 0.4 : 0.3, -1, "fallback");
    }

    /// <summary>Shared text truncation helper (public since round 33: the
    /// addon modules call it cross-assembly).</summary>
    public static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + "...";

    // ------------------------------------------------------------------
    // Persistence
    // ------------------------------------------------------------------

    /// <summary>
    /// Saves the mind's full state (config, emotions, memories, knowledge,
    /// goals, personality, learned network) to the configured SQLite store,
    /// or to the given path.
    /// </summary>
    public async Task SaveAsync(string? path = null, CancellationToken ct = default)
    {
        var store = path is null
            ? Store ?? throw new PersistenceException(
                "No persistence configured. Call WithPersistence(path) on the builder or pass a path.")
            : new SqliteMindStore(path);
        await store.SaveAsync(MindSnapshot.Capture(this), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Restores mind state from a SQLite file into this mind (must have been
    /// built with the same set of core modules, e.g. via MindBuilder.Restore).
    /// </summary>
    public async Task LoadFromAsync(string path, CancellationToken ct = default)
    {
        var store = new SqliteMindStore(path);
        var snap = await store.LoadAsync(ct).ConfigureAwait(false);
        snap.ApplyTo(this);
    }

    /// <summary>Releases the SQLite store if one is attached.</summary>
    public void Dispose()
    {
        Store?.Dispose();
    }
}
