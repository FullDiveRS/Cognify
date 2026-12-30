// MindModifier — modify an existing, already-built Mind.
//
// MindBuilder creates minds; MindModifier changes them afterwards: add or
// remove modules, retune personality traits, inject or forget knowledge,
// retune the transformer, or run any pluggable IModifierModule. Every
// change is reported honestly; nothing is silently dropped.
// See docs/guides/12-mind-modifier.md.
using System.Text.RegularExpressions;
using Cognify.Learning;
using Cognify.Personality;

namespace Cognify.Core;

/// <summary>A pluggable, named modification of a Mind. Implement this to
/// teach MindModifier new tricks: Describe() explains the change (shown in
/// the plan), Apply() performs it and returns a one-line report of what
/// actually changed.</summary>
public interface IModifierModule
{
    /// <summary>Unique modifier name.</summary>
    string Name { get; }

    /// <summary>Human-readable description of the planned change.</summary>
    string Describe();

    /// <summary>Apply the change to the mind and return a report line.</summary>
    string Apply(Mind mind);
}

// ---------------------------------------------------------------------------
// Built-in modifier modules
// ---------------------------------------------------------------------------

/// <summary>Attaches a new cognitive module to an existing mind.</summary>
public sealed class AddModuleMod : IModifierModule
{
    private readonly ICognitiveModule _module;
    public AddModuleMod(ICognitiveModule module) => _module = module;

    public string Name => "add_module";
    public string Describe() => $"attach module '{_module.Name}'";

    public string Apply(Mind mind)
    {
        if (mind.Modules.Any(m => m.GetType() == _module.GetType()))
            return $"skipped: module of type {_module.GetType().Name} already present";
        return mind.AttachModule(_module)
            ? $"attached module '{_module.Name}'"
            : $"skipped: a module named '{_module.Name}' is already attached";
    }
}

/// <summary>Detaches a module from an existing mind by module name.</summary>
public sealed class RemoveModuleMod : IModifierModule
{
    private readonly string _moduleName;
    public RemoveModuleMod(string moduleName) => _moduleName = moduleName;

    public string Name => "remove_module";
    public string Describe() => $"detach module '{_moduleName}'";

    public string Apply(Mind mind) =>
        mind.DetachModule(_moduleName)
            ? $"detached module '{_moduleName}'"
            : $"skipped: no module named '{_moduleName}'";
}

/// <summary>Sets one big-five personality trait (clamped to [0, 1]).</summary>
public sealed class TraitMod : IModifierModule
{
    private static readonly string[] Traits =
    {
        "Openness", "Conscientiousness", "Extraversion", "Agreeableness", "Neuroticism",
    };

    private readonly string _trait;
    private readonly double _value;

    public TraitMod(string trait, double value)
    {
        _trait = trait;
        _value = value;
    }

    public string Name => "set_trait";
    public string Describe() => $"set personality trait {_trait}={_value}";

    public string Apply(Mind mind)
    {
        var traits = mind.Personality;
        if (traits is null)
            return "skipped: mind has no personality module";
        var prop = typeof(BigFiveTraits).GetProperty(_trait,
            System.Reflection.BindingFlags.IgnoreCase | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        if (prop is null)
            return $"skipped: unknown trait '{_trait}' (big five only: {string.Join(", ", Traits)})";
        var old = Convert.ToDouble(prop.GetValue(traits)!);
        var value = Math.Clamp(_value, 0.0, 1.0);
        prop.SetValue(traits, value);
        return $"trait {_trait}: {old:0.00} -> {value:0.00}";
    }
}

/// <summary>Teaches lines of facts/sayings through the standard Teach path.</summary>
public sealed class KnowledgeTeachMod : IModifierModule
{
    private readonly string[] _lines;
    public KnowledgeTeachMod(IEnumerable<string> lines) => _lines = lines.ToArray();

    public string Name => "teach";
    public string Describe() => $"teach {_lines.Length} line(s) of facts/sayings";

    public string Apply(Mind mind)
    {
        int facts = 0;
        foreach (var line in _lines) facts += mind.Teach(line);
        return $"taught {_lines.Length} line(s); {facts} fact(s) landed";
    }
}

/// <summary>Removes knowledge-base facts whose subject/predicate/object
/// match a regex. Memory records stay.</summary>
public sealed class ForgettingMod : IModifierModule
{
    private readonly Regex _pattern;
    public ForgettingMod(string pattern) => _pattern = new Regex(pattern, RegexOptions.IgnoreCase);

    public string Name => "forget";
    public string Describe() => $"forget facts matching /{_pattern}/";

    public string Apply(Mind mind)
    {
        var kb = mind.Knowledge;
        if (kb is null)
            return "skipped: mind has no knowledge base";
        int removed = 0;
        foreach (var fact in kb.AllFacts())
        {
            var text = $"{fact.Subject} {fact.Predicate} {fact.Object}";
            if (_pattern.IsMatch(text))
                removed += kb.Remove(fact.Subject, fact.Predicate, fact.Object);
        }
        return removed == 0
            ? $"nothing matched /{_pattern}/"
            : $"forgot {removed} fact(s) matching /{_pattern}/";
    }
}

/// <summary>Retunes transformer hyper-parameters on a built mind. Training
/// knobs apply on the NEXT deep pass; architecture fields are allowed but
/// the report says a retrain is needed for them to take full effect.</summary>
public sealed class TransformerTuneMod : IModifierModule
{
    private static readonly string[] ArchFields =
    {
        "Dim", "Heads", "Layers", "Loop", "ContextLen", "MaxVocab",
    };

    private static readonly Dictionary<string, string> FieldMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dim"] = "Dim", ["heads"] = "Heads", ["layers"] = "Layers",
        ["loop"] = "Loop", ["context_len"] = "ContextLen", ["contextlen"] = "ContextLen",
        ["max_vocab"] = "MaxVocab", ["maxvocab"] = "MaxVocab",
        ["learning_rate"] = "LearningRate", ["learningrate"] = "LearningRate",
        ["dropout"] = "Dropout", ["batch_size"] = "BatchSize", ["batchsize"] = "BatchSize",
        ["grad_clip"] = "GradClip", ["gradclip"] = "GradClip", ["seed"] = "Seed",
    };

    private readonly Dictionary<string, double> _overrides;
    public TransformerTuneMod(IReadOnlyDictionary<string, double> overrides) => _overrides = new(overrides);

    public string Name => "tune_transformer";
    public string Describe() =>
        $"retune transformer: {string.Join(", ", _overrides.Select(kv => $"{kv.Key}={kv.Value}"))}";

    public string Apply(Mind mind)
    {
        var lm = mind.NeuralLanguageModel;
        if (lm is null)
            return "skipped: mind has no neural language model";
        var done = new List<string>();
        var arch = new List<string>();
        var cfg = lm.Config;
        foreach (var (key, value) in _overrides)
        {
            if (!FieldMap.TryGetValue(key, out var field))
            {
                done.Add($"{key}: unknown config field, skipped");
                continue;
            }
            var prop = typeof(TransformerConfig).GetProperty(field);
            if (prop is null)
            {
                done.Add($"{key}: unknown config field, skipped");
                continue;
            }
            var old = Convert.ToDouble(prop.GetValue(cfg)!);
            var next = Convert.ChangeType(value, prop.PropertyType);
            cfg = cfg with { };   // records are immutable; mutate the copy
            prop.SetValue(cfg, next);
            done.Add($"{field}: {old} -> {value}");
            if (ArchFields.Contains(field)) arch.Add(field);
        }
        lm.SetConfig(cfg);
        var note = arch.Count > 0
            ? $"; NOTE: architecture field(s) {string.Join(", ", arch)} need retrain-from-scratch to take full effect"
            : "";
        return "retuned: " + string.Join("; ", done) + note;
    }
}

/// <summary>Adds a goal to the modified mind.</summary>
public sealed class GoalMod : IModifierModule
{
    private readonly string _text;
    public GoalMod(string text) => _text = text;

    public string Name => "goal";
    public string Describe() => $"add goal '{_text}'";

    public string Apply(Mind mind)
    {
        var goals = mind.GoalSystem;
        if (goals is null)
            return "skipped: mind has no goal manager";
        goals.AddGoal(_text);
        return $"goal added: '{_text}'";
    }
}

// ---------------------------------------------------------------------------
// The modifier facade
// ---------------------------------------------------------------------------

/// <summary>Chainable modifier for an existing Mind.
/// <code>
/// var mm = mind.Modify();                       // or new MindModifier(mind)
/// mm.SetTrait("Openness", 0.9).Teach(new[] { "whales are mammals" });
/// mm.AddModule(new GeometricReasoningModule());
/// var reports = mm.Apply();                     // list of report lines
/// Console.WriteLine(mm.Describe());             // plan before applying
/// </code></summary>
public sealed class MindModifier
{
    private readonly Mind? _mind;
    private readonly List<IModifierModule> _mods = new();

    // ROUND 35 — the SECOND modify option: an existing .gguf model file.
    // When bound, queued ops become tensor surgery on the file (run
    // alongside, or instead of, the mind's structural edits); the model
    // machinery (ModelModifier/GgufFile) moved back into the Main
    // project this round — it is part of Core, not the addons.
    private string? _modelPath;
    private string? _modelOut;
    private readonly List<Func<Cognify.ModelMod.ModelModifier,
        Cognify.ModelMod.ModelModifier>> _modelOps = new();

    /// <summary>Binds the modifier to a mind (option 1: structural edits).
    /// For an existing .gguf model FILE use <see cref="ForGguf"/> (option 2),
    /// which passes a null mind — the ctor stays single and honest.</summary>
    public MindModifier(Mind? mind) => _mind = mind;

    /// <summary>Option 2: bind the modifier to an EXISTING .gguf model
    /// file — describe() shows the tensor-surgery plan, apply() saves ONE
    /// modified model file, BuildToFile() returns the saved path. No mind
    /// is bound in this mode.</summary>
    public static MindModifier ForGguf(string modelPath, string? outPath = null)
    {
        var mm = new MindModifier(null);
        mm._modelPath = modelPath;
        mm._modelOut = outPath;
        return mm;
    }

    /// <summary>Bind a .gguf model file to a modifier that may also carry
    /// mind edits — both run on apply().</summary>
    public MindModifier BindGguf(string modelPath, string? outPath = null)
    {
        if (_modelPath is not null)
            throw new CognifyException("a model file is already bound to this modifier");
        _modelPath = modelPath;
        _modelOut = outPath;
        return this; // queued mind edits and model ops both survive
    }

    /// <summary>Queues a pluggable modifier module.</summary>
    public MindModifier Use(IModifierModule mod)
    {
        _mods.Add(mod);
        return this;
    }

    /// <summary>The plan, one line per queued modification.</summary>
    public string Describe()
    {
        var lines = new List<string>();
        if (_modelPath is not null)
        {
            var mm = Cognify.ModelMod.ModelModifier.On(_modelPath);
            foreach (var op in _modelOps) op(mm);
            lines.Add($"MindModifier model plan ({_modelPath} -> {_modelOut ?? "(auto name)"}):");
            var plan = mm.Describe().Split('\n').Skip(1);
            if (!plan.Any()) lines.Add("  (inspect only — no tensor ops queued)");
            foreach (var line in plan) lines.Add("  " + line.TrimStart());
        }
        if (_mods.Count == 0 && lines.Count == 0)
            return $"MindModifier('{_mind?.Name}'): no modifications queued";
        if (_mods.Count > 0)
        {
            lines.Add($"MindModifier('{_mind?.Name}') plan ({_mods.Count}):");
            for (int i = 0; i < _mods.Count; i++)
                lines.Add($"  {i + 1}. [{_mods[i].Name}] {_mods[i].Describe()}");
        }
        return string.Join("\n", lines);
    }

    /// <summary>Applies every queued modification in order; a failed
    /// modifier never breaks the mind — it is reported instead.</summary>
    public List<string> Apply()
    {
        var reports = new List<string>();
        if (_modelPath is not null)
        {
            try
            {
                var mm = Cognify.ModelMod.ModelModifier.On(_modelPath);
                foreach (var op in _modelOps) op(mm);
                var run = mm.Run();
                var saved = mm.Commit(_modelOut);
                reports.Add("[model-surgery] " + string.Join(" | ",
                    run.Take(3)) + (run.Count > 3 ? " | …" : "") + " >> " + saved);
            }
            catch (Exception e)
            {
                reports.Add($"[model-surgery] FAILED: {e.GetType().Name}: {e.Message}");
            }
        }
        foreach (var mod in _mods)
        {
            try
            {
                reports.Add($"[{mod.Name}] {mod.Apply(_mind!)}");
            }
            catch (Exception e)
            {
                reports.Add($"[{mod.Name}] FAILED: {e.GetType().Name}: {e.Message}");
            }
        }
        _mods.Clear();
        return reports;
    }

    /// <summary>File-only mode: apply the tensor-surgery plan and return
    /// the saved model path (extracted from the honest commit report).</summary>
    public string BuildToFile()
    {
        var reports = Apply();
        var line = reports.FirstOrDefault(r => r.StartsWith("[model-surgery]"));
        int idx = line?.IndexOf("saved ", StringComparison.Ordinal) ?? -1;
        var tail = idx >= 0 ? line![(idx + 6)..] : "";
        int sp = tail.IndexOf(' ');
        return sp > 0 ? tail[..sp] : tail;
    }

    /// <summary>Applies a single modifier immediately (no queue).</summary>
    public string ApplyOne(IModifierModule mod) => mod.Apply(_mind);

    /// <summary>MindBuilder parity (round 30): apply the whole plan and
    /// return the mind.</summary>
    public Mind Build()
    {
        Apply();
        return _mind ?? throw new InvalidOperationException(
            "file-only modifier: use BuildToFile() for the saved model path");
    }

    // -- option 2 ops sugar (round 35) ------------------------------------
    /// <summary>Queue a raw model op (modifier in, modifier out).</summary>
    public MindModifier WithModelOp(Func<Cognify.ModelMod.ModelModifier,
        Cognify.ModelMod.ModelModifier> op)
    { _modelOps.Add(op); return this; }

    /// <summary>Scale RMSNorm/layernorm weights by a factor (safe band).</summary>
    public MindModifier ScaleNorms(double factor, string pattern = "norm") =>
        WithModelOp(mm => mm.Use(new Cognify.ModelMod.NormBoostModule(factor, new[] { pattern })));

    /// <summary>Symmetric absmax int8 quantization with a sidecar scale.</summary>
    public MindModifier QuantizeInt8(string pattern = ".weight") =>
        WithModelOp(mm => mm.Use(new Cognify.ModelMod.Int8QuantizeModule(new[] { pattern })));

    /// <summary>Cast selected tensors to a smaller dtype (size win).</summary>
    public MindModifier CastTensors(string dtype = "F16", string pattern = ".weight") =>
        WithModelOp(mm => mm.Use(new Cognify.ModelMod.DtypeCastModule(dtype, new[] { pattern })));

    // -- Add(ModuleName): capability injection into an existing .gguf ------
    // ROUND 36 — anything that modifies an existing .gguf model file can
    // Add a module: AddThinking (with the ceiling and stuff), AddReasoning,
    // AddToolCalling, AddMemory, AddEmotions, AddPersonality, AddGoals,
    // AddLearning, AddKnowledge and the generic AddModule(name). Each one
    // writes the exporter's cognify.* metadata dialect onto the bound file
    // (Cognify.ModelMod.CapabilityTagModule), so a serving stack gets the
    // same contract as an exported mind. Honest fail-fast: Add* modifies an
    // existing model FILE — bind one with ForGguf/BindGguf first (mind
    // edits: WithModule/WithCapability-style With* methods).

    /// <summary>The shared Add(ModuleName) plumbing: queue a capability tag
    /// against the BOUND model file.</summary>
    private MindModifier QueueModelTag(string module,
        IEnumerable<KeyValuePair<string, string>>? spec = null)
    {
        if (_modelPath is null)
            throw new CognifyException(
                $"Add({module}) modifies an existing .gguf model file — bind one " +
                "first with MindModifier.ForGguf(path) or .BindGguf(path) " +
                "(mind edits: the With* chainables)");
        return WithModelOp(mm => mm.Use(new Cognify.ModelMod.CapabilityTagModule(module, spec)));
    }

    /// <summary>AddThinking — tag thinking capability onto the bound .gguf
    /// file, with the ceiling and stuff: level, ceiling and the level's
    /// token budget (the exporter's exact cognify.thinking.* keys).</summary>
    public MindModifier AddThinking(ThinkingLevel level = ThinkingLevel.Medium,
        ThinkingCeiling ceiling = ThinkingCeiling.Only5, int? budget = null)
    {
        var spec = new Dictionary<string, string>
        {
            ["level"] = Cognify.Export.LlamaCppGgufExporter.EffortName(level),
            ["ceiling"] = ceiling.ToString().ToLowerInvariant(),
            ["budget"] = (budget ?? ThinkingOptions.DefaultBudget(ceiling.Clamp(level)))
                .ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        return QueueModelTag("thinking", spec);
    }

    /// <summary>AddReasoning — same contract as AddThinking, on the
    /// reasoning ladder (the cognify.reasoning.* keys).</summary>
    public MindModifier AddReasoning(ReasoningLevel level = ReasoningLevel.Medium,
        ReasoningCeiling ceiling = ReasoningCeiling.Only5, int? budget = null)
    {
        var spec = new Dictionary<string, string>
        {
            ["level"] = Cognify.Export.LlamaCppGgufExporter.EffortName(level),
            ["ceiling"] = ceiling.ToString().ToLowerInvariant(),
            ["budget"] = (budget ?? ReasoningOptions.DefaultBudget(ceiling.Clamp(level)))
                .ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        return QueueModelTag("reasoning", spec);
    }

    /// <summary>AddToolCalling — inject the mindbuilder-style tool calling
    /// spec: the file's metadata carries the tool name, the call format and
    /// the operation menu, so a serving stack can offer the model the same
    /// @mindbuilder(...) surface a built mind gets.</summary>
    public MindModifier AddToolCalling()
    {
        var spec = new Dictionary<string, string>
        {
            ["style"] = "mindbuilder",
            ["tool"] = "mindbuilder",
            ["format"] = "@mindbuilder(operation=...)",
            ["operations"] = "trait <name> <value>; teach <fact>; forget <pattern>; " +
                             "goal <text>; gguf scale|quantize|cast ...",
        };
        return QueueModelTag("tool_calling", spec);
    }

    /// <summary>AddMemory — tag the memory capability onto the bound file.</summary>
    public MindModifier AddMemory() => QueueModelTag("memory");

    /// <summary>AddEmotions — tag the emotion capability (optional intensity).</summary>
    public MindModifier AddEmotions(double? intensity = null) =>
        QueueModelTag("emotions",
            intensity is null ? null
                : new Dictionary<string, string> { ["intensity"] = intensity.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) });

    /// <summary>AddPersonality — tag one Big-Five trait onto the bound file.</summary>
    public MindModifier AddPersonality(string trait, double value) =>
        QueueModelTag("personality", new Dictionary<string, string>
        {
            ["trait"] = trait.ToLowerInvariant(),
            ["value"] = value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
        });

    /// <summary>AddGoals — tag goal text(s) onto the bound file.</summary>
    public MindModifier AddGoals(params string[] texts) =>
        QueueModelTag("goals", new Dictionary<string, string> { ["goals"] = string.Join("; ", texts) });

    /// <summary>AddLearning — tag the self-learning capability (optional rate).</summary>
    public MindModifier AddLearning(double? rate = null) =>
        QueueModelTag("learning",
            rate is null ? null
                : new Dictionary<string, string> { ["rate"] = rate.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) });

    /// <summary>AddKnowledge — tag taught fact lines onto the bound file.</summary>
    public MindModifier AddKnowledge(params string[] lines) =>
        QueueModelTag("knowledge", new Dictionary<string, string> { ["lines"] = string.Join("; ", lines) });

    /// <summary>AddModule by NAME — the generic form of the Add* family.
    /// Known: thinking, reasoning, memory, emotions, personality, goals,
    /// learning, knowledge, tool_calling/tools/tool_use. An unknown name is
    /// an honest CognifyException listing what exists.</summary>
    public MindModifier AddModule(string moduleName)
    {
        var key = (moduleName ?? "").Trim().ToLowerInvariant().Replace(" ", "_");
        switch (key)
        {
            case "thinking": return AddThinking();
            case "reasoning": return AddReasoning();
            case "memory": return AddMemory();
            case "emotions": return AddEmotions();
            case "learning": return AddLearning();
            case "tool_calling":
            case "tools":
            case "tool_use": return AddToolCalling();
            case "personality":
                throw new CognifyException("AddModule(\"personality\") needs a trait — use AddPersonality(trait, value)");
            case "goals":
                throw new CognifyException("AddModule(\"goals\") needs texts — use AddGoals(...)");
            case "knowledge":
                throw new CognifyException("AddModule(\"knowledge\") needs lines — use AddKnowledge(...)");
            default:
                throw new CognifyException(
                    $"unknown module '{moduleName}'; known: thinking, reasoning, memory, " +
                    "emotions, personality, goals, learning, knowledge, tool_calling");
        }
    }

    // -- With* chainables (round 30: the builder-style facade) ------------
    public MindModifier WithTrait(string trait, double value) => Use(new TraitMod(trait, value));
    public MindModifier WithKnowledge(IEnumerable<string> lines) => Use(new KnowledgeTeachMod(lines));
    public MindModifier WithForgetting(string pattern) => Use(new ForgettingMod(pattern));
    public MindModifier WithModule(ICognitiveModule module) => Use(new AddModuleMod(module));
    public MindModifier WithoutModule(string moduleName) => Use(new RemoveModuleMod(moduleName));
    public MindModifier WithTransformerTuning(IReadOnlyDictionary<string, double> overrides) =>
        Use(new TransformerTuneMod(overrides));
    public MindModifier WithGoal(string text) => Use(new GoalMod(text));

    /// <summary>AddDepthDistillation (round 36 rename of the round-31
    /// WithDepthDistillation): queues depth distillation on the loop
    /// transformer — the deep stack teaches the shallow stack to match it
    /// in fewer passes.</summary>
    public MindModifier AddDepthDistillation(IReadOnlyList<string> corpus,
        int teacherLoop = 4, int studentLoop = 2, int epochs = 2) =>
        Use(new DepthDistillationMod(corpus, teacherLoop, studentLoop, epochs));

    /// <summary>Legacy alias — the round-36 name for this surface is
    /// <see cref="AddDepthDistillation"/> (the Add* family).</summary>
    public MindModifier WithDepthDistillation(IReadOnlyList<string> corpus,
        int teacherLoop = 4, int studentLoop = 2, int epochs = 2) =>
        AddDepthDistillation(corpus, teacherLoop, studentLoop, epochs);

    /// <summary>Queues a micro-module attachment (round 30 extras bridge).</summary>
    public MindModifier WithExtraModule(MicroModule module) =>
        Use(new ExtraModuleMod(module));

    /// <summary>Queues a micro-module attachment by name, e.g. "coin_flipper".</summary>
    public MindModifier WithExtraModule(string moduleName)
    {
        MicroModule module;
        try { module = AddonFactories.Build(moduleName); }
        catch (ArgumentException) { module = new MissingAddonModule(moduleName); }
        return Use(new ExtraModuleMod(module));
    }

    // -- legacy aliases (kept so older callers/tests stay green) ----------
    public MindModifier AddModule(ICognitiveModule module) => WithModule(module);
    public MindModifier RemoveModule(string moduleName) => WithoutModule(moduleName);
    public MindModifier SetTrait(string trait, double value) => WithTrait(trait, value);
    public MindModifier Teach(IEnumerable<string> lines) => WithKnowledge(lines);
    public MindModifier Forget(string pattern) => WithForgetting(pattern);
    public MindModifier TuneTransformer(IReadOnlyDictionary<string, double> overrides) =>
        WithTransformerTuning(overrides);
    public MindModifier AddGoal(string text) => WithGoal(text);

    public override string ToString() =>
        $"<MindModifier mind='{_mind?.Name ?? "(file mode)"}' queued={_mods.Count} modelOps={_modelOps.Count}>";
}

/// <summary>Queues depth distillation on the mind's loop transformer
/// (round 31): teacher depth D labels the corpus, the weight-tied stack
/// fine-tunes at student depth D', parity reported honestly.</summary>
public sealed class DepthDistillationMod : IModifierModule
{
    private readonly IReadOnlyList<string> _corpus;
    private readonly int _teacherLoop;
    private readonly int _studentLoop;
    private readonly int _epochs;

    public DepthDistillationMod(IReadOnlyList<string> corpus,
        int teacherLoop = 4, int studentLoop = 2, int epochs = 2)
    {
        _corpus = corpus ?? throw new ArgumentNullException(nameof(corpus));
        _teacherLoop = teacherLoop;
        _studentLoop = studentLoop;
        _epochs = epochs;
    }

    public string Name => "distillation";

    public string Describe() =>
        $"depth distillation: teacher loop={_teacherLoop} -> student " +
        $"loop={_studentLoop} ({_epochs} epoch(s), weight-tied stack, parity reported)";

    public string Apply(Mind mind)
    {
        var model = mind.NeuralLanguageModel;
        if (model is null)
            return "distillation: mind has no loop transformer";
        var report = new Cognify.Learning.Deep.DepthDistiller(
            model, _corpus, _teacherLoop, _studentLoop).Distill(_epochs);
        var verdict = report.Improved() ? "improved" : "no gain";
        return $"distillation: loop {report.TeacherLoop}->{report.StudentLoop}, " +
               $"agreement {report.AgreementBefore:0.00}->{report.AgreementAfter:0.00}, " +
               $"prob {report.ProbTeacherBefore:0.00}->{report.ProbTeacherAfter:0.00} " +
               $"({verdict}; model stays at loop {model.Config.Loop})";
    }
}

/// <summary>Queues a micro-module attachment: the modifier's bridge to
/// mind.ExtraModules (round 30).</summary>
public sealed class ExtraModuleMod : IModifierModule
{
    private readonly MicroModule _module;

    public ExtraModuleMod(MicroModule module) =>
        _module = module ?? throw new ArgumentNullException(nameof(module));

    public string Name => $"extra_module:{_module.Name}";
    public string Describe() => _module is MissingAddonModule
        ? _module.Describe()
        : $"attach micro module '{_module.Name}' via mind.ExtraModules";
    public string Apply(Mind mind)
    {
        if (_module is MissingAddonModule)
            return $"{Name}: {_module.Describe()}";
        var extras = mind.ExtraModules;
        if (extras is null)
            return $"{Name}: mind has no ExtraModules registry";
        extras.WithModule(_module);
        return $"{Name}: attached ({_module.Describe()})";
    }
}
