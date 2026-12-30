// Round 32: the core/addons split — majors stay, micro modules move out
// into the optional Cognify.Extension.Addons assembly.
using Cognify.Core;
using Cognify.Extension.Addons;
using Cognify.Persistence;
using Cognify.Tools;
using Xunit;

namespace Cognify.Tests;

public class Round32CoreAddonSplitTests
{
    // ------------------------------------------------------------- core standalone
    [Fact]
    public void Core_extras_namespace_is_gone()
    {
        var t = typeof(Mind).Assembly.GetType("Cognify.Extras.ExtraModules");
        Assert.Null(t);   // the old core namespace no longer ships the modules
        Assert.NotNull(typeof(AddonFactories));   // the contract IS core now
    }

    [Fact]
    public void Standalone_unknown_addon_is_honest()
    {
        AddonFactories.ResetForTests();
        try
        {
            var mind = MindBuilder.Create("r32solo").Build();
            var ex = Assert.Throws<ArgumentException>(
                () => mind.ExtraModules.WithAddon("coin_flipper"));
            Assert.Contains("Cognify.Extension.Addons", ex.Message);
            Assert.Equal(0, Cognify.Core.AddonFactories.RegisterBuiltinTools(new ToolRegistry()));
            var mm = mind.Modify().WithExtraModule("coin_flipper");
            Assert.Contains("not registered", mm.Describe());
        }
        finally { AddonCatalog.RegisterAll(); }
    }

    // ------------------------------------------------------------- with addons
    [Fact]
    public void Module_initializer_registers_all_nine()
    {
        AddonCatalog.RegisterAll();   // idempotent; also runs automatically on load
        Assert.Equal(9, AddonFactories.Names().Count);
        Assert.Contains("calculator", AddonFactories.Names());
        Assert.Contains("unit_convert", AddonFactories.Names());
    }

    [Fact]
    public void Builtin_tools_assemble_from_registered_addons()
    {
        AddonCatalog.RegisterAll();
        var registry = new ToolRegistry();
        var count = AddonFactories.RegisterBuiltinTools(registry);
        Assert.Equal(5, count);   // calculator, clock, random number, text stats, unit convert
    }

    [Fact]
    public void Addon_attach_is_idempotent_and_describes()
    {
        var mind = MindBuilder.Create("r32split").Build();
        mind.ExtraModules.WithAddon("coin_flipper");
        mind.ExtraModules.WithCoinFlipper();   // extension sugar — no duplicate
        mind.ExtraModules.WithAddon("dice_roller");
        Assert.Equal(new[] { "coin_flipper", "dice_roller" },
            mind.ExtraModules.Names());
        Assert.StartsWith("extra modules (2)", mind.ExtraModules.Describe());
    }

    [Fact]
    public void Load_from_skips_unknown_saved_names()
    {
        AddonCatalog.RegisterAll();
        var mind = MindBuilder.Create("r32load").Build();
        mind.ExtraModules.LoadFrom(new[] { "coin_flipper", "rocket_engine", "clock" });
        Assert.Equal(new[] { "coin_flipper", "clock" }, mind.ExtraModules.Names());
    }

    [Fact]
    public void Modifier_named_routing_uses_the_registry()
    {
        AddonCatalog.RegisterAll();
        var mind = MindBuilder.Create("r32route").Build();
        var mm = mind.Modify().WithExtraModule("calculator");
        Assert.Contains("calculator", mm.Describe());
        var reports = mm.Apply();
        Assert.Contains(reports, r => r.Contains("calculator: attached"));
        Assert.Equal("coin_flipper", AddonFactories.Build("coin").Name); // alias works
    }
}
