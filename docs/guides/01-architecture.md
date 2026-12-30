# Guide 01 — How a Mind works, practically (C#)

Companion to [docs/01-architecture.md](../01-architecture.md).

## Build a mind with everything on

```csharp
using Cognify.Core;

var mind = MindBuilder.Create("nova").WithAllModules().Build();
Console.WriteLine(mind.DescribeSelf());
```

## Run one cognitive cycle

```csharp
var reply = mind.Process(Stimulus.Text("hello, what can you do?"));
Console.WriteLine(reply.Text);
```

Each cycle is perceive → recall → feel → compose → act → learn.
`mind.Tick()` runs background housekeeping (memory decay, emotional
decay).

## Ask questions and teach facts

```csharp
mind.Teach("whales are mammals");      // knowledge base, instant
var answer = mind.Ask("are whales mammals?");
Console.WriteLine(answer.Text);
```

## Inspect what the mind is made of

```csharp
foreach (var mod in mind.Modules)
    Console.WriteLine(mod.Name);
Console.WriteLine(mind.Personality!.Describe());
```

## Modify an existing mind instead of rebuilding

```csharp
var reports = mind.Modify().SetTrait("Openness", 0.9).Apply();
```

See guide 12 for the full modifier toolkit.
