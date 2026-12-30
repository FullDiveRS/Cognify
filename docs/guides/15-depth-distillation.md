# 15. Depth Distillation

Round 31. The loop transformer runs ONE weight-tied block stack
`cfg.loop` times per pass — depth is compute you can dial at runtime.
Depth distillation compresses that dial: the deep stack (teacher,
loop=4) teaches the shallow stack (student, loop=2) to reach the same
decisions in fewer applications, and the model STAYS at the cheap
depth. This works precisely because depth is a runtime property of one
tied architecture — nothing is re-trained from scratch; the deep run
simply becomes the label source.

## How it runs

1. **Teacher labels**: the model runs at `teacher_loop` and greedily
   continues contexts sampled from its own observed corpus — synthetic
   sentences that carry the teacher's decisions.
2. **Student fine-tune**: the SAME weights train at `student_loop` on
   those teacher sentences only (never the raw corpus — that would
   pull the shallow pass away from the teacher; both implementations
   restore the model's own corpus afterwards).
3. **Honest parity**: top-1 agreement with the teacher and the
   probability the student gives the teacher's choice, measured before
   and after. A run only counts as improved when BOTH move the right
   way; the report says "no gain" otherwise.

```python
from cognify.learning.distillation import distill_depth
report = distill_depth(mind.neural_language_model,
                       teacher_loop=4, student_loop=2, epochs=2, seed=1)
# agreement 1.00->1.00, prob 0.40->0.86 (improved); cfg.loop == 2 now
```

```csharp
var report = new DepthDistiller(model, corpus, 4, 2).Distill(2);
mind.Modify().WithDepthDistillation(corpus, 4, 2, 2).Apply();
```

The modifier hook is the round-30 surface:
`mind.modify().with_depth_distillation(teacher_loop=4,
student_loop=2)` queues it like any other change; `build()` applies.
The distilled depth persists (python `to_dict`/`load_dict` — note the
loading model must be built at the distilled loop, since architecture
must match; C# `SetConfig` swap keeps the weights).

One C# difference, by design: python's distiller reads the model's own
observation buffer; the C# distiller takes the corpus explicitly (the
C# buffer has no public read API). The modifier hook passes it through.

## Tests

8 python + 5 C# tests: depth validation (teacher must exceed student,
both within 1..8), parity improvement on the teacher's choice, the
model staying at the student loop, buffer restoration, distilled-depth
persistence, and the modifier describe/apply/named-routing paths.
