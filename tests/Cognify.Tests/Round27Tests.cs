// Round 27: geometric reasoning, generalized coding, coding RL, MindModifier.
using Cognify.Core;
using Cognify.Extensions;
using Cognify.Learning;
using Xunit;

public class Round27GeometryTests
{
    [Fact]
    public void Circle_area_is_exact()
    {
        var sols = GeometricReasoningModule.Solve("what is the area of a circle with radius 3?");
        Assert.Contains(sols, s => s.Contains("28.274"));
        Assert.Equal(Math.PI * 9, 28.274333, 4);
    }

    [Fact]
    public void Pythagoras_and_distance()
    {
        Assert.Contains(GeometricReasoningModule.Solve("legs of 3 and 4, find the hypotenuse"),
            s => s.Contains("= 5"));
        Assert.Contains(GeometricReasoningModule.Solve("distance between (0, 0) and (3, 4)"),
            s => s.Contains("= 5"));
    }

    [Fact]
    public void Polygon_angles()
    {
        var sols = GeometricReasoningModule.Solve("interior angle sum of a 6-sided polygon");
        Assert.Contains(sols, s => s.Contains("720"));
        Assert.Contains(sols, s => s.Contains("120"));
    }

    [Fact]
    public void Heron_triangle()
    {
        Assert.Contains(GeometricReasoningModule.Solve("triangle with sides 3 4 5, what is the area"),
            s => s.Contains("= 6"));
    }
}

public class Round27GeneralizedCodingTests
{
    [Theory]
    [InlineData("python")]
    [InlineData("javascript")]
    [InlineData("typescript")]
    [InlineData("csharp")]
    [InlineData("go")]
    [InlineData("rust")]
    public void Dedupe_templates_in_all_languages(string lang)
    {
        var code = GeneralizedCodingModule.Generate("dedupe", lang);
        Assert.Contains("dedupe", code);
        Assert.True(code.Length > 20);
    }

    [Fact]
    public void Language_detection()
    {
        Assert.Equal("csharp", GeneralizedCodingModule.DetectLanguage("using System; Console.WriteLine(1);"));
        Assert.Equal("go", GeneralizedCodingModule.DetectLanguage("package main\nfunc main() {}"));
        Assert.Equal("python", GeneralizedCodingModule.DetectLanguage("def add(a, b):\n    return a + b"));
    }

    [Fact]
    public void Translate_known_task()
    {
        var outp = GeneralizedCodingModule.Translate("items = dedupe(items)", "rust");
        Assert.Contains("dedupe", outp);
        Assert.Contains("rust", outp);
    }
}

public class Round27CodingRLTests
{
    [Fact]
    public void Converges_to_best_strategy()
    {
        var rl = new CodingRLModule { Alpha = 0.5, Epsilon = 0.0 };
        for (int i = 0; i < 20; i++)
        {
            rl.Record("sort", "python", "template", true);
            rl.Record("sort", "python", "transform", false);
        }
        Assert.True(rl.Rate("sort", "python", "template") > 0.9);
        Assert.True(rl.Rate("sort", "python", "transform") < 0.1);
        Assert.Equal("template", rl.Choose("sort", "python"));
        Assert.Contains("best sort|python|template", rl.Report());
    }

    [Fact]
    public void Snapshot_restore_roundtrip()
    {
        var rl = new CodingRLModule();
        rl.Record("parse", "go", "retry_with_fix", true);
        var rl2 = new CodingRLModule();
        rl2.Restore(rl.Snapshot());
        Assert.Equal(rl.Rate("parse", "go", "retry_with_fix"),
                     rl2.Rate("parse", "go", "retry_with_fix"), 9);
    }
}

public class Round27BuilderTests
{
    [Fact]
    public void New_capabilities_attach_when_enabled()
    {
        var mind = MindBuilder.Create("caps").WithGeometry().WithGeneralizedCoding().WithCodingRL().Build();
        var names = mind.Modules.Select(m => m.Name).ToHashSet();
        Assert.Contains("geometry", names);
        Assert.Contains("generalized_coding", names);
        Assert.Contains("coding_rl", names);
    }

    [Fact]
    public void Default_builder_has_no_new_modules()
    {
        var mind = MindBuilder.Create("plain").Build();
        Assert.DoesNotContain(mind.Modules, m => m.Name == "geometry");
    }
}

public class Round27MindModifierTests
{
    [Fact]
    public void Add_and_remove_module()
    {
        var mind = MindBuilder.Create("m").Build();
        Assert.DoesNotContain(mind.Modules, m => m.Name == "geometry");
        var reports = mind.Modify().AddModule(new GeometricReasoningModule()).Apply();
        Assert.Contains("attached module 'geometry'", reports[0]);
        reports = mind.Modify().RemoveModule("geometry").Apply();
        Assert.Contains("detached module 'geometry'", reports[0]);
        Assert.DoesNotContain(mind.Modules, m => m.Name == "geometry");
    }

    [Fact]
    public void Add_module_skips_duplicates()
    {
        var mind = MindBuilder.Create("m").Build();
        mind.Modify().AddModule(new GeometricReasoningModule()).Apply();
        var reports = mind.Modify().AddModule(new GeometricReasoningModule()).Apply();
        Assert.Contains("skipped", reports[0]);
    }

    [Fact]
    public void Traits_and_tuning()
    {
        var mind = MindBuilder.Create("m").WithPersonality().Build();
        var reports = mind.Modify().SetTrait("Openness", 0.9).Apply();
        Assert.Contains("trait Openness", reports[0]);
        Assert.Equal(0.9, mind.Personality!.Openness, 9);
        reports = mind.Modify().TuneTransformer(
            new Dictionary<string, double> { ["learning_rate"] = 0.01 }).Apply();
        Assert.Contains("LearningRate", reports[0]);
    }

    [Fact]
    public void Teach_and_forget()
    {
        var mind = MindBuilder.Create("m").WithReasoning().Build();
        mind.Teach("whales are mammals");
        Assert.NotNull(mind.Knowledge);
        var reports = mind.Modify().Forget("whale").Apply();
        Assert.Contains("forgot", reports[0]);
    }

    [Fact]
    public void Goal_and_failed_mod_reported()
    {
        var mind = MindBuilder.Create("m").WithGoals().WithPersonality().Build();
        var reports = mind.Modify().AddGoal("learn geometry").Apply();
        Assert.Contains("goal added", reports[0]);
        reports = mind.Modify().SetTrait("Charm", 0.8).Apply();
        Assert.Contains("unknown trait", reports[0]);   // failures are reported, never silent
    }

    [Fact]
    public void Describe_shows_the_plan()
    {
        var mind = MindBuilder.Create("m").Build();
        var plan = mind.Modify().SetTrait("Openness", 1.0)
            .Teach(new[] { "a is b" }).Describe();
        Assert.Contains("plan (2)", plan);
        Assert.Contains("set_trait", plan);
        Assert.Contains("teach", plan);
    }

    [Fact]
    public void Modify_returns_bound_modifier()
    {
        var mind = MindBuilder.Create("m").Build();
        var mm = mind.Modify();
        Assert.NotNull(mm);
        Assert.Contains("m", mm.Describe());
    }
}
