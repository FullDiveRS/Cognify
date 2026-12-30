// Core addon contract (round 32): what every optional module must be.
// Round 32 split the round-30 extras: the CONTRACT stays in core Cognify
// — the MicroModule base, the ExtraModules container every mind carries,
// and a name->factory registry. The concrete micro modules (coin flipper,
// dice roller, oracle, picker, calculator, ...) live in the OPTIONAL
// Cognify.Extension.Addons assembly: reference it once and a module
// initializer registers its factories; core Cognify never references it.
// With no addons loaded every lookup fails with an honest message and
// the builtin toolset assembles to nothing.
using Cognify.Tools;

namespace Cognify.Core;

/// <summary>The five default mind-tools: core owns the NAMES and the
/// wiring; Cognify.Extension.Addons owns the modules implementing them.</summary>
public static class BuiltinAddonNames
{
    public static readonly string[] All =
    {
        "calculator", "clock", "random_number", "text_stats", "unit_convert",
    };
}

/// <summary>One micro feature: Describe first, Attach returns a report.</summary>
public abstract class MicroModule
{
    public abstract string Name { get; }
    public abstract string Describe();
    public virtual IEnumerable<ITool> Tools() => Array.Empty<ITool>();
    public virtual string Attach(Mind mind) => AttachCore(mind);

    protected string AttachCore(Mind mind)
    {
        var added = new List<string>();
        var registry = mind.Tools?.Registry ?? mind.ExtraModules.LocalRegistry;
        foreach (var t in Tools())
        { registry.Register(t); added.Add(t.Name); }
        var extras = mind.ExtraModules;
        if (extras is not null && !extras.Names().Contains(Name))
            extras.AttachRecord(this);
        return $"{Name}: attached ({added.Count} tool(s): {string.Join(", ", added) + (added.Count == 0 ? "none" : "")})";
    }
}

/// <summary>Honest placeholder for an ENABLED capability whose module
/// factory is not registered (addons assembly missing): the mind builds
/// fine and the module reports what is missing, mirroring python.</summary>
public sealed class MissingCapabilityModule : ICognitiveModule
{
    private readonly string _capability;
    public MissingCapabilityModule(string capability) => _capability = capability;
    public string Name => $"{_capability} (addon missing)";
    public int Order => 95;
    public void Attach(Mind mind) { /* nothing to attach — honest shell */ }
    public void Tick() { /* nothing to tick — honest shell */ }
    public void Process(CognitiveContext ctx) { /* nothing to process — honest shell */ }
    public string Describe() =>
        $"capability '{_capability}' is enabled but its module lives in the "
        + "optional Cognify.Extension.Addons assembly, which is not loaded";
}

/// <summary>The addon factory registry — addons register here on load;
/// core only reads. Empty means "no addons installed" and every lookup
/// says so honestly.</summary>
public static class AddonFactories
{
    private static readonly Dictionary<string, Func<MicroModule>> Factories =
        new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Aliases =
        new(StringComparer.Ordinal);

    /// <summary>Register one addon factory under its canonical name.</summary>
    public static void Register(string name, Func<MicroModule> factory,
        string[]? aliases = null)
    {
        Factories[name] = factory;
        foreach (var alias in aliases ?? Array.Empty<string>())
            Aliases[alias] = name;
    }

    public static IReadOnlyList<string> Names() =>
        Factories.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    /// <summary>Build a registered addon by name (or alias); honest error
    /// listing what IS registered — or that no addons are loaded.</summary>
    public static MicroModule Build(string name)
    {
        var key = (name ?? "").Trim().ToLowerInvariant();
        key = Aliases.GetValueOrDefault(key, key);
        if (!Factories.TryGetValue(key, out var factory))
        {
            var known = Factories.Count == 0
                ? "(none — reference Cognify.Extension.Addons)"
                : string.Join(", ", Names());
            throw new ArgumentException(
                $"unknown addon '{name}'; known addons: {known}");
        }
        return factory();
    }

    private static readonly Dictionary<string, Func<object?, ICognitiveModule>> ModuleFactories =
        new(StringComparer.Ordinal);

    /// <summary>Register one cognitive-module factory under its builder
    /// capability name (e.g. "code", "embeddings"). The factory receives
    /// the builder's configured options object (or null); the addon casts
    /// it to its own options type. Called by the addons assembly's module
    /// initializer; core only reads.</summary>
    public static void RegisterModule(string name, Func<object?, ICognitiveModule> factory) =>
        ModuleFactories[name] = factory;

    /// <summary>Build a registered cognitive module, passing the builder's
    /// options; null when the addons assembly is absent (caller reports
    /// the gap honestly).</summary>
    public static ICognitiveModule? TryBuildModule(string name, object? options = null) =>
        ModuleFactories.TryGetValue(name, out var f) ? f(options) : null;

    public static IReadOnlyList<string> ModuleNames() =>
        ModuleFactories.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    /// <summary>Test hook: forget every registered addon (core-only mode).</summary>
    public static void ResetForTests()
    { Factories.Clear(); Aliases.Clear(); }

    /// <summary>Assemble the five default tools from REGISTERED factories.
    /// Core owns the wiring; addons own the implementations. Without
    /// addons loaded this is a no-op (returns 0) — honest.</summary>
    public static int RegisterBuiltinTools(ToolRegistry registry)
    {
        int count = 0;
        foreach (var name in BuiltinAddonNames.All)
        {
            if (!Factories.TryGetValue(name, out var factory)) continue;
            foreach (var t in factory().Tools())
            { registry.Register(t); count++; }
        }
        return count;
    }
}

/// <summary>Honest placeholder for a requested addon that is not
/// registered (addons assembly missing): Describe and Attach say so
/// instead of throwing, mirroring python's report lines.</summary>
public sealed class MissingAddonModule : MicroModule
{
    private readonly string _requested;
    public MissingAddonModule(string requested) => _requested = requested ?? "unknown";
    public override string Name => _requested;
    public override string Describe() =>
        $"addon '{_requested}' is not registered (reference Cognify.Extension.Addons)";
    public override string Attach(Mind mind) =>
        $"extra_module:{_requested}: addon not registered (reference Cognify.Extension.Addons)";
}

/// <summary>Registry of micro modules attached to one Mind — the
/// user-facing surface: mind.ExtraModules.WithModule(...). The shipped
/// chainable With&lt;Name&gt;() sugar lives in Cognify.Extension.Addons
/// as extension methods.</summary>
public sealed class ExtraModules
{
    private readonly Mind? _mind;
    private readonly List<MicroModule> _attached = new();

    public ExtraModules(Mind? mind = null) => _mind = mind;

    /// <summary>Fallback registry when the mind has no tool module:
    /// micro-module tools land here and remain reachable.</summary>
    public ToolRegistry LocalRegistry { get; } = new();

    /// <summary>Attach a shipped addon by name (requires its factory).</summary>
    public ExtraModules WithAddon(string name) => WithModule(AddonFactories.Build(name));

    public ExtraModules WithModule(MicroModule module)
    {
        if (Names().Contains(module.Name)) return this; // idempotent
        AttachRecord(module);
        if (_mind is not null) module.Attach(_mind);
        return this;
    }

    public ExtraModules WithModule(string name) => WithModule(AddonFactories.Build(name));

    internal void AttachRecord(MicroModule module)
    {
        if (!Names().Contains(module.Name)) _attached.Add(module);
    }

    // -- inspection ---------------------------------------------------------
    public IReadOnlyList<string> Names() => _attached.Select(m => m.Name).ToList();
    public MicroModule? Get(string name) => _attached.FirstOrDefault(m => m.Name == name);
    public int ModuleCount => AddonFactories.Names().Count;

    public string Describe()
    {
        if (_attached.Count == 0) return "extra modules: none attached";
        var lines = new List<string> { $"extra modules ({_attached.Count}):" };
        foreach (var m in _attached) lines.Add($"  - {m.Describe()}");
        return string.Join("\n", lines);
    }

    public IReadOnlyList<string> ToDict() => Names();

    public ExtraModules LoadFrom(IEnumerable<string>? names)
    {
        foreach (var name in names ?? Array.Empty<string>())
        {
            try { WithAddon(name); }
            catch (ArgumentException) { /* unknown saved name — skip honestly */ }
        }
        return this;
    }
}
