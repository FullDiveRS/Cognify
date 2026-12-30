// Round 33: the MindBuilder's optional cognitive modules, in the addons
// assembly. Core Cognify keeps the builder surface (With* flag setters,
// capability names, honest fallback via MissingCapabilityModule); the
// module IMPLEMENTATIONS live here and register themselves into the
// core factory registry when this assembly loads (AddonCatalog below).
// The extension methods in namespace Cognify restore the convenience
// surface (mind.CodeEngine(), mind.DetectLanguage(...), ...) that used
// to be core properties typed on the moved modules.
using Cognify.Core;

namespace Cognify;

/// <summary>Convenience surface for the moved addon modules — the old
/// core properties and delegating methods, now extension methods
/// (call with parentheses).</summary>
public static class MindAddonsSugar
{
    public static Cognify.Skills.HumanSkillsModule? Skills(this Mind mind) =>
        mind.Module<Cognify.Skills.HumanSkillsModule>();
    public static Cognify.Embeddings.EmbeddingModule? SemanticMemory(this Mind mind) =>
        mind.Module<Cognify.Embeddings.EmbeddingModule>();
    public static Cognify.Code.CodeModule? CodeEngine(this Mind mind) =>
        mind.Module<Cognify.Code.CodeModule>();
    public static Cognify.CodingAgent.CodingAgentModule? CodingAgent(this Mind mind) =>
        mind.Module<Cognify.CodingAgent.CodingAgentModule>();
    public static Cognify.Multilingual.MultilingualModule? Languages(this Mind mind) =>
        mind.Module<Cognify.Multilingual.MultilingualModule>();

    public static double SemanticSimilarity(this Mind mind, string a, string b)
    {
        var embeddings = mind.Module<Cognify.Embeddings.EmbeddingModule>();
        if (embeddings is null)
        {
            if (!mind.Config.LenientMode)
                throw new MindConfigurationException(
                    "Embeddings are not enabled; enable them with WithEmbeddings().");
            return 0; // lenient: no similarity signal without the module
        }
        return embeddings.Similarity(a, b);
    }

    public static Cognify.Multilingual.LanguageGuess? DetectLanguage(this Mind mind, string text)
    {
        var languages = mind.Module<Cognify.Multilingual.MultilingualModule>();
        if (languages is null)
        {
            if (!mind.Config.LenientMode)
                throw new MindConfigurationException(
                    "Multilingual is not enabled; enable it with WithMultilingual().");
            return null; // lenient: no detection without the module
        }
        return languages.Detect(text);
    }

    /// <summary>Model surgery via the ModelModifier (round 29, moved to
    /// the addons assembly in round 33).</summary>
    public static string RunModelSurgery(this Mind mind, string modelPath,
        string? outPath = null,
        Func<Cognify.ModelMod.ModelModifier, Cognify.ModelMod.ModelModifier>? build = null)
    {
        var mm = Cognify.ModelMod.ModelModifier.On(modelPath);
        if (build is not null) mm = build(mm);
        mm.Run();
        return mm.Commit(outPath);
    }

    /// <summary>Runs one FEATURES4 addon (round 28) with its documented
    /// demo inputs — moved here from core with the Addons4 catalog.</summary>
    public static Dictionary<string, object> RunAddon4(this Mind mind, string name) =>
        Cognify.Addons4.AddonCatalog.Run(name);

    /// <summary>Number of implemented FEATURES4 addons (250).</summary>
    public static int Addons4Count(this Mind mind) => Cognify.Addons4.AddonCatalog.Names().Count;
}

public static class AddonModuleCatalog
{
    /// <summary>Round 33: registers the moved MindBuilder module factories
    /// (options-aware: the builder passes its configured options object).</summary>
    public static void RegisterModules()
    {
        AddonFactories.RegisterModule("embeddings",
            o => new Cognify.Embeddings.EmbeddingModule((Cognify.Core.EmbeddingOptions)o!));
        AddonFactories.RegisterModule("multilingual",
            o => new Cognify.Multilingual.MultilingualModule((Cognify.Core.MultilingualOptions)o!));
        AddonFactories.RegisterModule("code",
            o => new Cognify.Code.CodeModule((Cognify.Core.CodeOptions)o!));
        AddonFactories.RegisterModule("coding_agent", o => new Cognify.CodingAgent.CodingAgentModule());
        AddonFactories.RegisterModule("data_analytics", o => new Cognify.DataAnalytics.DataAnalyticsModule());
        AddonFactories.RegisterModule("music", o => new Cognify.Music.MusicModule());
        AddonFactories.RegisterModule("security", o => new Cognify.Security.SecurityModule());
        AddonFactories.RegisterModule("translation", o => new Cognify.Translation.TranslationModule());
        AddonFactories.RegisterModule("human_skills", o => new Cognify.Skills.HumanSkillsModule());
        AddonFactories.RegisterModule("geometry", o => new Cognify.Extensions.GeometricReasoningModule());
        AddonFactories.RegisterModule("generalized_coding", o => new Cognify.Extensions.GeneralizedCodingModule());
        AddonFactories.RegisterModule("coding_rl", o => new Cognify.Extensions.CodingRLModule());
    }
}
