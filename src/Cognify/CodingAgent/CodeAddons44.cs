using System.Text.Json;

namespace Cognify.CodingAgent;

/// <summary>
/// ROUND 24 — 44 addons for the merged WithCode() capability, all
/// llama.cpp-compatible: pure-local logic, no cloud calls, and every
/// artifact they emit (params, JSON bodies, launch commands, smoke
/// scripts) is consumed directly by the llama-server toolchain.
/// Grouped: prompt/context, sampling, GGUF/model, server ops, and
/// code-agent integration. Registry: LlamaBundle.
/// </summary>

internal static class LlamaMath
{
    /// <summary>Chars/4 token estimate, floored at one per non-empty word.</summary>
    internal static int EstimateTokens(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var words = text.Split(new[] { ' ', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length;
        return Math.Max(text.Length / 4, words);
    }
}

// ---- group 1: prompt / context (8) ---------------------------------------

public sealed class ContextBudget
{
    public (bool Fits, int PromptTokens, int SuggestedNPredict, string Verdict)
        Budget(string prompt, int nCtx, int nPredict = 256)
    {
        var est = LlamaMath.EstimateTokens(prompt);
        var fits = est + nPredict <= nCtx;
        var suggest = Math.Max(64, Math.Min(nPredict, Math.Max(0, nCtx - est)));
        var verdict = fits
            ? $"fits — ~{est} prompt + {nPredict} completion ≤ {nCtx} ctx"
            : $"overflow — ~{est} prompt + {nPredict} completion > {nCtx} ctx; set n_predict ≈ {suggest} or raise --ctx-size";
        return (fits, est, suggest, verdict);
    }
}

public sealed class ChatTemplateShaper
{
    public string Shape(IReadOnlyList<(string Role, string Content)> turns, string template = "llama3")
    {
        var sb = new System.Text.StringBuilder();
        foreach (var (role, content) in turns)
        {
            if (template == "chatml") sb.Append($"<|im_start|>{role}\n{content}<|im_end|>\n");
            else if (template == "mistral") sb.Append($"[INST] {content} [/INST]");
            else sb.Append($"<|start_header_id|>{role}<|end_header_id|>\n\n{content}<|eot_id|>");
        }
        if (template == "chatml") sb.Append("<|im_start|>assistant\n");
        else if (template == "llama3") sb.Append("<|start_header_id|>assistant<|end_header_id|>\n\n");
        return sb.ToString();
    }
}

public sealed class SystemPromptBuilder
{
    public string Build(string role, IReadOnlyList<string> rules) =>
        $"You are {role}. " + string.Join(" ", rules.Select(r => r.EndsWith(".") ? r : r + "."));
}

public sealed class PromptTrimmer
{
    public IReadOnlyList<string> Trim(IReadOnlyList<string> history, string system, int budget)
    {
        var keep = new List<string> { system };
        var used = LlamaMath.EstimateTokens(system);
        for (var i = history.Count - 1; i >= 0; i--)
        {
            var t = LlamaMath.EstimateTokens(history[i]);
            if (used + t > budget) break;
            keep.Insert(1, history[i]);
            used += t;
        }
        return keep;
    }
}

public sealed class StopSequenceSet
{
    public IReadOnlyList<string> For(string language) => language switch
    {
        "python" => new[] { "\n```", "\ndef main(", "\n\n\n" },
        "csharp" => new[] { "\n```", "\n// ---", "\n\n\n" },
        _ => new[] { "\n```", "\n\n\n" },
    };
}

public sealed class TokenEstimator
{
    public (int Estimate, string Note) Estimate(string text)
    {
        var est = LlamaMath.EstimateTokens(text);
        return (est, $"~{est} tokens (chars/4 heuristic; llama.cpp /tokenize is the exact source)");
    }
}

public sealed class PromptCacheKey
{
    public string KeyFor(string system, string task) =>
        "kv-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(system + "\u0000" + task)))[..16].ToLowerInvariant();
}

public sealed class ContextOverflowGuard
{
    public (bool Allowed, string Action) Guard(int promptTokens, int completionAsk, int nCtx) =>
        promptTokens + completionAsk <= nCtx
            ? (true, "ok")
            : (false, $"blocked — cut {promptTokens + completionAsk - nCtx} token(s) or raise --ctx-size");
}

// ---- group 2: sampling (8) ------------------------------------------------

public sealed class SamplingProfile
{
    public (double Temp, double TopP, int TopK, double MinP, string Note) Profile(string mode) => mode switch
    {
        "code" => (0.15, 0.9, 20, 0.05, "low temperature: code wants determinism"),
        "chat" => (0.7, 0.95, 40, 0.05, "mid temperature: conversational"),
        "brainstorm" => (1.0, 0.98, 64, 0.05, "high temperature: divergent ideas"),
        _ => (0.7, 0.95, 40, 0.05, "default mid profile"),
    };
}

public sealed class RepeatPenaltyTuner
{
    public (double Penalty, string Why) For(string taskKind) => taskKind switch
    {
        "code" or "class" or "function" => (1.15, "code echoes identifiers; penalty stops loop scaffolds"),
        "script" => (1.1, "scripts repeat blocks less than classes"),
        _ => (1.05, "prose tolerates mild repetition"),
    };
}

public sealed class SeedPicker
{
    public int Deterministic(int cycle) => 424242 + cycle * 7;   // same task → same draft
}

public sealed class MaxTokensSetter
{
    public (int NPredict, string Why) For(string taskKind) => taskKind switch
    {
        "function" => (256, "one function fits 256 tokens comfortably"),
        "class" => (384, "a class with __init__ plus methods"),
        "script" => (512, "scripts carry main + helpers"),
        _ => (256, "default completion budget"),
    };
}

public sealed class MinPTuner
{
    public (double MinP, string Note) From(double temperature) =>
        (Math.Round(Math.Clamp(0.02 + temperature * 0.08, 0.02, 0.12), 3),
         "min_p scales with temperature to keep tails sane");
}

public sealed class LogitBiasSpec
{
    public string Spec(bool forbidFence = true) => forbidFence
        ? "bias: forbid the ``` token when completing inside an open fence"
        : "bias: none";
}

public sealed class MirostatTuner
{
    public (int Mirostat, double Tau, double Eta, string Note) For(int targetTokens)
    {
        var on = targetTokens > 1024 ? 2 : 0;
        return (on, 4.0, 0.1, on == 2
            ? "mirostat v2 holds perplexity steady on long generations"
            : "mirostat off for short generations — plain top-p is fine");
    }
}

public sealed class StreamingHint
{
    public string For(int nPredict) => nPredict > 512
        ? "stream (SSE) with keep_alive — long generations feel 3× faster"
        : "buffer is fine under 512 tokens";
}

// ---- group 3: GGUF / model (8) --------------------------------------------

public sealed class GgufQuantAdvisor
{
    public (string Quant, string Why) Advise(int paramBillions, int ramGb)
    {
        var need = paramBillions * 0.6 + 1.0;      // Q4_K_M ≈ 0.6 GB/B
        if (ramGb >= paramBillions * 1.1 + 1.5) return ("Q8_0", $"{ramGb} GB RAM fits Q8_0 — best quality");
        if (ramGb >= need) return ("Q4_K_M", $"{ramGb} GB RAM fits Q4_K_M (~{need:0.0} GB) — the default");
        return ("Q2_K", $"tight — {ramGb} GB RAM needs aggressive quant or offload");
    }
}

public sealed class GgufMetadataSpec
{
    public string Spec(string name, string quant, int ctx) =>
        $"general.name={name}; general.quant={quant}; llama.context_length={ctx}; general.type=chat";
}

public sealed class RamBudgetCheck
{
    public (double NeedGb, bool Fits, string Verdict) Check(int paramBillions, string quant, int ramGb)
    {
        var perParam = quant switch { "Q8_0" => 1.1, "Q5_K_M" => 0.75, "Q4_K_M" => 0.6, _ => 0.45 };
        var need = paramBillions * perParam + 0.8;
        return (need, ramGb >= need, $"{quant} {paramBillions}B needs ~{need:0.0} GB — {(ramGb >= need ? "fits" : "does not fit")} in {ramGb} GB");
    }
}

public sealed class GpuLayerPlanner
{
    public (int Layers, string Note) Plan(int totalLayers, int vramGb, int paramBillions)
    {
        var gbPerLayer = paramBillions * 0.6 / Math.Max(totalLayers, 1);
        var offload = Math.Min(totalLayers, (int)(vramGb / Math.Max(gbPerLayer, 0.01)));
        return (offload, $"offload {offload}/{totalLayers} layers ({vramGb} GB VRAM, ~{gbPerLayer:0.00} GB/layer); rest on CPU");
    }
}

public sealed class ThreadPlanner
{
    public (int Threads, string Note) Plan(int physicalCores) =>
        (Math.Max(1, physicalCores), "physical cores beat hyperthreads for llama.cpp matmuls");
}

public sealed class BatchSizeAdvisor
{
    public (int NBatch, string Note) For(int promptTokens) => promptTokens > 2048
        ? (2048, "long prompt — larger n_batch cuts prefill time")
        : (512, "default n_batch is fine for short prompts");
}

public sealed class ModelRegistryEntry
{
    public string Entry(string path, string quant, int ctx) =>
        $"{path} | {quant} | ctx {ctx} | local GGUF";
}

public sealed class ContextWindowValidator
{
    private static readonly int[] Known = { 2048, 4096, 8192, 16384, 32768, 131072 };
    public (bool Valid, string Verdict) Validate(int nCtx, int trainedCtx)
    {
        var known = Known.Contains(nCtx) ? "known-good" : "unusual";
        return nCtx <= trainedCtx
            ? (true, $"n_ctx {nCtx} ({known}) ≤ trained {trainedCtx} — safe")
            : (false, $"n_ctx {nCtx} exceeds trained {trainedCtx} — expect degradation (RoPE scaling required)");
    }
}

// ---- group 4: server ops (10) ----------------------------------------------

public sealed class ServerHealthProbe
{
    public (bool Healthy, string Verdict) Interpret(string healthBody) =>
        (healthBody ?? "").Trim().Equals("ok", StringComparison.OrdinalIgnoreCase)
            ? (true, "llama-server /health says ok")
            : (false, $"llama-server not healthy: '{healthBody}'");
}

public sealed class EndpointCatalog
{
    public IReadOnlyList<string> Endpoints => new[]
    {
        "GET /health", "POST /completion", "POST /tokenize", "POST /detokenize",
        "POST /embedding", "POST /v1/chat/completions", "GET /props",
    };
}

public sealed class CompletionRequestBuilder
{
    public string Build(string prompt, double temperature, int nPredict, int seed = 424242)
    {
        var body = new { prompt, temperature, n_predict = nPredict, seed, stream = false };
        return JsonSerializer.Serialize(body);
    }
}

public sealed class ChatRequestBuilder
{
    public string Build(string system, string user, double temperature = 0.7, int nPredict = 256)
    {
        var body = new
        {
            messages = new[]
            {
                new { role = "system", content = system },
                new { role = "user", content = user },
            },
            temperature,
            max_tokens = nPredict,
        };
        return JsonSerializer.Serialize(body);
    }
}

public sealed class EmbeddingRequestSpec
{
    public string Spec(string input) => JsonSerializer.Serialize(new { input });
}

public sealed class LaunchCommandBuilder
{
    public string Build(string modelPath, int ctx, int gpuLayers, int threads, int port = 8080) =>
        $"llama-server -m {modelPath} --ctx-size {ctx} --n-gpu-layers {gpuLayers} --threads {threads} --host 127.0.0.1 --port {port}";
}

public sealed class PortPicker
{
    public int Pick(IEnumerable<int> used) =>
        Enumerable.Range(8081, 399).First(p => !(used ?? Array.Empty<int>()).Contains(p));
}

public sealed class StartupFlagReference
{
    public IReadOnlyList<string> Flags => new[]
    {
        "-m <gguf>", "--ctx-size N", "--n-gpu-layers N", "--threads N", "--n-batch N",
        "--parallel N", "--keep-alive", "--host H --port P", "--embedding",
    };
}

public sealed class KeepAliveTuner
{
    public (string Value, string Note) For(string usage) => usage switch
    {
        "interactive" => ("5m", "interactive — keep the model warm five minutes"),
        "service" => ("-1", "always-on service — never unload"),
        _ => ("60", "occasional — unload after 60 s idle"),
    };
}

public sealed class ParallelSlotAdvisor
{
    public (int Slots, string Note) For(int concurrentUsers) =>
        (Math.Max(1, concurrentUsers), "--parallel N splits ctx into N slots");
}

// ---- group 5: code-agent integration (10) -----------------------------------

public sealed class FenceExtractor
{
    public (string Code, string? Language) Extract(string reply)
    {
        var m = System.Text.RegularExpressions.Regex.Match(reply ?? "",
            @"```(\w*)\n(.*?)```", System.Text.RegularExpressions.RegexOptions.Singleline);
        return m.Success ? (m.Groups[2].Value, string.IsNullOrEmpty(m.Groups[1].Value) ? null : m.Groups[1].Value)
                         : ("", null);
    }
}

public sealed class CompletionToPatch
{
    public string PatchNote(string before, string after)
    {
        var b = before.Split('\n').Length;
        var a = after.Split('\n').Length;
        return $"patch: {b} → {a} lines ({(a >= b ? "+" : "")}{a - b})";
    }
}

public sealed class GreedyModeAdvisor
{
    public (double Temp, int Seed, string Note) For(string taskKind) =>
        (0.0, 0, "greedy decode — code completion wants the argmax token");
}

public sealed class CtxReservePolicy
{
    public (int PromptBudget, int CompletionReserve, string Note) Reserve(int nCtx, string taskKind)
    {
        var reserve = taskKind == "script" ? 640 : 384;
        return (nCtx - reserve, reserve, $"reserve {reserve} tokens for the draft, prompt may use {nCtx - reserve}");
    }
}

public sealed class HallucinationGate
{
    private static readonly string[] PyBuiltins =
        { "print", "len", "range", "dict", "list", "str", "int", "float", "set", "enumerate", "zip", "sum" };
    public IReadOnlyList<string> Gate(string code)
    {
        var notes = new List<string>();
        foreach (var call in System.Text.RegularExpressions.Regex.Matches(code ?? "", @"\b([a-z_]+)\s*\(")
                     .Select(m => m.Groups[1].Value).Distinct())
            if (!PyBuiltins.Contains(call) && !System.Text.RegularExpressions.Regex.IsMatch(code, $@"def\s+{call}\b"))
                notes.Add($"'{call}' is not a known builtin and is not defined in the draft — verify it exists");
        return notes;
    }
}

public sealed class RetrySampler
{
    public (double NewTemp, int NewSeed, string Note) Next(int attempt) =>
        (Math.Min(0.15 + attempt * 0.2, 1.0), 424242 + attempt * 97,
         $"resample #{attempt}: temperature up, new seed — verify failure means the draft was stuck");
}

public sealed class TokenSpendLedger
{
    private readonly List<(int Cycle, int Prompt, int Completion)> _spend = new();
    public void Record(int cycle, int promptTokens, int completionTokens) =>
        _spend.Add((cycle, promptTokens, completionTokens));
    public int Total => _spend.Sum(s => s.Prompt + s.Completion);
    public string Report() => $"ledger: {string.Join(", ", _spend.Select(s => $"cycle {s.Cycle}: ~{s.Prompt}+{s.Completion}"))} — total ~{Total}";
}

public sealed class LocalFirstPolicy
{
    public (bool Local, string Verdict) Route(string request, int promptTokens, int nCtx) =>
        promptTokens * 2 < nCtx
            ? (true, "stays local — llama.cpp handles it inside the context budget")
            : (false, "needs more context than the local model trains on — split the task");
}

public sealed class ModelCardNote
{
    public string Note(string name, string quant, int ctx, double ramGb) =>
        $"model card: {name} [{quant}], ctx {ctx}, ~{ramGb:0.0} GB — served by llama-server";
}

public sealed class SmokeTestScript
{
    public string Script(int port = 8080) =>
        $"curl -s http://127.0.0.1:{port}/health && " +
        $"curl -s http://127.0.0.1:{port}/completion -d '{{\"prompt\":\"say ok\",\"n_predict\":4}}'";
}

/// <summary>The ROUND 24 registry — every llama.cpp addon, attached to
/// the merged code capability's AgentBundle as <c>.Llama</c>.</summary>
public sealed class LlamaBundle
{
    public ContextBudget ContextBudget { get; } = new();
    public ChatTemplateShaper ChatTemplateShaper { get; } = new();
    public SystemPromptBuilder SystemPromptBuilder { get; } = new();
    public PromptTrimmer PromptTrimmer { get; } = new();
    public StopSequenceSet StopSequenceSet { get; } = new();
    public TokenEstimator TokenEstimator { get; } = new();
    public PromptCacheKey PromptCacheKey { get; } = new();
    public ContextOverflowGuard ContextOverflowGuard { get; } = new();
    public SamplingProfile SamplingProfile { get; } = new();
    public RepeatPenaltyTuner RepeatPenaltyTuner { get; } = new();
    public SeedPicker SeedPicker { get; } = new();
    public MaxTokensSetter MaxTokensSetter { get; } = new();
    public MinPTuner MinPTuner { get; } = new();
    public LogitBiasSpec LogitBiasSpec { get; } = new();
    public MirostatTuner MirostatTuner { get; } = new();
    public StreamingHint StreamingHint { get; } = new();
    public GgufQuantAdvisor GgufQuantAdvisor { get; } = new();
    public GgufMetadataSpec GgufMetadataSpec { get; } = new();
    public RamBudgetCheck RamBudgetCheck { get; } = new();
    public GpuLayerPlanner GpuLayerPlanner { get; } = new();
    public ThreadPlanner ThreadPlanner { get; } = new();
    public BatchSizeAdvisor BatchSizeAdvisor { get; } = new();
    public ModelRegistryEntry ModelRegistryEntry { get; } = new();
    public ContextWindowValidator ContextWindowValidator { get; } = new();
    public ServerHealthProbe ServerHealthProbe { get; } = new();
    public EndpointCatalog EndpointCatalog { get; } = new();
    public CompletionRequestBuilder CompletionRequestBuilder { get; } = new();
    public ChatRequestBuilder ChatRequestBuilder { get; } = new();
    public EmbeddingRequestSpec EmbeddingRequestSpec { get; } = new();
    public LaunchCommandBuilder LaunchCommandBuilder { get; } = new();
    public PortPicker PortPicker { get; } = new();
    public StartupFlagReference StartupFlagReference { get; } = new();
    public KeepAliveTuner KeepAliveTuner { get; } = new();
    public ParallelSlotAdvisor ParallelSlotAdvisor { get; } = new();
    public FenceExtractor FenceExtractor { get; } = new();
    public CompletionToPatch CompletionToPatch { get; } = new();
    public GreedyModeAdvisor GreedyModeAdvisor { get; } = new();
    public CtxReservePolicy CtxReservePolicy { get; } = new();
    public HallucinationGate HallucinationGate { get; } = new();
    public RetrySampler RetrySampler { get; } = new();
    public TokenSpendLedger TokenSpendLedger { get; } = new();
    public LocalFirstPolicy LocalFirstPolicy { get; } = new();
    public ModelCardNote ModelCardNote { get; } = new();
    public SmokeTestScript SmokeTestScript { get; } = new();

    public IReadOnlyList<string> Names => new[]
    {
        "context_budget", "chat_template_shaper", "system_prompt_builder", "prompt_trimmer",
        "stop_sequence_set", "token_estimator", "prompt_cache_key", "context_overflow_guard",
        "sampling_profile", "repeat_penalty_tuner", "seed_picker", "max_tokens_setter",
        "min_p_tuner", "logit_bias_spec", "mirostat_tuner", "streaming_hint",
        "gguf_quant_advisor", "gguf_metadata_spec", "ram_budget_check", "gpu_layer_planner",
        "thread_planner", "batch_size_advisor", "model_registry_entry", "context_window_validator",
        "server_health_probe", "endpoint_catalog", "completion_request_builder", "chat_request_builder",
        "embedding_request_spec", "launch_command_builder", "port_picker", "startup_flag_reference",
        "keep_alive_tuner", "parallel_slot_advisor", "fence_extractor", "completion_to_patch",
        "greedy_mode_advisor", "ctx_reserve_policy", "hallucination_gate", "retry_sampler",
        "token_spend_ledger", "local_first_policy", "model_card_note", "smoke_test_script",
    };
}
