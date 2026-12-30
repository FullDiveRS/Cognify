// Round 28: the FEATURES4 catalog — 250 implemented addons.
using Cognify.Addons4;
using Cognify;
using Cognify.Core;
using Xunit;

public class Round28CatalogTests
{
    [Fact]
    public void Catalog_has_exactly_250_addons()
    {
        Assert.Equal(250, AddonCatalog.Names().Count);
    }

    [Fact]
    public void Families_10_core_x10_plus_50_micro_x3()
    {
        var fams = AddonCatalog.Families();
        string[] core = { "vision", "audio", "embeddings", "multilingual", "tools",
            "generation", "data_analytics", "music", "security", "translation" };
        foreach (var f in core) Assert.Equal(10, fams.GetValueOrDefault(f));
        var micro = fams.Where(kv => !core.Contains(kv.Key)).ToList();
        Assert.Equal(50, micro.Count);
        Assert.All(micro, kv => Assert.Equal(3, kv.Value));
    }

    [Fact]
    public void Every_addon_runs_its_demo_inputs()
    {
        var (passed, failed) = AddonCatalog.SelfTest();
        Assert.True(failed.Count == 0,
            string.Join("; ", failed.Take(8).Select(f => $"{f.Addon}: {f.Error}")));
        Assert.Equal(250, passed);
    }

    [Fact]
    public void Describe_and_list_family()
    {
        Assert.Contains("vision", AddonCatalog.Describe("salience-map"));
        Assert.Equal(10, AddonCatalog.List("vision").Count);
        Assert.Contains("tile-router", AddonCatalog.List("vision"));
        Assert.Throws<KeyNotFoundException>(() => AddonCatalog.Run("no-such-addon"));
    }
}

public class Round28ExampleTests
{
    [Fact]
    public void Vowel_pruner_deep_mind_tool_to_dmt()
    {
        Assert.Equal("DMT", AddonCatalog.Run("vowel-pruner")["vowel_pruned"]);
    }

    [Fact]
    public void Secret_scanner_refuses_aws_key()
    {
        var r = AddonCatalog.Run("secret-scanner");
        Assert.True(((List<Dictionary<string, object>>)r["secrets_found"]).Count > 0);
        Assert.Contains("REFUSED", (string)r["echo"]!);
    }

    [Fact]
    public void Pii_redactor_typed_placeholders()
    {
        var r = AddonCatalog.Run("pii-redactor");
        Assert.Contains("[EMAIL-", (string)((Dictionary<string, object>)r["redaction"])["redacted"]!);
    }

    [Fact]
    public void Prompt_injection_guard_flags_data()
    {
        var r = AddonCatalog.Run("prompt-injection-guard");
        Assert.True((bool)r["untrusted_content"]!);
        Assert.Contains("DATA", (string)r["handling"]!);
    }

    [Fact]
    public void Streak_stats_5_heads_1_in_32()
    {
        Assert.Contains("1 in 32", (string)AddonCatalog.Run("streak-stats")["probability"]!);
    }

    [Fact]
    public void Dice_notation_3d6_plus_2()
    {
        var r = AddonCatalog.Run("notation-parser");
        Assert.Equal(3, r["count"]); Assert.Equal(6, r["sides"]); Assert.Equal(2, r["modifier"]);
    }

    [Fact]
    public void Euclid_steps_48_18_gcd_6()
    {
        var r = AddonCatalog.Run("euclid-steps");
        Assert.Equal(6, r["gcd"]);
        Assert.True(((List<string>)r["steps"]!).Count >= 2);
    }

    [Fact]
    public void Split_bill_rounding_sums_to_bill()
    {
        var r = AddonCatalog.Run("rounding-fair");
        Assert.True(Math.Abs(Convert.ToDouble(r["sum"]) - 100.0) < 0.005);
    }

    [Fact]
    public void Tip_round_friendly()
    {
        var r = AddonCatalog.Run("round-friendly");
        Assert.Equal(0, Convert.ToDouble(r["suggested_total"]) % 1);
    }

    [Fact]
    public void Fraction_bridge_25_is_quarter()
    {
        Assert.Equal("1/4", AddonCatalog.Run("fraction-bridge")["fraction"]);
    }

    [Fact]
    public void Pluralizer_mouse_to_mice_and_uncountables()
    {
        var r = AddonCatalog.Run("irregular-table");
        Assert.Equal("mice", r["plural"]); Assert.True((bool)r["memorized"]!);
        Assert.Null(AddonCatalog.Run("uncountables")["plural"]);
    }

    [Fact]
    public void Roman_numerals_year_and_cap()
    {
        Assert.Equal("MMXXVI", AddonCatalog.Run("year-mode")["roman"]);
        Assert.Equal("MMXXVI", AddonCatalog.Run("subtractive-rule")["roman"]);
        var r = AddonCatalog.Run("magnitude-cap");
        // demo input MMXXVI (2026) is under the cap; the vinculum path is in the spec
        Assert.False((bool)r["over_cap"]!);
    }

    [Fact]
    public void Ordinal_weekday_3rd_tuesday_march_1994()
    {
        var r = AddonCatalog.Run("ordinal-weekday");
        Assert.True((bool)r["exists"]!);
        Assert.StartsWith("1994-03", (string)r["date"]!);
    }

    [Fact]
    public void Calendar_reform_pre_1582_is_julian()
    {
        Assert.Contains("Julian", (string)AddonCatalog.Run("calendar-reform")["calendar"]!);
    }

    [Fact]
    public void Binary_two_complement_and_ascii_bridge()
    {
        var r = AddonCatalog.Run("two-complement");
        Assert.StartsWith("11111", (string)r["binary"]!);
        Assert.Equal("Hi", AddonCatalog.Run("ascii-bridge")["decoded"]);
    }

    [Fact]
    public void Morse_prosigns_sos_single_unit()
    {
        var r = AddonCatalog.Run("prosigns");
        var units = ((System.Collections.IEnumerable)r["units"]!).Cast<Dictionary<string, object>>().ToList();
        Assert.True((bool)units[0]["prosign"]!);
        Assert.Equal("...---...", (string)units[0]["morse"]!);
    }

    [Fact]
    public void Key_detector_verdict()
    {
        var r = AddonCatalog.Run("key-detector");
        Assert.True(((string)r["key"]!).EndsWith("major") || ((string)r["key"]!).EndsWith("minor"));
    }

    [Fact]
    public void Correlation_caution_over_point_seven()
    {
        var r = AddonCatalog.Run("correlation-caution");
        Assert.True(Convert.ToDouble(r["correlation"]) > 0.99);
        Assert.Contains("not causation", (string)r["caution"]!);
    }

    [Fact]
    public void Ter_check_and_mtqe_gate()
    {
        Assert.False((bool)AddonCatalog.Run("ter-check")["needs_human_review"]!);
        Assert.Equal("human", AddonCatalog.Run("mtqe-gate")["gate"]);
    }

    [Fact]
    public void Schema_guard_reports_exact_path()
    {
        var r = AddonCatalog.Run("schema-guard");
        var violations = (List<Dictionary<string, object>>)r["violations"]!;
        Assert.Equal("count", violations[0]["path"]);
    }

    [Fact]
    public void Failure_taxonomy_401_is_auth()
    {
        var r = AddonCatalog.Run("failure-taxonomy");
        Assert.Equal("auth", r["class"]);
        Assert.False((bool)r["stack_trace_shown"]!);
    }

    [Fact]
    public void Former_capitals_almaty_to_astana()
    {
        var flat = string.Join(" ", (List<string>)AddonCatalog.Run("former-capitals")["history"]!);
        Assert.Contains("Almaty", flat); Assert.Contains("Astana", flat); Assert.Contains("1997", flat);
    }

    [Fact]
    public void Currency_symbol_vs_code_jpy_ambiguity()
    {
        var r = AddonCatalog.Run("symbol-vs-code");
        Assert.Equal("¥", r["symbol"]);
        Assert.Contains("shared", (string)r["ambiguity_note"]!);
    }

    [Fact]
    public void Hardness_note_pearl_is_soft()
    {
        var r = AddonCatalog.Run("hardness-note");
        Assert.Equal(2.5, Convert.ToDouble(r["mohs"]));
        Assert.Contains("not for daily rings", (string)r["advice"]!);
    }

    [Fact]
    public void Homophone_pair_trap_and_cusp_honesty()
    {
        Assert.Equal("stationary/stationery", AddonCatalog.Run("homophone-pair")["trap_pair"]);
        var cusp = AddonCatalog.Run("cusp-handling");
        Assert.True((bool)cusp["on_cusp"]!);
    }

    [Fact]
    public void Respect_note_they_them()
    {
        Assert.Equal("they/them", AddonCatalog.Run("respect-note")["when_unknown"]);
    }

    [Fact]
    public void Honesty_everywhere()
    {
        Assert.Contains("invented", (string)AddonCatalog.Run("meaning-seed")["note"]!);
        var cite = AddonCatalog.Run("citation-hint");
        Assert.True((bool)cite["known"]!);
        Assert.Contains("aerospace", (string)cite["expansion"]!);
    }

    [Fact]
    public void Mind_wiring_runs_addons()
    {
        var mind = MindBuilder.Create("m").Build();
        Assert.Equal(250, mind.Addons4Count());
        Assert.Contains("REFUSED", (string)mind.RunAddon4("secret-scanner")["echo"]!);
    }
}
