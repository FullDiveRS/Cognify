# Guide 07 — The twenty human-like skill modules, practically (C#)

Companion to [docs/07-features-human-skills.md](../07-features-human-skills.md).

## Enable and reach the pack

```csharp
using Cognify.Core;
using Cognify.Skills;

var mind = MindBuilder.Create("hs").WithHumanSkills().Build();
var pack = mind.Skills.Pack;             // PascalCase modules
```

## Reading people (Empathy + TheoryOfMind + CommonSense)

```csharp
var mood = pack.Empathy.ReadMood("it STILL fails!!");
Console.WriteLine(mood);                          // frustrated + the cue
Console.WriteLine(pack.Empathy.ValidateThenHelp("it STILL fails!!", "let's add a log line"));
pack.TheoryOfMind.Classify("how do I sort this?"); // how → steps
pack.CommonSense.Check("the sun rises in the west");
```

## Judging and deciding

```csharp
var guess = pack.Intuition.QuickGuess("how many hours in a week?");
if (guess.Escalate)                               // low confidence or risky
    pack.Deliberation.Steelman("answer with 168");
pack.Wisdom.SecondOrder("skip the tests this once");
pack.Negotiation.InterestsVsPositions("lower the price");
```

## Speaking and teaching

```csharp
pack.Diplomacy.Soften("this code is wrong");
pack.Mentor.HintLadder("binary search");
pack.Storytelling.AsStory("how garbage collection works");
pack.Humor.Pun("coffee");
pack.Manners.Register("email to your manager");
```

## Working with yourself

```csharp
pack.SelfCare.CheckLoad(cyclesToday: 40);
pack.Boundaries.CheckScope("also deploy it");
pack.TrustBuilding.Promise("fix the bug by Friday");
pack.Habits.Streak("morning review");
pack.Coaching.CheckIn();
```

## Extend, don't fork

Each module keeps its knowledge in small tables (cues, priors, puns,
soften pairs) — add rows for your domain; the logic stays stable and
the tests keep passing.
