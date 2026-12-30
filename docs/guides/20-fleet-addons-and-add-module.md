# Guide 20 — the fleet is an addon, Add(ModuleName) on a .gguf, and WithDepthDistillation

Round 36. Three moves, mirrored byte-for-byte in C# and Python:

1. **The fleet (50 micro-modules) left the core MindBuilder.** The
   `with_rhyme_book()` family — and every other fleet module, from
   `with_language_book` through `with_rock_paper_scissors` — now lives in
   the OPTIONAL addons package/assembly, behind an addons MindBuilder.
   Core minds build fleet-free and honest.
2. **Anything that modifies an existing .gguf model file can Add a
   module.** `MindModifier.AddThinking(...)` (with the ceiling and
   stuff), `AddReasoning`, `AddToolCalling`, `AddMemory`, `AddEmotions`,
   `AddPersonality`, `AddGoals`, `AddLearning`, `AddKnowledge` and the
   generic `AddModule(name)` write the exporter's exact `cognify.*`
   metadata dialect onto the bound file.
3. **Depth distillation became a main MindBuilder module**
   (`WithDepthDistillation` / `with_depth_distillation`), and the
   MindModifier surface is now called `AddDepthDistillation` /
   `add_depth_distillation` (the old `With*` spelling stays as a legacy
   alias).

C# home of guide 20 (python twin:
`CognifyPy/docs/guides/20-fleet-addons-and-add-module.md`, snake_case
names); the tests are twins too:
`tests/Cognify.Tests/Round36Tests.cs` /
`tests/test_round36_fleet_addon_and_add_module.py`.

---

## 1. The fleet is an addon now

The fleet was round 22's gift: fifty micro-modules (rhymes, capitals,
morse, dice, notes, riddles…) attached through core `MindBuilder` with_*
methods. But the fleet is optional — and the core builder should carry
only the majors. Round 36 moved the whole surface out:

- **Python**: the module classes live in `cognify_addons/fleet/`
  (`fleet_base.py`, `fleet_text.py`, `fleet_calc.py`, `fleet_fun.py`,
  `fleet.py` — the catalog), and the with_* surface lives on
  `cognify_addons.FleetMindBuilder` (a `MindBuilder` subclass).
- **C#**: the module classes live in `src/Cognify.Extension.Addons/Fleet/`
  (`Fleet.cs`, `FleetText.cs`, `FleetCalc.cs`, `FleetFun.cs`, namespace
  `Cognify.Fleet`, kept from round 22), and the surface lives on
  `Cognify.Extension.Addons.FleetMindBuilder` — a wrapper around the core
  `MindBuilder` with pass-throughs for the majors (plus the full core
  surface via `.Core`).

Core keeps only the CONTRACT (`cognify/core/mind.py`'s duck-typed
`_fleet` list / `src/Cognify/Core/FleetContract.cs`: `IMicroFleetModule`
+ `MindFleet`), so a mind built without the addons is complete and honest:
`fleet_size() == 0` / `mind.Fleet.Count == 0`, the band never consults
the fleet, and `StatsSnapshot()["fleet_modules"]` is 0.

```python
# python (CognifyPy)
from cognify_addons import FleetMindBuilder

mind = (FleetMindBuilder("fleet")
        .with_memory().with_reasoning().with_emotions()
        .with_rhyme_book().with_language_book().with_coin_flipper()
        .build())
mind.fleet_size()               # 3
mind.observe("rhyme with cat")  # "hat, mat, sat, bat rhyme with cat."

# the core builder no longer knows the fleet exists:
from cognify import MindBuilder
core = MindBuilder("core").with_memory().build()
core.fleet_size()               # 0
```

```csharp
// C#
using Cognify.Extension.Addons;

var mind = FleetMindBuilder.Create("fleet")
    .Describe("party tricks")
    .WithMemory().WithReasoning().WithEmotions()
    .WithRhymeBook().WithLanguageBook().WithCoinFlipper()
    .Build();
mind.Fleet.Count;   // 3
mind.Observe("rhyme with cat");   // "...hat..."

// the core builder builds fleet-free minds:
var core = MindBuilder.Create("core").WithMemory().Build();
core.Fleet.Count;   // 0
```

`FleetMindBuilder` chains every core method it wraps — `Describe`,
`WithReasoning`, `WithThinking`, `WithCognitiveLevel`, `WithMemory`,
`WithEmotions`, `WithGoals`, `WithPersonality`, `WithSelfLearning`,
`WithTransformer`, `WithDepthDistillation`, `WithGender`, `WithTools`,
`WithGgufModel`, `WithPersistence`, `Without` — and `Build()` attaches
the collected fleet at the exact moment the addons touch the core mind.
The fifty modules themselves are unchanged (same classes, same triggers,
same honest fallbacks); only their ADDRESS changed.

## 2. Add(ModuleName): capability injection into an existing .gguf

Round 35 gave MindModifier two modify options: mind edits (option 1) and
an existing .gguf model file (option 2, `ForGguf` / `bind_gguf`). Round 36
gives option 2 the Add(ModuleName) family: every Add* queues a
`CapabilityTagModule` / `CapabilityTagMod` that writes `cognify.*`
metadata keys onto the modified file — the SAME key dialect the GGUF
exporter writes (`cognify.thinking.enabled`, `cognify.thinking.level`,
`cognify.thinking.ceiling`, `cognify.thinking.budget`, `cognify.modules.added`,
…), so a serving stack that reads cognify.* metadata gets one contract
whether the file was exported from a mind or modified by MindModifier.
Honest by construction: metadata surgery tags what the file CARRIES; no
weights are invented. Each Add* requires a bound model file and says so
honestly otherwise.

```python
# python
from cognify.core.modification import MindModifier

mm = MindModifier.for_gguf("model.gguf", "model.modified.safetensors")
mm.add_thinking(level="high", ceiling="only3")     # the ceiling and stuff
mm.add_tool_calling()                              # mindbuilder-style tools
mm.add_memory().add_personality("openness", 0.9).add_goals("learn daily")
mm.add_learning(0.2).add_knowledge("whales are mammals")
mm.add_module("reasoning")                         # generic form by name
mm.apply()
```

```csharp
// C#
var mm = MindModifier.ForGguf("model.gguf", "model.modified.safetensors");
mm.AddThinking(ThinkingLevel.High, ThinkingCeiling.Only3)
  .AddToolCalling()
  .AddMemory().AddPersonality("Openness", 0.9).AddGoals("learn daily")
  .AddLearning(0.2).AddKnowledge("whales are mammals")
  .AddModule("reasoning")
  .Apply();
```

What lands in the saved file's metadata (read it back with
`SafeTensorFile` / `cognify.modelmod.io.SafeTensorFile`):

| key | value |
| --- | --- |
| `cognify.thinking.enabled` | `true` |
| `cognify.thinking.level` | `high` (the llama.cpp effort ladder) |
| `cognify.thinking.ceiling` | `only3` |
| `cognify.thinking.budget` | `200` (the level's default ladder) |
| `cognify.tool_calling.enabled` / `.tool` / `.format` / `.operations` | the mindbuilder tool spec |
| `cognify.<module>.enabled` | `true` for every Add* |
| `cognify.modules.added` | csv of every module added by Add* |

`AddToolCalling` is the "mindbuilder-like tool calling" injection: the
metadata carries the tool name (`mindbuilder`), the call format
(`@mindbuilder(operation=...)`) and the operation menu (trait / teach /
forget / goal / gguf scale|quantize|cast), so a serving stack can offer
the modified model the same tool surface a built mind gets (round 35).

The generic `AddModule(name)` accepts thinking, reasoning, memory,
emotions, learning, tool_calling/tools/tool_use; `personality`, `goals`
and `knowledge` need their arguments (`AddPersonality(trait, value)`,
`AddGoals(...)`, `AddKnowledge(...)`) and say so; anything else is an
honest error listing what exists. Without a bound model file, every Add*
fails fast with the bind-it-first message.

## 3. WithDepthDistillation on the main MindBuilder

Round 31 shipped depth distillation as a MindModifier modification. It
is now a MAIN MindBuilder module too — the mind is BORN at the cheap
depth and distilled in the same build:

```python
mind = (MindBuilder("Distilled")
        .with_depth_distillation(
            corpus=["the sky is blue today",
                    "the grass is green outside"],
            teacher_loop=3, student_loop=1, epochs=1)
        .build())
mind.depth_distillation_report   # "distillation: loop 3->1, agreement ..."
mind.neural_language_model.cfg.loop   # 1 — the distilled depth
```

```csharp
var mind = MindBuilder.Create("Distilled")
    .WithDepthDistillation(
        new[] { "the sky is blue today", "the grass is green outside" },
        teacherLoop: 3, studentLoop: 1, epochs: 1)
    .Build();
mind.DepthDistillationReport;   // "distillation: loop 3->1, ..."
mind.NeuralLanguageModel.Config.Loop;   // 1
```

Mechanics (both languages, identical to the round-31 distiller):

- the transformer config's `loop` is set to the STUDENT depth at
  build-config time — the cheap depth is the point;
- after `Build()`, the teacher pass labels the corpus (greedy
  continuations at the deep depth), the weight-tied stack fine-tunes on
  the teacher's sentences only, parity is reported before/after, and the
  model STAYS at the student loop;
- `corpus=None` / `null` falls back to the mind's own phrase pool; an
  empty pool SKIPS the pass honestly — the report says so instead of
  pretending;
- invalid ladders (teacher <= student, loops outside 1..8) throw at
  queue time.

On MindModifier the same pass is now `add_depth_distillation(...)` /
`AddDepthDistillation(corpus, teacherLoop, studentLoop, epochs)` — the
round-36 name for the Add* family — with the old
`with_depth_distillation` / `WithDepthDistillation` kept as honest
legacy aliases.

## 4. Round-33 drift fixed while here

`WithAllModules` / `with_all_modules` had silently stopped enabling
`human_skills` when the round-33 split made it registry-routed — one
module missing from the "everything" batch on both sides. It rides the
batch again (and the C# `ExportTests.Without_removes_previously_enabled_capabilities`
count is green again).
