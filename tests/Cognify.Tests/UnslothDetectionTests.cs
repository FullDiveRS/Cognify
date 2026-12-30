using System.Text.Json;
using Cognify.Core;
using Cognify.Export;
using Xunit;

namespace Cognify.Tests;

/// <summary>
/// Unsloth Studio detection: Studio's <c>detect_reasoning_flags</c> reads
/// ONLY the GGUF's <c>tokenizer.chat_template</c> — it shows a thinking
/// toggle plus an effort selector when the template text contains both
/// "enable_thinking" and "reasoning_effort", and the effort levels it
/// offers are every QUOTED rung of the canonical scale (none, minimal,
/// low, medium, high, xhigh, max) found anywhere in the template, "none"
/// ignored. These tests pin the exported template to that contract.
/// </summary>
public class UnslothDetectionTests
{
    /// <summary>The canonical Studio scale, in its order.</summary>
    private static readonly string[] StudioScale =
        { "none", "minimal", "low", "medium", "high", "xhigh", "max" };

    /// <summary>C# port of Studio's level scan: every rung that appears
    /// QUOTED anywhere in the template text, "none" removed.</summary>
    private static List<string> ScanStudioLevels(string template) =>
        StudioScale.Where(level => level != "none" && (
                template.Contains($"'{level}'", StringComparison.Ordinal) ||
                template.Contains($"\"{level}\"", StringComparison.Ordinal)))
            .ToList();

    /// <summary>Builds a thinking mind whose reasoning ceiling is one rung
    /// ABOVE the thinking ceiling's reach (reasoning Only5 = the maximum
    /// leak attempt) and trains its transformer for export.</summary>
    private static Mind CeilingMind(ThinkingCeiling ceiling, string dir, string name)
    {
        var mind = MindBuilder.Create(name)
            .WithThinking(t => t.UpTo(ceiling))
            .WithReasoning(r => r.UpTo(ReasoningCeiling.Only5))
            .WithSelfLearning()
            .Build();
        string corpus = Path.Combine(dir, $"{name}.txt");
        File.WriteAllLines(corpus, new[]
        {
            $"{name} is friendly.", $"{name} likes code.", "The sky is blue.",
        });
        mind.TrainFile(corpus);
        mind.TrainDeepModel(1);
        return mind;
    }

    [Fact]
    public void Exported_template_for_a_thinking_mind_carries_both_triggers()
    {
        using var mind = CeilingMind(ThinkingCeiling.Only3, Path.GetTempPath(), "Trig");
        string path = Path.Combine(Path.GetTempPath(), $"trig-{Guid.NewGuid():N}.gguf");
        try
        {
            MindExporter.ExportGgufForLlamaCpp(mind, path);
            var gguf = new GgufReader(path);
            var template = gguf.Metadata["tokenizer.chat_template"].AsString();
            Assert.Contains("enable_thinking", template, StringComparison.Ordinal);
            Assert.Contains("reasoning_effort", template, StringComparison.Ordinal);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(ThinkingCeiling.Only1)]
    [InlineData(ThinkingCeiling.Only2)]
    [InlineData(ThinkingCeiling.Only3)]
    [InlineData(ThinkingCeiling.Only4)]
    [InlineData(ThinkingCeiling.Only5)]
    public void Studio_scan_returns_exactly_the_thinking_ladder(ThinkingCeiling ceiling)
    {
        using var mind = CeilingMind(ceiling, Path.GetTempPath(), $"Lad{(int)ceiling}");
        string path = Path.Combine(Path.GetTempPath(), $"lad-{Guid.NewGuid():N}.gguf");
        try
        {
            MindExporter.ExportGgufForLlamaCpp(mind, path);
            var gguf = new GgufReader(path);
            var template = gguf.Metadata["tokenizer.chat_template"].AsString();

            // The thinking ladder is the truth; the manifest embedded in the
            // template must keep the reasoning block clamped to it (a mind
            // with reasoning Only5 must not leak rungs into the scan).
            var manifestJson = template
                .Split("cognify_manifest = '", 2)[1].Split("' %}", 2)[0]
                .Replace("\\u0027", "'");
            using var manifest = JsonDocument.Parse(manifestJson);
            var thinking = manifest.RootElement.GetProperty("thinking")
                .GetProperty("levels").EnumerateArray()
                .Select(e => e.GetString()!).ToList();
            var reasoning = manifest.RootElement.GetProperty("reasoning")
                .GetProperty("levels").EnumerateArray()
                .Select(e => e.GetString()!).ToList();
            Assert.Equal(thinking, reasoning);
            Assert.Equal(ComputeLadder(ceiling), thinking);

            // ...and the raw Studio scan over the whole template text
            // returns exactly the thinking ladder — nothing more.
            Assert.Equal(ComputeLadder(ceiling), ScanStudioLevels(template));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Non_thinking_mind_has_neither_trigger()
    {
        using var mind = MindBuilder.Create("Mute").WithThinking(enabled: false).Build();
        string corpus = Path.Combine(Path.GetTempPath(), $"mute-{Guid.NewGuid():N}.txt");
        File.WriteAllLines(corpus, new[] { "Mute is quiet.", "Mute likes code.", "The sky is blue." });
        mind.TrainFile(corpus);
        mind.TrainDeepModel(1);
        string path = Path.Combine(Path.GetTempPath(), $"mute-{Guid.NewGuid():N}.gguf");
        try
        {
            MindExporter.ExportGgufForLlamaCpp(mind, path);
            var gguf = new GgufReader(path);
            var template = gguf.Metadata["tokenizer.chat_template"].AsString();
            Assert.DoesNotContain("enable_thinking", template, StringComparison.Ordinal);
            Assert.DoesNotContain("reasoning_effort", template, StringComparison.Ordinal);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Effort_training_lines_put_every_rung_in_the_pairing()
    {
        var wordLines = EffortTrainingLines.Generate(wordTokenizerMode: true, repeatsPerLevel: 1);
        Assert.Equal(10, wordLines.Count);   // 5 levels x (effort line + thought line)
        for (int i = 0; i < EffortTrainingLines.Levels.Count; i++)
        {
            Assert.Equal($"effort {EffortTrainingLines.Levels[i]}", wordLines[2 * i]);
            Assert.StartsWith("assistant thought ", wordLines[2 * i + 1], StringComparison.Ordinal);
        }
        // The thought grows with the rung — the pairing alone teaches
        // "higher effort, longer deliberation".
        int lowLen = wordLines[1].Length;
        int maxLen = wordLines[9].Length;
        Assert.True(maxLen > lowLen * 2, $"max thought ({maxLen}) must be far longer than low ({lowLen})");
        Assert.StartsWith("effort low", wordLines[0], StringComparison.Ordinal);
        Assert.EndsWith("max", wordLines[8], StringComparison.Ordinal);

        var byteLines = EffortTrainingLines.Generate(wordTokenizerMode: false, repeatsPerLevel: 1);
        Assert.Equal("effort: low", byteLines[0]);
        Assert.StartsWith("assistant: thought:", byteLines[1], StringComparison.Ordinal);
    }

    /// <summary>The ladder Cognify publishes for a ceiling — low, medium,
    /// high, xhigh, max cut at the ceiling's top level.</summary>
    private static List<string> ComputeLadder(ThinkingCeiling ceiling)
    {
        string[] rungs = { "low", "medium", "high", "xhigh", "max" };
        int count = ceiling switch
        {
            ThinkingCeiling.Only1 => 1,
            ThinkingCeiling.Only2 => 2,
            ThinkingCeiling.Only3 => 3,
            ThinkingCeiling.Only4 => 4,
            _ => 5,
        };
        return rungs.Take(count).ToList();
    }
}
