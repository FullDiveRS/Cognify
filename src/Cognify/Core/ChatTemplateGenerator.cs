using System.Text;

namespace Cognify.Core;

/// <summary>Value written to <c>cognify.chat_template.generator</c> next to
/// every generated chat template, identifying how the file's
/// <c>tokenizer.chat_template</c> was produced.</summary>
public static class ChatTemplateMeta
{
    /// <summary>Generator identifier written into generated chat templates.</summary>
    public const string Generator = "cognify-builtin-jinja/1";
}

/// <summary>
/// Generates a mind's OWN llama.cpp chat template from its live state — the
/// mind is the model, so the template it ships is composed from what it
/// actually carries, not a hand-written constant: a provenance comment
/// naming the mind, its thinking switch/level/ceiling, capabilities, tools
/// and description (renders nothing, but is extractable from llama-server's
/// GET /props next to the manifest), then the format core: the optional
/// manifest <c>set</c>, a tools branch ONLY when the mind has the tools
/// capability, <c>role: content</c> lines, and a thinking-aware assistant
/// cue. Deterministic: the same mind state always produces the same template
/// bytes. The built-in engine (<see cref="ChatJinja"/>) renders the result,
/// llama.cpp's minja accepts it (comment/set/if/for are all in the subset),
/// and the exporter self-verifies the render before writing it into the GGUF.
/// </summary>
public static class ChatTemplateGenerator
{
    /// <summary>Synthesize the template for <paramref name="mind"/>.
    /// Pass <paramref name="manifestJson"/> (the escaped capability-manifest
    /// JSON) to also embed the <c>set</c> line the exported file carries;
    /// the runtime default omits it.</summary>
    public static string Generate(Mind mind, string? manifestJson = null)
    {
        bool thinking = mind.Thinking?.Enabled == true;
        // The template must mirror what the model actually trained on: a
        // word-tokenizer mind consumed punctuation-stripped text, so its
        // format core is "role content" — the byte-level tokenizer kept raw
        // text, colons included.
        bool wordMode = mind.NeuralLanguageModel.Config.Tokenizer
            == Cognify.Learning.ModelTokenizer.Word;
        var capabilities = mind.Modules.Select(m => m.Name)
            .OrderBy(n => n, StringComparer.Ordinal).ToList();
        var toolNames = mind.Tools?.Registry.All().Select(t => t.Name)
            .OrderBy(n => n, StringComparer.Ordinal).ToList() ?? new List<string>();
        bool hasTools = capabilities.Contains("tools") || toolNames.Count > 0;
        var description = mind.Config.Description ?? string.Empty;

        var comment = new StringBuilder("{#- cognify generated chat template: ");
        comment.Append("mind=").Append(Sanitize(mind.Name));
        comment.Append(" | thinking=").Append(thinking ? "on" : "off")
            .Append('/').Append(mind.Config.Thinking.Level.ToString().ToLowerInvariant())
            .Append('/').Append(mind.Config.Thinking.Ceiling.ToString().ToLowerInvariant());
        comment.Append(" | capabilities=")
            .Append(capabilities.Count > 0 ? string.Join(",", capabilities) : "none");
        comment.Append(" | tools=")
            .Append(toolNames.Count > 0 ? string.Join(",", toolNames) : "none");
        comment.Append(" | description=").Append(Sanitize(description));
        comment.Append(" -#}");   // strips the source newline: renders clean
        return comment + "\n" +
               ChatJinja.CognifyChatTemplate(manifestJson, thinking, hasTools, wordMode);
    }

    /// <summary>Jinja comments end at the first <c>#}</c> — keep template
    /// text and newlines out of the generated provenance comment.</summary>
    private static string Sanitize(string text)
    {
        var cleaned = string.Join(' ',
            text.Split((char[])null!, StringSplitOptions.RemoveEmptyEntries))
            .Replace("#}", "# }");
        return cleaned.Length > 0 ? cleaned : "-";
    }

    /// <summary>Export self-verification: the GENERATED chat template must
    /// render the mind's own format through the built-in engine byte-exactly
    /// before it is written into a GGUF — a manifest <c>set</c> or provenance
    /// comment that leaks into the render, or a broken tools/thinking branch,
    /// aborts the export. Thinking-enabled templates are additionally
    /// rendered with every <c>reasoning_effort</c> level (the cue must emit
    /// the effort line before itself, then the cue with the think-open
    /// marker llama.cpp needs to keep generating until the answer) and with
    /// <c>enable_thinking=false</c> (the plain cue, no effort line, no think
    /// marker) — the same triggers Unsloth Studio's template scan keys on.
    /// Word-mode minds end the cue with <c>&lt;think&gt;</c> — the marker
    /// ObserveDialogue trains as a vocabulary token; byte-mode minds keep
    /// the colon-less plain cue.</summary>
    public static void VerifyExportedTemplate(string template, bool thinkingEnabled,
        bool wordTokenizerMode = true)
    {
        var thinkMark = wordTokenizerMode ? "<think>" : "";
        var expected = thinkingEnabled
            ? (wordTokenizerMode ? "user hello<eos>assistant thought" + thinkMark
                                 : "user: hello<eos>assistant: thought:")
            : (wordTokenizerMode ? "user hello<eos>assistant" : "user: hello<eos>assistant:");
        var rendered = ChatJinja.Render(template,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["messages"] = new List<object?>
                {
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["role"] = "user",
                        ["content"] = "hello",
                    },
                },
            });
        if (rendered != expected)
            throw new JinjaException(
                "generated chat template failed export self-verification: " +
                $"expected {expected}, got {rendered}");

        if (!thinkingEnabled) return;
        // The effort selector: every level the ladder can name renders the
        // effort line ahead of the cue (both Studio trigger strings fire).
        foreach (var level in EffortScaleLevels)
        {
            var withEffort = ChatJinja.Render(template,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["messages"] = new List<object?>
                    {
                        new Dictionary<string, object?>(StringComparer.Ordinal)
                        {
                            ["role"] = "user",
                            ["content"] = "hello",
                        },
                    },
                    ["reasoning_effort"] = level,
                });
            var expectedEffort = wordTokenizerMode
                ? $"user hello<eos>effort {level}<eos>assistant thought{thinkMark}"
                : $"user: hello<eos>effort: {level}<eos>assistant: thought:";
            if (withEffort != expectedEffort)
                throw new JinjaException(
                    "generated chat template failed effort self-verification: " +
                    $"expected {expectedEffort}, got {withEffort}");
        }
        // The Qwen3-style off switch: the PLAIN cue (no "thought"), and the
        // effort line must NOT appear even when a client also passes
        // reasoning_effort.
        var expectedOff = wordTokenizerMode ? "user hello<eos>assistant" : "user: hello<eos>assistant:";
        var off = ChatJinja.Render(template,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["messages"] = new List<object?>
                {
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["role"] = "user",
                        ["content"] = "hello",
                    },
                },
                ["enable_thinking"] = false,
                ["reasoning_effort"] = "max",
            });
        if (off != expectedOff)
            throw new JinjaException(
                "generated chat template failed enable_thinking=false " +
                $"self-verification: expected {expectedOff}, got {off}");
        if (off.Contains("effort", StringComparison.Ordinal))
            throw new JinjaException(
                "generated chat template leaked an effort line with " +
                $"enable_thinking=false: {off}");
    }

    /// <summary>The effort rungs the exported cue can name — the canonical
    /// llama.cpp / Unsloth scale minus <c>none</c> (Cognify never emits
    /// <c>minimal</c> as a thinking level, but the cue echoes any string a
    /// client passes, so verification covers the full rung set).</summary>
    public static IReadOnlyList<string> EffortScaleLevels { get; } =
        new[] { "low", "medium", "high", "xhigh", "max" };
}
