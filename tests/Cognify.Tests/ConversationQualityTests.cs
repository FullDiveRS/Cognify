using Cognify.Core;
using Cognify.Learning;
using Cognify.Reasoning;

namespace Cognify.Tests;

/// <summary>
/// Conversation-quality features: teaching one word its meaning
/// (mind.Train(word, meaning)), the corpus directive language
/// (#vocab / #dialog / #think / #say / #fact), the dialogue book that
/// retrieves trained replies at reply time — so a corpus-trained mind
/// answers "hello" / "hey how's it going" crisp and on-target — and the
/// greeting conversation arcs for the served model.
/// </summary>
public class ConversationQualityTests
{
    private static string WriteCorpus(string tmp, string content)
    {
        var path = Path.Combine(tmp, Path.GetRandomFileName() + ".txt");
        File.WriteAllText(path, content);
        return path;
    }

    private static Mind SmallMind() =>
        MindBuilder.Create("Conv")
            .WithMemory()
            .WithReasoning()
            .WithEmotions()
            .Build();

    // ---- mind.Train(word, meaning) ------------------------------------------

    [Fact]
    public void Train_Word_Meaning_Grows_Vocabulary_Knowledge_And_Dialogue()
    {
        var mind = SmallMind();
        var report = mind.Train("glorbo", "a shiny stone");

        Assert.Equal(1, report.WordsTaught);
        Assert.Equal("a shiny stone", mind.Meanings["glorbo"]);
        // The transformer's vocabulary grew: the word is never <unk> again.
        Assert.Contains("glorbo", mind.NeuralLanguageModel.ExportVocab());
        // The meaning became knowledge ("glorbo is a shiny stone").
        var fact = FactParser.Parse("glorbo is a shiny stone").First();
        Assert.True(mind.Knowledge?.Contains(fact) ?? false,
            "the taught meaning must land in the knowledge base");
        // The question arc became a retrieval exemplar.
        Assert.True(mind.Dialogues.Count > 0);
        var hit = mind.Dialogues.BestMatch("what does glorbo mean");
        Assert.NotNull(hit);
        Assert.Contains("glorbo is a shiny stone", hit!.Value.Reply);
    }

    [Fact]
    public void Train_Word_Meaning_Is_Idempotent_On_Repeats()
    {
        var mind = SmallMind();
        mind.Train("sun", "a bright star");
        var before = mind.NeuralLanguageModel.ParameterCount;
        mind.Train("sun", "a bright star");
        // Re-teaching the same word must NOT grow the embedding table again.
        Assert.Equal(before, mind.NeuralLanguageModel.ParameterCount);
        Assert.Equal("a bright star", mind.Meanings["sun"]);
    }

    // ---- corpus directives --------------------------------------------------

    [Fact]
    public void Corpus_Directives_Teach_Vocab_Dialogue_Sayings_And_Facts()
    {
        var mind = SmallMind();
        string corpus = """
            # the workshop corpus — comments stay comments
            #vocab honey = sweet
            #dialog hello | hello there
            #think what is mira | i recall mira | mira is a baker
            #say the sky is wide today
            #fact ducks swim in the pond
            plain corpus line about bread
            """;
        var report = mind.TrainAll(corpus.Split('\n'));

        Assert.Equal(1, report.WordsTaught);
        Assert.Equal(2, report.DialoguesTaught);
        // #say 1 + the taught word's "honey is sweet" line (sayable) + the
        // plain corpus line — taught words become speakable on purpose.
        Assert.Equal(3, report.SayingsAdded);
        Assert.Equal("sweet", mind.Meanings["honey"]);
        Assert.Contains("honey", mind.NeuralLanguageModel.ExportVocab());
        // #dialog + #think pairs, plus the taught word's Q/A arc.
        Assert.Equal(3, mind.Dialogues.Count);
        Assert.Contains(mind.Dialogues.All(), e => e.User == "hello" && e.Reply == "hello there");
        Assert.Contains(mind.Dialogues.All(), e => e.User == "what is mira" && e.Reply == "mira is a baker");
    }

    [Fact]
    public void TrainFile_Directives_Never_Sit_In_The_Validation_Split()
    {
        var mind = SmallMind();
        var path = WriteCorpus(Path.GetTempPath(), """
            #vocab alpha = first letter
            #dialog hi | hi there
            the cat sat on the mat
            the dog sat on the rug
            the cat ran to the mat
            the dog ran to the rug
            """);
        var report = mind.TrainFile(path, validationSplit: 0.34);

        // Both directives trained (they are commands, not held-out content).
        Assert.Equal(1, report.WordsTaught);
        Assert.Equal(1, report.DialoguesTaught);
        Assert.Equal(1, report.ValidationLines);   // only the plain-line pool splits
        Assert.Equal("first letter", mind.Meanings["alpha"]);
    }

    [Fact]
    public void Unknown_Hash_Lines_Stay_Comments()
    {
        var mind = SmallMind();
        var report = mind.TrainAll(["#todo write more lines", "#section intro"]);
        Assert.Equal(0, report.Lines);
        Assert.Equal(0, report.WordsTaught);
        Assert.Equal(0, report.DialoguesTaught);
    }

    // ---- dialogue book retrieval -------------------------------------------

    [Fact]
    public void Dialogue_Book_Matches_Fuzzy_Openers_But_Not_Unrelated_Text()
    {
        var book = new DialogueBook();
        book.Add("hey how's it going", "pretty great, ready for the day");
        book.Add("hello", "hello there");

        // Punctuation and apostrophes normalize away.
        Assert.Equal("pretty great, ready for the day", book.BestMatch("Hey! How's it going?")!.Value.Reply);
        Assert.Equal("hello there", book.BestMatch("hello")!.Value.Reply);
        // Unrelated text does not match.
        Assert.Null(book.BestMatch("explain quantum tunneling"));
        // Sub-threshold single-word overlap does not match either.
        Assert.Null(book.BestMatch("going forward we should reconsider"));
    }

    [Fact]
    public void ObserveDialogue_Lands_In_The_Book_And_Wins_The_Reply()
    {
        var mind = SmallMind();
        mind.ObserveDialogue("hey how's it going", null, "pretty great, ready for the day");
        mind.ObserveDialogue("hello", null, "hello there");

        var reply = mind.Ask("hello").Content;
        Assert.Contains("hello there", reply, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual("hello there", mind.Ask("explain quantum tunneling").Content.ToLowerInvariant());
    }

    // ---- greeting conversation arcs ------------------------------------------

    [Fact]
    public void Greeting_Arcs_Teach_Real_Conversational_Openings()
    {
        var prompts = EffortTrainingLines.ArcPrompts.Select(p => p.User).ToHashSet();
        Assert.Contains("hey how's it going", prompts);
        Assert.Contains("how are you", prompts);
        Assert.Contains("what is up", prompts);

        var arcs = EffortTrainingLines.GenerateArcs(repeatsPerLevel: 1);
        Assert.Contains(arcs, a => a.User == "hey how's it going" && a.Thought is null && a.Answer == "pretty great, ready for the day");
        Assert.Contains(arcs, a => a.User == "how are you" && a.Thought is not null);
    }
}
