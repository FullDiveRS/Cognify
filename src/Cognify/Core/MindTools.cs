// ROUND 35 — MindBuilder-like tool calling on the EXISTING Cognify.Tools
// contract (ITool / ToolRegistry / ToolModule — no parallel registry).
//
// The model can now call its own modifier: the `mindbuilder` tool is an
// ITool bound to a mind; an explicit `@mindbuilder(...)` ask (or a
// modification-shaped ask nothing else answered) executes it and the mind
// speaks the honest report. Ops cover both modify options:
//   • trait/teach/forget/goal edit the mind itself (option 1 — the
//     MindBuilder-built model),
//   • gguf scale/quantize/cast run tensor surgery on a bound .gguf model
//     file (option 2 — MindModifier.ForGguf / MindBuilder.WithGgufModel).
using Cognify.Tools;
using System.Text.RegularExpressions;

namespace Cognify.Core;

/// <summary>The mindbuilder tool: MindBuilder-style edits, callable BY the
/// model. Implements Cognify.Tools.ITool so it rides the same registry,
/// listing and invocation plumbing as every other mind tool.</summary>
public sealed class MindBuilderTool : ITool
{
    private readonly Mind _mind;

    public MindBuilderTool(Mind mind) => _mind = mind;

    public string Name => "mindbuilder";

    public string Description =>
        "modify this mind (trait, teach, forget, goal) or its bound gguf model " +
        "(gguf scale, gguf quantize, gguf cast) with MindBuilder-style edits";

    public IReadOnlyDictionary<string, string> Parameters { get; } =
        new Dictionary<string, string> { ["operation"] = "trait openness 0.9" };

    public IReadOnlyList<string> Triggers { get; } = new[]
    {
        "mindbuilder", "add trait", "set trait", "teach", "forget", "set a goal",
        "gguf scale", "gguf quantize", "gguf cast"
    };

    /// <summary>Runs the tool. Returns, never throws, for bad input.</summary>
    public ToolResult Execute(ToolInvocation invocation)
    {
        var op = invocation.Arguments.TryGetValue("operation", out var arg) && !string.IsNullOrWhiteSpace(arg)
            ? arg
            : invocation.RawInput;
        try
        {
            return ToolResult.Ok(RunMindBuilder(_mind, op ?? ""));
        }
        catch (Exception e)
        {
            return ToolResult.FromException(e);
        }
    }

    private static string RunMindBuilder(Mind mind, string text)
    {
        var low = string.Join(' ', text.ToLowerInvariant().Split(' ',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var mm = mind.Modify();
        if (low.StartsWith("trait ") && text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 3)
        {
            var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (!double.TryParse(parts[2], System.Globalization.CultureInfo.InvariantCulture, out var value))
                return $"mindbuilder: trait value '{parts[2]}' is not a number";
            mm.WithTrait(parts[1], value);
        }
        else if (low.StartsWith("teach "))
            mm.WithKnowledge(new[] { text[6..].Trim() });
        else if (low.StartsWith("forget "))
            mm.WithForgetting(text[7..].Trim());
        else if (low.StartsWith("goal "))
            mm.WithGoal(text[5..].Trim());
        else if (low.StartsWith("gguf ") && mind.GgufModelPath is not null)
        {
            var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var op = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";
            var fileMod = mind.Modify().BindGguf(mind.GgufModelPath);
            if (op == "scale" && parts.Length >= 4 &&
                double.TryParse(parts[3], System.Globalization.CultureInfo.InvariantCulture, out var factor))
                fileMod.ScaleNorms(factor, parts[2]);
            else if (op == "quantize")
                fileMod.QuantizeInt8(parts.Length > 2 ? parts[2] : ".weight");
            else if (op == "cast")
                fileMod.CastTensors(parts.Length > 2 ? parts[2] : "F16");
            else
                return "mindbuilder: gguf ops are 'gguf scale <pattern> <factor>', " +
                       "'gguf quantize <pattern>', 'gguf cast <dtype>'";
            mm = fileMod;
        }
        else if (low.StartsWith("gguf "))
            return "mindbuilder: no .gguf model bound — call " +
                   "MindBuilder.Create(...).WithGgufModel(path) first";
        else
            return "mindbuilder: operations are 'trait <name> <value>', " +
                   "'teach <fact>', 'forget <pattern>', 'goal <text>', " +
                   "'gguf scale|quantize|cast …'";
        var reports = mm.Apply();
        return reports.Count > 0 ? string.Join(" | ", reports) : "mindbuilder: nothing queued";
    }
}

/// <summary>Call plumbing: explicit `@mindbuilder(...)` wins outright;
/// a modification-shaped ask with no module answer runs the tool
/// implicitly. The tool also registers itself on the mind's ToolModule
/// registry when one is attached, so listings show it.</summary>
public static class MindTools
{
    /// <summary>Runs a tool call for this mind. Returns null when no tool
    /// should speak (the ask is neither an explicit call nor a clear
    /// modification request).</summary>
    public static (string Name, string Reply)? TryInvoke(Mind mind, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var trimmed = text.Trim();
        var tool = new MindBuilderTool(mind);
        mind.Tools?.Registry.Register(tool); // idempotent — same name replaces

        // explicit call — @mindbuilder(trait openness 0.9)
        int at = trimmed.IndexOf("@mindbuilder", StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
        {
            var inner = ExtractArgs(trimmed[(at + "@mindbuilder".Length)..]);
            var result = tool.Execute(new ToolInvocation
            {
                ToolName = "mindbuilder",
                Arguments = new Dictionary<string, string> { ["operation"] = inner },
                RawInput = trimmed
            });
            return ("mindbuilder", result.Output);
        }

        // implicit: only when the ask is clearly a modification request
        var low = trimmed.ToLowerInvariant();
        bool modAsk =
            low.StartsWith("trait ") ||
            Regex.IsMatch(low, @"\b(add|set|change)\s+(the\s+)?trait\b") ||
            low.StartsWith("teach ") || low.StartsWith("learn that ") ||
            low.StartsWith("forget ") || low.StartsWith("goal ") ||
            Regex.IsMatch(low, @"^(gguf)\s+(scale|quantize|cast)\b");
        if (!modAsk) return null;
        var implicitResult = tool.Execute(new ToolInvocation
        {
            ToolName = "mindbuilder",
            Arguments = new Dictionary<string, string>(),
            RawInput = trimmed
        });
        return ("mindbuilder", implicitResult.Output);
    }

    /// <summary>Extracts the argument text from `( … )` after a tool name;
    /// without parentheses the remaining text is the operation itself.</summary>
    private static string ExtractArgs(string tail)
    {
        var t = tail.TrimStart();
        if (t.StartsWith('('))
        {
            int close = t.LastIndexOf(')');
            return close > 0 ? t[1..close].Trim() : t[1..].Trim();
        }
        return t.Trim();
    }
}
