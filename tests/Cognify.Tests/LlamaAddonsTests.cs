using System.Text.Json;
using Cognify.CodingAgent;
using Cognify.Core;

namespace Cognify.Tests;

/// <summary>
/// ROUND 24 — the 44 llama.cpp-compatible addons on the merged code
/// capability: registry integrity, context/sampling/GGUF/server/agent
/// glue behaviors, and WithCode() attachment. See FEATURES3 round 24.
/// </summary>
public class LlamaAddonsTests
{
    private static LlamaBundle LlamaOf(Mind m) =>
        m.Module<CodingAgentModule>()!.Addons.Llama;

    [Fact]
    public void Registry_Has_44_Unique_Names()
    {
        var lb = new LlamaBundle();
        Assert.Equal(44, lb.Names.Count);
        Assert.Equal(44, lb.Names.Distinct().Count());
    }

    [Fact]
    public void With_Code_Attaches_The_Bundle()
    {
        using var mind = MindBuilder.Create("A").WithCode().Build();
        Assert.Equal(44, LlamaOf(mind).Names.Count);
    }

    // ---- prompt / context ----

    [Fact]
    public void Context_Budget_Fits_And_Overflows()
    {
        var lb = new LlamaBundle();
        var fits = lb.ContextBudget.Budget("small prompt", 4096, 256);
        Assert.True(fits.Fits);
        var over = lb.ContextBudget.Budget(new string('x', 20000), 4096, 256);
        Assert.False(over.Fits);
        Assert.Contains("raise --ctx-size", over.Verdict);
    }

    [Fact]
    public void Chat_Template_Shaper_Llama3()
    {
        var outText = new ChatTemplateShaper().Shape(new[] { ("system", "be terse"), ("user", "hi") });
        Assert.StartsWith("<|start_header_id|>system", outText);
        Assert.EndsWith("assistant<|end_header_id|>\n\n", outText);
    }

    [Fact]
    public void Prompt_Trimmer_Keeps_System_And_Budget()
    {
        var keep = new PromptTrimmer().Trim(new[] { new string('a', 100), new string('b', 50), "c" }, "sys", 60);
        Assert.Equal("sys", keep[0]);
        Assert.True(keep.Count >= 2);
    }

    [Fact]
    public void Stop_Sequences_And_Overflow_Guard()
    {
        var lb = new LlamaBundle();
        Assert.Equal("\n```", lb.StopSequenceSet.For("python")[0]);
        var (ok, why) = lb.ContextOverflowGuard.Guard(3000, 500, 4096);
        Assert.True(ok);
        var (bad, why2) = lb.ContextOverflowGuard.Guard(3900, 500, 4096);
        Assert.False(bad);
        Assert.Contains("cut 304", why2);
    }

    // ---- sampling ----

    [Fact]
    public void Sampling_Profiles_By_Mode()
    {
        var lb = new LlamaBundle();
        Assert.True(lb.SamplingProfile.Profile("code").Temp < 0.3);
        var hot = lb.SamplingProfile.Profile("brainstorm");
        Assert.True(hot.Temp >= 1.0 && hot.TopK == 64);
    }

    [Fact]
    public void Repeat_Penalty_Max_Tokens_Seed_MinP()
    {
        var lb = new LlamaBundle();
        Assert.True(lb.RepeatPenaltyTuner.For("class").Penalty > 1.1);
        Assert.Equal(512, lb.MaxTokensSetter.For("script").NPredict);
        Assert.Equal(lb.SeedPicker.Deterministic(3), lb.SeedPicker.Deterministic(3));
        var (minP, _) = lb.MinPTuner.From(0.7);
        Assert.InRange(minP, 0.02, 0.12);
    }

    // ---- GGUF / model ----

    [Fact]
    public void Quant_And_Ram_Math()
    {
        var lb = new LlamaBundle();
        Assert.Equal("Q8_0", lb.GgufQuantAdvisor.Advise(7, 16).Quant);
        Assert.Equal("Q4_K_M", lb.GgufQuantAdvisor.Advise(7, 6).Quant);
        var (_, fits, verdict) = lb.RamBudgetCheck.Check(7, "Q4_K_M", 8);
        Assert.True(fits);
        Assert.Contains("fits in 8 GB", verdict);
        var (_, fits2, _) = lb.RamBudgetCheck.Check(70, "Q8_0", 32);
        Assert.False(fits2);
    }

    [Fact]
    public void Gpu_Layers_Threads_Batch_Ctx_Validator()
    {
        var lb = new LlamaBundle();
        var (layers, note) = lb.GpuLayerPlanner.Plan(32, 8, 7);
        Assert.InRange(layers, 1, 32);
        Assert.Contains("offload", note);
        Assert.Equal(8, lb.ThreadPlanner.Plan(8).Threads);
        Assert.Equal(2048, lb.BatchSizeAdvisor.For(3000).NBatch);
        var (ok, v) = lb.ContextWindowValidator.Validate(4096, 8192);
        Assert.True(ok);
        Assert.Contains("known-good", v);
        var (bad, v2) = lb.ContextWindowValidator.Validate(65536, 32768);
        Assert.False(bad);
        Assert.Contains("RoPE", v2);
    }

    // ---- server ops ----

    [Fact]
    public void Health_Probe_And_Endpoints()
    {
        var lb = new LlamaBundle();
        Assert.True(lb.ServerHealthProbe.Interpret("ok").Healthy);
        Assert.False(lb.ServerHealthProbe.Interpret("error: loading").Healthy);
        Assert.Contains("POST /completion", lb.EndpointCatalog.Endpoints);
        Assert.Contains("GET /health", lb.EndpointCatalog.Endpoints);
    }

    [Fact]
    public void Request_Builders_Are_Valid_Json()
    {
        var lb = new LlamaBundle();
        var body = JsonDocument.Parse(lb.CompletionRequestBuilder.Build("hi", 0.2, 128)).RootElement;
        Assert.Equal(128, body.GetProperty("n_predict").GetInt32());
        Assert.False(body.GetProperty("stream").GetBoolean());
        var chat = JsonDocument.Parse(lb.ChatRequestBuilder.Build("be terse", "hello")).RootElement;
        Assert.Equal("system", chat.GetProperty("messages")[0].GetProperty("role").GetString());
        var emb = JsonDocument.Parse(lb.EmbeddingRequestSpec.Spec("text")).RootElement;
        Assert.Equal("text", emb.GetProperty("input").GetString());
    }

    [Fact]
    public void Launch_Command_Port_Flags_KeepAlive_Slots()
    {
        var lb = new LlamaBundle();
        var cmd = lb.LaunchCommandBuilder.Build("model.gguf", 4096, 32, 8, 8099);
        Assert.Contains("--ctx-size 4096", cmd);
        Assert.Contains("--port 8099", cmd);
        Assert.Equal(8084, lb.PortPicker.Pick(new[] { 8081, 8082, 8083 }));
        Assert.Equal(9, lb.StartupFlagReference.Flags.Count);
        Assert.Equal("-1", lb.KeepAliveTuner.For("service").Value);
        Assert.Equal(4, lb.ParallelSlotAdvisor.For(4).Slots);
    }

    // ---- code-agent glue ----

    [Fact]
    public void Fence_Extractor_Patch_Note_Greedy()
    {
        var lb = new LlamaBundle();
        var (code, lang) = lb.FenceExtractor.Extract("sure:\n```python\nx = 1\n```");
        Assert.Equal("x = 1", code.Trim());
        Assert.Equal("python", lang);
        Assert.Equal("patch: 2 → 3 lines (+1)", lb.CompletionToPatch.PatchNote("a\nb", "a\nb\nc"));
        var (temp, _, note) = lb.GreedyModeAdvisor.For("function");
        Assert.Equal(0.0, temp);
        Assert.Contains("argmax", note);
    }

    [Fact]
    public void Ctx_Reserve_Hallucination_Gate()
    {
        var lb = new LlamaBundle();
        var (budget, reserve, _) = lb.CtxReservePolicy.Reserve(4096, "script");
        Assert.Equal(640, reserve);
        Assert.Equal(3456, budget);
        var notes = lb.HallucinationGate.Gate("x = openfy('f')\nprint(len(x))\n");
        Assert.Contains(notes, n => n.Contains("openfy"));
        Assert.DoesNotContain(notes, n => n.Contains("print") || n.Contains("len"));
    }

    [Fact]
    public void Retry_Ledger_Local_First_Model_Card_Smoke()
    {
        var lb = new LlamaBundle();
        var (t, s, _) = lb.RetrySampler.Next(2);
        Assert.True(t > 0.5);
        Assert.NotEqual(424242, s);
        lb.TokenSpendLedger.Record(1, 100, 50);
        lb.TokenSpendLedger.Record(2, 200, 80);
        Assert.Equal(430, lb.TokenSpendLedger.Total);
        Assert.Contains("cycle 2", lb.TokenSpendLedger.Report());
        var (local, v) = lb.LocalFirstPolicy.Route("write a function", 500, 4096);
        Assert.True(local);
        var card = lb.ModelCardNote.Note("llama3-8b", "Q4_K_M", 8192, 4.9);
        Assert.StartsWith("model card:", card);
        Assert.Contains("/health", lb.SmokeTestScript.Script(9090));
        Assert.Contains("9090", lb.SmokeTestScript.Script(9090));
    }
}
