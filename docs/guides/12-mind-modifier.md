# Guide 12 — MindModifier: modify an existing mind (round 27, C#)

`MindBuilder` creates minds; `MindModifier` changes them afterwards —
add or remove modules, flip traits, inject or forget knowledge, retune
the transformer, or run any pluggable `IModifierModule`. Every change
reports exactly what it did; nothing is silently dropped.

## The facade

```csharp
using Cognify.Core;
using Cognify.Extensions;

var mind = MindBuilder.Create("v1").Build();

var mm = mind.Modify();                          // or new MindModifier(mind)
mm.SetTrait("Openness", 0.9)
  .Teach(new[] { "whales are mammals" })
  .AddModule(new GeometricReasoningModule());
Console.WriteLine(mm.Describe());                // the plan, numbered
var reports = mm.Apply();                        // one report line per mod
foreach (var r in reports) Console.WriteLine(r);
```

## Every built-in

```csharp
mm = mind.Modify();
mm.AddModule(new GeometricReasoningModule());    // attach (skips dupes)
mm.RemoveModule("geometry");                     // detach by module name
mm.SetTrait("Agreeableness", 0.8);               // big five only, clamped
mm.Teach(new[] { "a square is a rectangle" });   // instant knowledge
mm.Forget("pluto");                              // regex over KB facts
mm.TuneTransformer(new Dictionary<string, double> { ["learning_rate"] = 0.003 });
mm.AddGoal("master geometry");
reports = mm.Apply();
```

Honest reporting: unknown trait → `skipped: unknown trait ...`; nothing
to forget → `nothing matched /.../`; a raising modifier is caught and
reported as `FAILED:` — it never breaks the mind.

## Architecture changes are declared, not hidden

```csharp
mind.Modify().TuneTransformer(new Dictionary<string, double>
{
    ["dim"] = 128, ["learning_rate"] = 0.005,
}).Apply();
// retuned: Dim: 64 -> 128; ...; NOTE: architecture field(s) Dim need
// retrain-from-scratch to take full effect
```

The retune path goes through `TransformerLM.SetConfig(...)` and applies
to the NEXT training pass.

## Write your own modifier module

```csharp
using Cognify.Core;

public sealed class ResetMoodMod : IModifierModule
{
    public string Name => "reset_mood";
    public string Describe() => "reset the emotional state to neutral";
    public string Apply(Mind mind)
    {
        mind.EmotionalState?.Reset();            // your logic
        return "mood reset to neutral";
    }
}

var report = mind.Modify().Use(new ResetMoodMod()).Apply();
```

`Describe()` shows in the plan; `Apply(mind)` returns the report line.
The python twin is `cognify.modification.MindModifier` — same modules,
same report format.
