# Guide 09 — Geometric reasoning (round 27, C#)

Exact computed answers for shape and measure questions — the module
computes, it never guesses. Companion chapter: none in docs/ yet; this
guide is the reference.

## Enable it

```csharp
using Cognify.Core;

var mind = MindBuilder.Create("geo").WithGeometry().Build();
```

Or attach it to an existing mind with the modifier (guide 12):

```csharp
using Cognify.Extensions;

mind.Modify().AddModule(new GeometricReasoningModule()).Apply();
```

## What it answers (exactly)

```csharp
using Cognify.Extensions;

var sols = GeometricReasoningModule.Solve("what is the area of a circle with radius 3?");
// circle area = pi * r^2 = 28.274333 (r=3)

GeometricReasoningModule.Solve("legs of 3 and 4, find the hypotenuse");
// hypotenuse = sqrt(a^2+b^2) = 5

GeometricReasoningModule.Solve("distance between (0, 0) and (3, 4)");
GeometricReasoningModule.Solve("interior angle sum of a 6-sided polygon");
// interior angle sum = (n-2)*180 = 720 degrees; each angle 120 degrees
GeometricReasoningModule.Solve("triangle with sides 3 4 5, what is the area");
// triangle area (Heron, sides 3,4,5) = 6
GeometricReasoningModule.Solve("volume of a cylinder with radius 2 height 5");
```

Covered: circle area/circumference, rectangle & square area/perimeter,
triangle area (base+height and Heron), Pythagorean hypotenuse,
coordinate distance, interior-angle sums, regular-polygon angles, box /
sphere / cylinder volumes.

## Through the cognitive cycle

With `WithGeometry()` enabled, a geometry question in a stimulus gets
`context.Bag["geometry.solutions"]` filled and a `ResponseDraft` with
the exact numbers — the composer quotes them.

## Design notes

- Deterministic: same text → same numbers, offline, no model calls.
- Extend by adding regexes + a solver line in `Solve()` — the python
  twin (`GeometricReasoningCapability`) mirrors it.
