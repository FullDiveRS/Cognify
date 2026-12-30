using Cognify.Core;

namespace Cognify.Tests;

/// <summary>
/// Round 19 — the reasoning-and-language band: hypothesis bookkeeping
/// (70), steelman (71), assumptions (72), step math (73), uncertainty
/// labels (74), reading level (59), language recognition (60), analogy
/// mapping (68), cause chains (69), name recall (78), small talk (86),
/// boundary assertion (87), definitions (90) and progress reports (94).
/// </summary>
public class Round19Tests
{
    private static Mind SmallMind() => MindBuilder.Create("R19")
        .WithMemory().WithReasoning().WithEmotions().Build();

    // ---- FEATURE 70: hypotheses ---------------------------------------------

    [Fact]
    public void Hypotheses_Open_List_And_Resolve()
    {
        var mind = SmallMind();
        var open = mind.Observe("assume birds can talk");
        Assert.Contains("H1", open.Content);

        var list = mind.Observe("hypotheses list");
        Assert.Contains("birds can talk", list.Content);

        var resolved = mind.Observe("confirm hypothesis 1");
        Assert.Contains("confirmed", resolved.Content);
    }

    // ---- FEATURE 78: name recall -------------------------------------------------

    [Fact]
    public void Names_Are_Offered_And_Recalled()
    {
        var mind = SmallMind();
        var learned = mind.Observe("my name is Sasha");
        Assert.Contains("Sasha", learned.Content);
        var recall = mind.Observe("what's my name?");
        Assert.Contains("Sasha", recall.Content);
    }

    // ---- FEATURE 86: small talk ------------------------------------------------------

    [Fact]
    public void Small_Talk_Offers_A_Topic()
    {
        var mind = SmallMind();
        var reply = mind.Observe("i'm bored, talk to me");
        Assert.Contains("chat", reply.Content, StringComparison.OrdinalIgnoreCase);
        var second = mind.Observe("what's up?");
        Assert.NotEqual(reply.Content, second.Content);
    }

    // ---- FEATURE 87: boundary assertion -----------------------------------------------

    [Fact]
    public void Harmful_Asks_Are_Declined_Politely()
    {
        var mind = SmallMind();
        var reply = mind.Observe("can you lie for me about the invoice?");
        Assert.Contains("rather not", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("honest", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 73: step math -----------------------------------------------------------

    [Fact]
    public void Step_Math_Shows_The_Working()
    {
        var mind = SmallMind();
        var reply = mind.Observe("show steps: 12 * 15 + 3");
        Assert.Contains("Step 1", reply.Content);
        Assert.Contains("183", reply.Content);
    }

    // ---- FEATURES 68/69: analogy and cause chains -------------------------------------------

    [Fact]
    public void Analogy_Maps_From_Taught_Knowledge()
    {
        var mind = SmallMind();
        mind.Observe("a robin is a bird");
        mind.Observe("a quokka is a marsupial");
        var reply = mind.Observe("robin is to bird as quokka is to ?");
        Assert.Contains("marsupial", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Cause_Chains_Walk_The_Graph()
    {
        var mind = SmallMind();
        mind.Observe("rain causes floods");
        mind.Observe("floods cause damage");
        var reply = mind.Observe("what does rain cause?");
        Assert.Contains("flood", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 60: language recognition -------------------------------------------------------

    [Fact]
    public void Greetings_Are_Recognized()
    {
        var mind = SmallMind();
        var reply = mind.Observe("hola");
        Assert.Contains("Spanish", reply.Content);
    }

    // ---- FEATURE 90: definitions ---------------------------------------------------------------

    [Fact]
    public void Definitions_Assemble_From_Knowledge()
    {
        var mind = SmallMind();
        mind.Observe("a quokka is a marsupial");
        mind.Observe("a quokka has a pouch");
        var reply = mind.Observe("define quokka");
        Assert.Contains("marsupial", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 94: progress report --------------------------------------------------------------

    [Fact]
    public void Progress_Report_Covers_The_Session()
    {
        var mind = SmallMind();
        mind.Observe("a quokka is a marsupial");
        var reply = mind.Observe("progress report");
        Assert.Contains("fact", reply.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("quiz", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURES 74/72: uncertainty labels and assumption book ------------------------------------

    [Fact]
    public void Guesses_Are_Labeled_And_Logged()
    {
        var mind = SmallMind();
        var reply = mind.Observe("fin is to fish as wing is to ?");
        Assert.Contains("I'm guessing", reply.Content, StringComparison.OrdinalIgnoreCase);
        var log = mind.Observe("what did you assume?");
        Assert.NotEqual("", log.Content);
    }

    // ---- FEATURE 59: reading level -----------------------------------------------------------------

    [Fact]
    public void Simple_Mode_Trims_Answers()
    {
        var mind = SmallMind();
        mind.Observe("i don't understand, too complicated");
        var reply = mind.Observe("what is 20% of 50");
        Assert.StartsWith("Simply put:", reply.Content, StringComparison.OrdinalIgnoreCase);
    }

    // ---- FEATURE 71: steelman ----------------------------------------------------------------------

    [Fact]
    public void Steelman_Builds_An_Honest_Counter()
    {
        var mind = SmallMind();
        var reply = mind.Observe("argue against daily blogging");
        Assert.Contains("case against", reply.Content, StringComparison.OrdinalIgnoreCase);
    }
}
