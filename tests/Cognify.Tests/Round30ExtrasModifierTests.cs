// Round 30: ExtraModules (micro modules) + MindModifier builder-style.
using Cognify.Core;
using Cognify.Persistence;
using Cognify.Extension.Addons;
using Cognify.Tools;
using Xunit;

namespace Cognify.Tests;

public class Round30ExtrasModifierTests
{
    private static Mind NewMind() => MindBuilder.Create("r30").Build();

    // ------------------------------------------------------------- extras
    [Fact]
    public void ExtraModules_registry_exists_and_starts_empty()
    {
        var mind = NewMind();
        Assert.NotNull(mind.ExtraModules);
        Assert.Empty(mind.ExtraModules.Names());
        Assert.Contains("none attached", mind.ExtraModules.Describe());
    }

    [Fact]
    public void CoinFlipper_the_user_example()
    {
        var mind = NewMind();
        mind.ExtraModules.WithCoinFlipper();
        Assert.Equal(new[] { "coin_flipper" }, mind.ExtraModules.Names());
        var registry0 = mind.Tools?.Registry ?? mind.ExtraModules.LocalRegistry;
        var tool = registry0.Get("coin flipper");
        Assert.NotNull(tool);
        var one = tool!.Execute(new ToolInvocation
        { ToolName = "coin flipper", Arguments = new Dictionary<string, string>(), RawInput = "flip a coin" });
        Assert.True(one.Success);
        Assert.Contains(one.Output, new[] { "heads", "tails" });
        var many = tool.Execute(new ToolInvocation
        {
            ToolName = "coin flipper",
            Arguments = new Dictionary<string, string> { ["times"] = "10" },
            RawInput = "flip 10 coins"
        });
        Assert.Contains("10 flips", many.Output);
    }

    [Fact]
    public void Moved_tools_register_with_same_names()
    {
        var mind = NewMind();
        mind.ExtraModules.WithCalculator().WithClock().WithRandomNumber()
            .WithTextStats().WithUnitConvert();
        var registry = mind.Tools?.Registry ?? mind.ExtraModules.LocalRegistry;
        Assert.NotNull(registry.Get("calculator"));
        Assert.NotNull(registry.Get("clock"));
        Assert.NotNull(registry.Get("random number"));
        Assert.NotNull(registry.Get("text-stats"));
        Assert.NotNull(registry.Get("unit convert"));
    }

    [Fact]
    public void BuiltinTools_registerall_comes_from_extras()
    {
        var registry = new ToolRegistry();
        BuiltinTools.RegisterAll(registry);
        Assert.Equal(new[] { "calculator", "clock", "random number",
            "text-stats", "unit convert" },
            registry.All().Select(t => t.Name).OrderBy(n => n).ToList());
    }

    [Fact]
    public void Dice_oracle_picker_work()
    {
        var mind = NewMind();
        mind.ExtraModules.WithDiceRoller().WithMagicOracle().WithRandomPicker();
        var dice = (mind.Tools?.Registry ?? mind.ExtraModules.LocalRegistry).Get("dice roller")!;
        var roll = dice.Execute(new ToolInvocation
        {
            ToolName = "dice roller",
            Arguments = new Dictionary<string, string> { ["count"] = "3", ["sides"] = "6" },
            RawInput = "roll 3d6"
        });
        Assert.Contains("3d6 ->", roll.Output);
        var oracle = (mind.Tools?.Registry ?? mind.ExtraModules.LocalRegistry).Get("magic oracle")!;
        Assert.True(oracle.Execute(new ToolInvocation
        {
            ToolName = "magic oracle",
            Arguments = new Dictionary<string, string> { ["question"] = "will it rain?" },
            RawInput = "oracle?"
        }).Success);
        Assert.False(oracle.Execute(new ToolInvocation
        {
            ToolName = "magic oracle",
            Arguments = new Dictionary<string, string> { ["question"] = "" },
            RawInput = "oracle"
        }).Success);
        var picker = (mind.Tools?.Registry ?? mind.ExtraModules.LocalRegistry).Get("random picker")!;
        Assert.True(picker.Execute(new ToolInvocation
        {
            ToolName = "random picker",
            Arguments = new Dictionary<string, string> { ["options"] = "tea, coffee, juice" },
            RawInput = "pick one"
        }).Success);
        Assert.False(picker.Execute(new ToolInvocation
        {
            ToolName = "random picker",
            Arguments = new Dictionary<string, string> { ["options"] = "only-one" },
            RawInput = "pick one"
        }).Success);
    }

    [Fact]
    public void Attach_is_idempotent()
    {
        var mind = NewMind();
        mind.ExtraModules.WithCoinFlipper().WithCoinFlipper();
        Assert.Equal(1, mind.ExtraModules.Names().Count(n => n == "coin_flipper"));
    }

    [Fact]
    public void Known_micro_modules_and_aliases()
    {
        var mind = NewMind();
        Assert.Equal(9, mind.ExtraModules.ModuleCount);
        Assert.Equal("coin_flipper", AddonFactories.Build("coin").Name);
        Assert.Equal("dice_roller", AddonFactories.Build("dice").Name);
        Assert.Throws<ArgumentException>(() => AddonFactories.Build("rocket_engine"));
    }

    [Fact]
    public void Extras_persist_through_snapshot()
    {
        var mind = NewMind();
        mind.ExtraModules.WithCoinFlipper().WithDiceRoller();
        var snap = MindSnapshot.Capture(mind);
        var restored = MindBuilder.Create("r30b").Build();
        snap.ApplyTo(restored);
        Assert.Equal(new[] { "coin_flipper", "dice_roller" }, restored.ExtraModules.Names());
    }

    // ------------------------------------------------- MindModifier rebuild
    [Fact]
    public void WithStar_chain_and_build_returns_mind()
    {
        var mind = NewMind();
        var result = mind.Modify()
            .WithKnowledge(new[] { "the moon reflects sunlight" })
            .WithExtraModule("coin_flipper")
            .Build();
        Assert.Same(mind, result);
        Assert.Equal(new[] { "coin_flipper" }, mind.ExtraModules.Names());
    }

    [Fact]
    public void Describe_shows_plan_before_applying()
    {
        var mind = NewMind();
        var mm = mind.Modify().WithExtraModule(new CoinFlipperModule());
        var plan = mm.Describe();
        Assert.Contains("plan (1)", plan);
        Assert.Contains("coin_flipper", plan);
        Assert.Empty(mind.ExtraModules.Names()); // describe never applies
    }

    [Fact]
    public void Legacy_aliases_still_route()
    {
        var mind = NewMind();
        mind.Modify().Teach(new[] { "a line" }).Build();
        var mm = mind.Modify().AddGoal("write more tests");
        Assert.Contains("goal", mm.Describe(), StringComparison.OrdinalIgnoreCase);
    }
}
