# Guide 06 — Code capability, agent and fleet, practically (C#)

Companion to [docs/06-features-code-agent.md](../06-features-code-agent.md).

## Enable the code family

```csharp
using Cognify.Core;
using Cognify.CodingAgent;

var mind = MindBuilder.Create("dev").WithCode().WithCodingAgent().Build();
var addons = mind.Module<CodingAgentModule>()!.Addons;
```

## The coding agent loop

```csharp
var run = addons.Agent.Run("write a helper that dedupes a list", cycle: 1);
Console.WriteLine($"{run.TaskKind} {run.Language} steps:{run.Steps.Count}");
addons.Journal.Record(1, "doccheck", "verify run");
```

The agent triggers automatically on write/create/build/fix phrasing;
call `Run(...)` explicitly for control. Produced files land in
`addons.Workspace`.

## Reviews and the 44 llama.cpp-compatible addons

Reviews flag debug prints, TODO/FIXME/XXX/HACK markers, hard tabs,
trailing whitespace, builtin shadowing and long lines — deterministic
and offline; wire them into CI or the agent loop. `addons.Llama` is the
bridge vocabulary between Cognify and llama.cpp concepts (context
cache, sampling chains, speculative scaffolds, grammar decoding,
LoRA slots, session save/load).

## The 50-module fleet + runtime registration

```csharp
var mind2 = MindBuilder.Create("p").WithCode().Build();
run = mind2.Module<CodingAgentModule>()!.Addons.Agent
        .Run("make a leetspeak version of 'hello world'", cycle: 2);
mind2.RegisterSkill(...);                 // runtime registration
mind2.CuriosityScanForTest(...);          // coverage gaps
```

## Pairing (see guide 08 P9): journal + trust-building gives you
accountable automation — promise before the run, ledger after.
