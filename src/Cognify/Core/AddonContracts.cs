// Round 33: core-side contracts for optional addon modules. The
// implementations live in Cognify.Extension.Addons; core code (Mind,
// Persistence snapshots) programs against these interfaces so the core
// assembly never names an addon type.
namespace Cognify.Core;

/// <summary>One stored semantic-memory entry (addon-provided store).</summary>
public interface ISemanticEntry
{
    string Text { get; }
    double[] Vector { get; }
    string Tag { get; }
    DateTimeOffset CreatedAt { get; }
}

/// <summary>The embeddings capability, seen from core: store, similarity.</summary>
public interface ISemanticMemory
{
    IReadOnlyList<ISemanticEntry> AllEntries();
    void AddEntry(string text, double[] vector, string tag);
    double Similarity(string a, string b);
    double[] Embed(string text);
}
