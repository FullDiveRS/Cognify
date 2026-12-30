// Cognify.Extension.Addons — the OPTIONAL micro modules, outside core
// Cognify. Round 32, C# parity of the python cognify_addons package:
// core Cognify keeps the majors (thinking, reasoning, transformers/
// learning, cognitive levels, memory, emotions, goals, persistence,
// export, compose, tools) plus the addon CONTRACT (Cognify.Core.Addons:
// MicroModule, ExtraModules, AddonFactories). Everything micro and
// optional lives HERE. Referencing this assembly runs its module
// initializer, which registers every shipped factory into the core
// registry — after that:
//
//     mind.ExtraModules.WithCoinFlipper();     // extension sugar
//     mind.ExtraModules.WithAddon("dice_roller");
//     MindModifier.WithExtraModule("calculator");
//
// Without this assembly, core works standalone: lookups throw an
// honest ArgumentException listing "(none — reference
// Cognify.Extension.Addons)" and the builtin toolset assembles to
// nothing. Each module follows the house contract: Describe first,
// Attach returns an honest report line.
using System.Runtime.CompilerServices;
using System.Text;
using Cognify.Core;
using Cognify.Tools;

namespace Cognify.Extension.Addons;

// ------------------------------------------------------------------ tools
// The four party-trick tool implementations MOVED here from the old
// Cognify.Extras (they are addon content, not core). The five default
// tool implementations stay in Cognify.Tools.BuiltinTools; the modules
// below re-own their registration.
public sealed class CoinFlipperTool : ITool
{
    public string Name => "coin flipper";
    public string Description => "Flips a coin (heads/tails), one or many times.";
    public IReadOnlyDictionary<string, string> Parameters =>
        new Dictionary<string, string> { ["times"] = "how many flips (default 1)" };
    public IReadOnlyList<string> Triggers => new[] { "flip", "coin", "toss", "heads", "tails" };

    public ToolResult Execute(ToolInvocation invocation)
    {
        int times = 1;
        var raw = invocation.Arguments.GetValueOrDefault("times");
        if (raw is not null && int.TryParse(raw.ToString(), out var t)) times = t;
        times = Math.Clamp(times, 1, 1000);
        int heads = 0;
        var sb = new StringBuilder();
        for (int i = 0; i < times; i++)
        {
            bool isHeads = Random.Shared.Next(2) == 0;
            if (isHeads) heads++;
            if (times <= 5) sb.Append(isHeads ? "heads" : "tails").Append(' ');
        }
        return times == 1
            ? ToolResult.Ok(sb.ToString().Trim())
            : ToolResult.Ok($"{times} flips -> {heads} heads, {times - heads} tails");
    }
}

public sealed class DiceRollerTool : ITool
{
    public string Name => "dice roller";
    public string Description => "Rolls dice: count and sides, e.g. 3d6.";
    public IReadOnlyDictionary<string, string> Parameters =>
        new Dictionary<string, string> { ["count"] = "number of dice", ["sides"] = "faces per die" };
    public IReadOnlyList<string> Triggers => new[] { "roll", "dice", "die", "d20", "d6" };

    public ToolResult Execute(ToolInvocation invocation)
    {
        int count = 1, sides = 6;
        if (invocation.Arguments.GetValueOrDefault("count") is string c &&
            int.TryParse(c, out var cv)) count = cv;
        if (invocation.Arguments.GetValueOrDefault("sides") is string s &&
            int.TryParse(s, out var sv)) sides = sv;
        count = Math.Clamp(count, 1, 100);
        sides = Math.Clamp(sides, 2, 1000);
        var rolls = new int[count];
        int total = 0;
        for (int i = 0; i < count; i++)
        { rolls[i] = Random.Shared.Next(1, sides + 1); total += rolls[i]; }
        var detail = count == 1 ? rolls[0].ToString()
            : $"[{string.Join(", ", rolls)}] = {total}";
        return ToolResult.Ok($"{count}d{sides} -> {detail}");
    }
}

public sealed class MagicOracleTool : ITool
{
    private static readonly string[] Answers =
    { "yes", "no", "yes, definitely", "no, certainly not", "likely yes",
      "unlikely", "ask again later", "all signs point to yes",
      "outlook not so good", "very doubtful" };

    public string Name => "magic oracle";
    public string Description => "A yes/no oracle for any question (party trick, not knowledge).";
    public IReadOnlyDictionary<string, string> Parameters =>
        new Dictionary<string, string> { ["question"] = "the question to ask" };
    public IReadOnlyList<string> Triggers => new[] { "oracle", "predict", "will", "fortune" };

    public ToolResult Execute(ToolInvocation invocation)
    {
        var question = invocation.Arguments.GetValueOrDefault("question") as string
                       ?? invocation.RawInput ?? "";
        if (string.IsNullOrWhiteSpace(question))
            return ToolResult.Fail("magic oracle: ask a question first");
        return ToolResult.Ok(Answers[Random.Shared.Next(Answers.Length)]);
    }
}

public sealed class RandomPickerTool : ITool
{
    public string Name => "random picker";
    public string Description => "Picks one option from a comma-separated list at random.";
    public IReadOnlyDictionary<string, string> Parameters =>
        new Dictionary<string, string> { ["options"] = "comma-separated options" };
    public IReadOnlyList<string> Triggers => new[] { "pick", "choose", "random", "select" };

    public ToolResult Execute(ToolInvocation invocation)
    {
        var options = invocation.Arguments.GetValueOrDefault("options") as string
                      ?? invocation.RawInput ?? "";
        var choices = options.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(o => o.Trim()).Where(o => o.Length > 0).ToList();
        if (choices.Count < 2)
            return ToolResult.Fail("random picker: give at least two comma-separated options");
        return ToolResult.Ok(choices[Random.Shared.Next(choices.Count)]);
    }
}

// ------------------------------------------------------- micro modules
public sealed class CoinFlipperModule : MicroModule
{
    public override string Name => "coin_flipper";
    public override string Describe() => "coin flipper: flip a coin (heads/tails), single or many";
    public override IEnumerable<ITool> Tools() => new[] { (ITool)new CoinFlipperTool() };
}

public sealed class DiceRollerModule : MicroModule
{
    public override string Name => "dice_roller";
    public override string Describe() => "dice roller: roll NdM dice (count and sides)";
    public override IEnumerable<ITool> Tools() => new[] { (ITool)new DiceRollerTool() };
}

public sealed class MagicOracleModule : MicroModule
{
    public override string Name => "magic_oracle";
    public override string Describe() => "magic oracle: yes/no answers from a fixed bank (party trick)";
    public override IEnumerable<ITool> Tools() => new[] { (ITool)new MagicOracleTool() };
}

public sealed class RandomPickerModule : MicroModule
{
    public override string Name => "random_picker";
    public override string Describe() => "random picker: pick one option from a comma-separated list";
    public override IEnumerable<ITool> Tools() => new[] { (ITool)new RandomPickerTool() };
}

// The five default tools: implementations live in Cognify.Tools.BuiltinTools
// (unchanged); their registration moved to this optional assembly.
public sealed class CalculatorModule : MicroModule
{
    public override string Name => "calculator";
    public override string Describe() => "calculator: safe arithmetic evaluation (moved from builtin tools)";
    public override IEnumerable<ITool> Tools() => new[] { (ITool)new CalculatorTool() };
}

public sealed class ClockModule : MicroModule
{
    public override string Name => "clock";
    public override string Describe() => "clock: current time and date (moved from builtin tools)";
    public override IEnumerable<ITool> Tools() => new[] { (ITool)new ClockTool() };
}

public sealed class RandomNumberModule : MicroModule
{
    public override string Name => "random_number";
    public override string Describe() => "random number: an integer in a range (moved from builtin tools)";
    public override IEnumerable<ITool> Tools() => new[] { (ITool)new RandomTool() };
}

public sealed class TextStatsModule : MicroModule
{
    public override string Name => "text_stats";
    public override string Describe() => "text stats: word/character/sentence counts (moved from builtin tools)";
    public override IEnumerable<ITool> Tools() => new[] { (ITool)new TextStatsTool() };
}

public sealed class UnitConvertModule : MicroModule
{
    public override string Name => "unit_convert";
    public override string Describe() => "unit convert: km/mi, kg/lb, celsius/fahrenheit (moved from builtin tools)";
    public override IEnumerable<ITool> Tools() => new[] { (ITool)new UnitConversionTool() };
}

/// <summary>Registers every shipped addon factory into the core registry
/// (runs automatically when this assembly is loaded).</summary>
public static partial class AddonCatalog
{
    public static IReadOnlyList<string> RegisterAll()
    {
        var names = new List<string>();
        void Add(string name, Func<MicroModule> factory, string[]? aliases = null)
        { AddonFactories.Register(name, factory, aliases); names.Add(name); }
        Add("coin_flipper", () => new CoinFlipperModule(), new[] { "coin" });
        Add("dice_roller", () => new DiceRollerModule(), new[] { "dice" });
        Add("magic_oracle", () => new MagicOracleModule(), new[] { "oracle" });
        Add("random_picker", () => new RandomPickerModule(), new[] { "picker" });
        Add("calculator", () => new CalculatorModule());
        Add("clock", () => new ClockModule());
        Add("random_number", () => new RandomNumberModule());
        Add("text_stats", () => new TextStatsModule());
        Add("unit_convert", () => new UnitConvertModule());
        return names;
    }

    [ModuleInitializer]
    internal static void AutoRegister() { RegisterAll(); Cognify.AddonModuleCatalog.RegisterModules(); }
}

/// <summary>The shipped chainable With* sugar, back as extension methods:
/// one assembly reference restores the round-30 surface.</summary>
public static class ExtraModulesSugar
{
    public static ExtraModules WithCoinFlipper(this ExtraModules extras) => extras.WithAddon("coin_flipper");
    public static ExtraModules WithDiceRoller(this ExtraModules extras) => extras.WithAddon("dice_roller");
    public static ExtraModules WithMagicOracle(this ExtraModules extras) => extras.WithAddon("magic_oracle");
    public static ExtraModules WithRandomPicker(this ExtraModules extras) => extras.WithAddon("random_picker");
    public static ExtraModules WithCalculator(this ExtraModules extras) => extras.WithAddon("calculator");
    public static ExtraModules WithClock(this ExtraModules extras) => extras.WithAddon("clock");
    public static ExtraModules WithRandomNumber(this ExtraModules extras) => extras.WithAddon("random_number");
    public static ExtraModules WithTextStats(this ExtraModules extras) => extras.WithAddon("text_stats");
    public static ExtraModules WithUnitConvert(this ExtraModules extras) => extras.WithAddon("unit_convert");
}
