# Guide 03 — Core features, practically (C#)

Companion to [docs/03-features-core.md](../03-features-core.md).

## Personality + emotions + reasoning in one mind

```csharp
using Cognify.Core;

var mind = MindBuilder.Create("ada")
    .WithPersonality(p => p.Traits(openness: 0.9, extraversion: 0.7))
    .WithReasoning()
    .WithThinking()
    .Build();
Console.WriteLine(mind.DescribeSelf());
Console.WriteLine(mind.Process(Stimulus.Text("I am nervous about my exam")).Text);
```

## Thinking budgets and induction

```csharp
mind.SetThinkingBudget(ThinkingLevel.High, 220);   // more compute on hard turns
mind.SetInduction(true);                           // generalize from examples
```

## Goals that learn with the mind

```csharp
// with WithGoals() enabled, training advances goal progress
var reply = mind.TrainFile("geometry.txt");
```

## Reinforce good behavior explicitly

Self-learning grades replies from implied feedback; explicit
reinforcement is the fast path — see `mind.Reinforce(...)`.

## Modify a built mind (round 27)

```csharp
mind.Modify().SetTrait("Agreeableness", 0.8).AddGoal("be kinder").Apply();
```
