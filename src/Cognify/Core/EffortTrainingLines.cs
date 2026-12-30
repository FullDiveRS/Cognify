using System.Text;

namespace Cognify.Core;

/// <summary>
/// Generates chat-format training lines that teach the <c>effort &lt;level&gt;</c>
/// cue the exported chat template renders when a client passes
/// <c>reasoning_effort</c> (Unsloth Studio's effort selector). The word-level
/// tokenizer maps unseen words to <c>&lt;unk&gt;</c>, so a GGUF whose corpus
/// never contained "effort" or the level names will fragment the cue at
/// generation time — these lines put every rung (low, medium, high, xhigh,
/// max) into the vocabulary AND pair it with thoughts of increasing length,
/// so a mind trained on them actually answers differently per effort level.
/// Without this training the effort selector only changes the prompt text.
/// Feed the result through the language-model observation path exactly like
/// chat-format lines (<c>mind.LanguageModel.Observe(line)</c> plus
/// <c>mind.NeuralLanguageModel.Observe(line)</c>), interleaved with the rest
/// of the chat corpus, then run the deep training pass as usual.
/// </summary>
public static class EffortTrainingLines
{
    /// <summary>The effort rungs the cue can name, lowest→highest — the
    /// canonical llama.cpp / Unsloth scale minus <c>none</c> (Cognify's
    /// thinking ladder: low, medium, high, xhigh, max).</summary>
    public static IReadOnlyList<string> Levels { get; } =
        new[] { "low", "medium", "high", "xhigh", "max" };

    /// <summary>Neutral thought material, cycled and lengthened per effort
    /// level so higher effort produces visibly longer inner monologues. Each
    /// phrase is four words: at five rungs the longest thought is 20 tokens,
    /// so the SHORT rungs' arcs (with cue, markers and a short answer) still
    /// fit whole inside a 24-token training window — the ones whose
    /// think-close window can keep the user turn and discriminate the answer.
    /// The longest rungs' arcs exceed the window; training skips their
    /// user-less think-close windows (their answer choice transfers from the
    /// short arcs), so the marginal averaging that once drowned the answer
    /// bridge is gone.</summary>
    public static IReadOnlyList<string> ThoughtPool { get; } =
        new[]
        {
            "i weigh the words",
            "i recall the facts",
            "i consider what follows",
            "i check the reply",
            "i settle the answer",
        };

    /// <summary>Question→answer pairs the effort arcs are built from. Words
    /// come from the workshop chat corpus, so the answers are always inside a
    /// chat-trained vocabulary; answers stay ≤ 5 words so the arc fits a
    /// small training window whole. The GREETING prompts (from "hey how's it
    /// going" on) teach conversational openings the way people actually open
    /// a chat — the exact exchanges a corpus-trained mind must handle
    /// crisply — with answers short enough that even the longest effort arc
    /// stays inside a 24-token window.</summary>
    public static IReadOnlyList<(string User, string Answer)> ArcPrompts { get; } =
        new[]
        {
            ("hello", "hello there"),
            ("hi there", "hi, how can i help"),
            ("hey how's it going", "pretty great, ready for the day"),
            ("how are you", "i am doing well, thanks"),
            ("what is up", "not much, what is next"),
            ("good morning", "good morning"),
            ("good evening", "good evening to you too"),
            ("who is mira", "mira is a baker"),
            ("what does honey mean", "honey is sweet"),
            ("what is two plus two", "two plus two is four"),
            ("tell me about the market", "the market sells fruit"),
            ("where do ducks swim", "in the pond"),
            ("goodbye", "see you tomorrow"),
        };

    /// <summary>One structured dialogue turn for <see cref="GenerateArcs"/>:
    /// feed it to the observation path with
    /// <c>mind.ObserveDialogue(arc.User, arc.Thought, arc.Answer, arc.Effort)</c>
    /// (a null thought trains the direct-answer arc).</summary>
    public sealed record Arc(string User, string? Thought, string Answer, string? Effort);

    /// <summary>Generates STRUCTURED dialogue arcs — the chat shape the
    /// exported template and llama.cpp's reasoning protocol actually
    /// produce. Unlike <see cref="Generate"/>'s flat line pairs, each arc
    /// carries the user turn, the optional effort line, the
    /// <c>assistant thought</c> cue, a thought that grows with the effort
    /// level, and the ANSWER, all inside one contiguous training block:
    /// sampled windows can then cover the full arc, and the model learns to
    /// close the thought with the think-close marker before speaking the
    /// answer instead of stopping at the first sentence end. Every prompt
    /// also appears once with NO effort line (the plain cue llama-server
    /// sends when the client passes no reasoning_effort) and once as a
    /// direct-answer arc with no thought (the <c>enable_thinking=false</c>
    /// cue). Feed the result through
    /// <see cref="Mind.ObserveDialogue"/> (or the language models'
    /// dialogue path), interleaved with the rest of the chat corpus, then
    /// run the deep training pass as usual. Word mode only — the think
    /// markers are word-tokenizer specials.</summary>
    /// <param name="repeatsPerLevel">How many arc sets to emit per level
    /// (the thought text itself grows with the level; this repeats the
    /// pattern so the pairing sticks). Default 2.</param>
    public static IReadOnlyList<Arc> GenerateArcs(int repeatsPerLevel = 2)
    {
        var arcs = new List<Arc>(ArcPrompts.Count * (Levels.Count + 2) * Math.Max(1, repeatsPerLevel));
        for (int repeat = 0; repeat < Math.Max(1, repeatsPerLevel); repeat++)
        {
            for (int p = 0; p < ArcPrompts.Count; p++)
            {
                var (user, answer) = ArcPrompts[p];

                // The direct-answer arc: enable_thinking=false renders the
                // bare assistant cue, and the model must answer immediately.
                arcs.Add(new Arc(user, null, answer, null));

                // Plain arc, no effort line: the cue llama-server sends by
                // default (no reasoning_effort kwarg). The thought is the
                // FIXED first pool phrase — a cycled pool makes every
                // phrase-to-phrase transition ambiguous (sometimes another
                // phrase, sometimes the think-close marker), which reads as
                // "keep talking" to a tiny model and it never closes.
                arcs.Add(new Arc(user, ThoughtPool[0], answer, null));

                // Instant-close arc: thinking ENABLED (the template opens
                // <think>) but the thought is EMPTY — the model closes it
                // immediately and answers. This is the other half of the
                // thinking DECISION: easy turns do not pad the think block
                // with pool phrases, they close it right away. (Every other
                // prompt gets one; the effort arcs still teach long
                // deliberation when the cue asks for it.)
                if (p % 2 == 0)
                    arcs.Add(new Arc(user, "", answer, null));

                // One arc per effort rung: level i speaks the FIRST (i+1)
                // pool phrases in fixed order — higher effort means visibly
                // longer deliberation, and every phrase transition is
                // deterministic (a phrase is followed by exactly one thing:
                // the next phrase, or the think-close marker).
                for (int i = 0; i < Levels.Count; i++)
                {
                    var thought = new StringBuilder();
                    for (int s = 0; s <= i; s++)
                    {
                        if (s > 0) thought.Append(' ');
                        thought.Append(ThoughtPool[s]);
                    }
                    arcs.Add(new Arc(user, thought.ToString(), answer, Levels[i]));
                }
            }
        }
        return arcs;
    }

    /// <summary>Generates effort training lines: for every level, one
    /// <c>effort &lt;level&gt;</c> line followed by an
    /// <c>assistant thought …</c> line whose thought grows with the level
    /// (one pool sentence at low, five at max). The pair mirrors the
    /// rendered prompt exactly — the cue joins the effort line and the
    /// assistant cue with the <c>&lt;eos&gt;</c> boundary, and the training
    /// stream separates observed lines with the same boundary, so the model
    /// learns the effort prefix as the thing that selects the thought
    /// length. <paramref name="wordTokenizerMode"/> matches the mind's
    /// tokenizer: word mode renders the colon-less form its punctuation-
    /// stripped training expects; byte mode keeps the colons. Pass the
    /// result to the observation path of every mind you intend to export
    /// with a working effort selector.</summary>
    /// <param name="wordTokenizerMode">true for word-tokenizer minds (the
    /// default), false for byte-level minds.</param>
    /// <param name="repeatsPerLevel">How many training pairs to emit per
    /// level (the thought text itself grows with the level; this repeats the
    /// pattern so the pairing sticks). Default 2.</param>
    public static IReadOnlyList<string> Generate(bool wordTokenizerMode = true,
        int repeatsPerLevel = 2)
    {
        var lines = new List<string>(Levels.Count * repeatsPerLevel * 2);
        string sep = wordTokenizerMode ? " " : ": ";
        for (int repeat = 0; repeat < Math.Max(1, repeatsPerLevel); repeat++)
        {
            for (int i = 0; i < Levels.Count; i++)
            {
                // The thought grows with the rung: level i speaks (i+1)
                // pool sentences, so the model can learn "higher effort,
                // longer deliberation" from the pairing alone.
                var thought = new StringBuilder();
                for (int s = 0; s <= i; s++)
                {
                    if (s > 0) thought.Append(' ');
                    thought.Append(ThoughtPool[(s + repeat + i) % ThoughtPool.Count]);
                }
                lines.Add("effort" + sep + Levels[i]);
                lines.Add("assistant" + sep + "thought" + sep + thought);
            }
        }
        return lines;
    }
}
