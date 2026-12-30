namespace Cognify.Fleet;

/// <summary>
/// ROUND 22 — fleet modules 39-50: stateful companions (notes, list,
/// pronouns, riddles, number guess, nicknames) and fun with a
/// deterministic rotation instead of a random source (mirror of
/// fleet_fun.py).
/// </summary>
public class FleetNotesModule : MicroModule
{
    public override string Name => "note-keeper";
    private List<string> Notes(Cognify.Core.Mind mind)
    {
        if (mind.FleetState.TryGetValue("notes", out var v) && v is List<string> list) return list;
        var fresh = new List<string>();
        mind.FleetState["notes"] = fresh;
        return fresh;
    }
    public override bool Matches(string low) =>
        low.Contains("note to self") || low.Contains("my notes");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        if (low.Contains("note to self"))
        {
            var payload = FleetUtil.After(low, "note to self:") ?? FleetUtil.After(low, "note to self ");
            if (payload is null)
                return "Add a colon - 'note to self: buy milk' - and I will keep it.";
            var notes = Notes(mind);
            notes.Add(payload.Trim(" .?!".ToCharArray()));
            return $"Noted - that is {notes.Count} note(s) on file.";
        }
        var notes2 = Notes(mind);
        if (notes2.Count == 0)
            return "Your note list is empty - try 'note to self: buy milk'.";
        var shown = string.Join("; ", notes2.Select((n, i) => $"{i + 1}) {n}"));
        return $"Your notes: {shown}.";
    }
}

public class FleetListModule : MicroModule
{
    public override string Name => "list-book";
    private List<string> Items(Cognify.Core.Mind mind)
    {
        if (mind.FleetState.TryGetValue("list", out var v) && v is List<string> list) return list;
        var fresh = new List<string>();
        mind.FleetState["list"] = fresh;
        return fresh;
    }
    public override bool Matches(string low) => low.Contains("my list");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var items = Items(mind);
        if (low.Contains("add") && low.Contains(" to my list"))
        {
            var payload = FleetUtil.After(low, "add ");
            if (payload is null) return null;
            var item = payload.Split(" to my list")[0].Trim(" .?!".ToCharArray());
            if (item.Length == 0) return null;
            items.Add(item);
            return $"Added {item} - {items.Count} item(s) on your list.";
        }
        if (low.Contains("remove") && low.Contains(" from my list"))
        {
            var payload = FleetUtil.After(low, "remove ");
            if (payload is null) return null;
            var item = payload.Split(" from my list")[0].Trim(" .?!".ToCharArray());
            if (items.Remove(item)) return $"Removed {item} - {items.Count} left.";
            return $"{item} was not on your list.";
        }
        if (low.Contains("clear"))
        {
            mind.FleetState["list"] = new List<string>();
            return "List cleared.";
        }
        if (low.Contains("show") || low.Contains("what is on") || low.Contains("what's on"))
            return items.Count == 0
                ? "Your list is empty - add something with 'add milk to my list'."
                : "Your list: " + string.Join(", ", items) + ".";
        return null;
    }
}

public class FleetPronounModule : MicroModule
{
    public override string Name => "pronoun-book";
    public override bool Matches(string low) => low.Contains("pronouns");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        if (low.Contains("my pronouns are") || low.Contains("use the pronouns"))
        {
            var marker = low.Contains("my pronouns are ") ? "my pronouns are " : "use the pronouns ";
            var payload = FleetUtil.After(low, marker);
            if (payload is null) return null;
            var pronouns = payload.Trim(" .?!".ToCharArray());
            mind.FleetState["pronouns"] = pronouns;
            return $"Got it - I will use {pronouns} for you.";
        }
        if (low.Contains("what are my pronouns") || low.Contains("which pronouns"))
            return mind.FleetState.TryGetValue("pronouns", out var v)
                ? $"You use {v}."
                : "I don't know your pronouns yet - tell me with 'my pronouns are they/them'.";
        return null;
    }
}

public class FleetRiddleModule : MicroModule
{
    public override string Name => "riddle-book";
    private static readonly (string Q, string A)[] Riddles =
    {
        ("What has keys but can't open locks?", "A piano"),
        ("What gets wetter the more it dries?", "A towel"),
        ("What has a head and a tail but no body?", "A coin"),
        ("What has hands but cannot clap?", "A clock"),
        ("What goes up but never comes down?", "Your age"),
    };
    private (string Q, string A)? Pending(Cognify.Core.Mind mind) =>
        mind.FleetState.TryGetValue("riddle", out var v) && v is string[] pair
            ? (pair[0], pair[1]) : null;
    public override bool Matches(string low) => low.Contains("riddle");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var pending = Pending(mind);
        if (low.Contains("answer") || low.Contains("give up"))
        {
            if (pending is null)
                return "No riddle in play yet - ask me for one.";
            mind.FleetState["riddle"] = "";
            return $"{pending.Value.A} - that is the answer to '{pending.Value.Q}'";
        }
        if (low.Contains("tell me a riddle") || low.Contains("another riddle") ||
            low.Trim().Equals("riddle", StringComparison.Ordinal))
        {
            var q = FleetUtil.Rotate(mind, "riddle#i", Riddles.Select(r => r.Q).ToArray());
            var a = Riddles.First(r => r.Q == q).A;
            mind.FleetState["riddle"] = new[] { q, a };
            return $"{q} ... say 'answer' when you give up.";
        }
        if (pending is not null && low.Contains("?"))
        {
            if (low.Trim(" .?!".ToCharArray()).Equals(pending.Value.A, StringComparison.OrdinalIgnoreCase))
            {
                mind.FleetState["riddle"] = "";
                return $"{pending.Value.A} - exactly right!";
            }
            return "Not it - say 'answer' if you want the solution.";
        }
        return null;
    }
}

public class FleetNumberGuessModule : MicroModule
{
    public override string Name => "number-guess";
    private static readonly int[] Targets = { 42, 17, 81, 7, 96, 33 };
    private Dictionary<string, object>? State(Cognify.Core.Mind mind) =>
        mind.FleetState.TryGetValue("guess", out var v) && v is Dictionary<string, object> d && d.Count > 0 ? d : null;
    private static bool LooksLikeNumber(string low) =>
        System.Text.RegularExpressions.Regex.IsMatch(low, @"\b\d{1,3}\b");
    public override bool Matches(string low) =>
        low.Contains("number guess") || low.Contains("guessing game") ||
        low.Contains("give up") || LooksLikeNumber(low);
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var low = raw.ToLowerInvariant();
        var state = State(mind);
        if (low.Contains("number guess") || low.Contains("guessing game"))
        {
            if (low.Contains("rules") || low.Contains("how"))
                return "I think of a number from 1 to 100; you guess, I say higher or lower. Say 'give up' to stop.";
            var target = Targets[FleetUtil.RotateInt(mind, "guess#i", Targets.Length)];
            mind.FleetState["guess"] = new Dictionary<string, object> { ["target"] = target, ["tries"] = 0 };
            return "I thought of a number between 1 and 100 - take a guess!";
        }
        if (state is null)
            return null; // a bare number with no round in play — pass it on
        if (low.Contains("give up"))
        {
            mind.FleetState["guess"] = new Dictionary<string, object>();
            return $"It was {state["target"]} - better luck next round.";
        }
        var match = System.Text.RegularExpressions.Regex.Match(low, @"\d{1,3}");
        if (!match.Success) return null;
        var tries = (int)state["tries"] + 1;
        state["tries"] = tries;
        var n = int.Parse(match.Value);
        if (n == (int)state["target"])
        {
            mind.FleetState["guess"] = new Dictionary<string, object>();
            return $"{n} - got it, in {tries} guess(es)!";
        }
        return n < (int)state["target"]
            ? $"{n} is too low - go higher."
            : $"{n} is too high - come down.";
    }
}

public class FleetNicknameModule : MicroModule
{
    public override string Name => "nickname-forge";
    private static readonly Dictionary<string, string> Nicknames = new()
    {
        ["alexandra"] = "Lexi", ["benjamin"] = "Benji", ["elizabeth"] = "Liz",
        ["frederick"] = "Freddie", ["katherine"] = "Kate", ["william"] = "Will",
        ["theodore"] = "Theo", ["penelope"] = "Penny",
    };
    public override bool Matches(string low) => low.Contains("nickname for");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var name = FleetUtil.After(raw.ToLowerInvariant(), "nickname for ");
        if (name is null) return null;
        name = char.ToUpperInvariant(name.Trim(" .?!".ToCharArray())[0]) +
               name.Trim(" .?!".ToCharArray())[1..];
        var got = Nicknames.GetValueOrDefault(name.ToLowerInvariant());
        if (got is not null) return $"{name}? Friends call them {got}.";
        if (name.Length >= 4) return $"{name}? How about {name[..3]}ie.";
        return FleetUtil.Honest($"a nickname for '{name}'");
    }
}

public class FleetJokeModule : MicroModule
{
    public override string Name => "joke-book";
    private static readonly string[] Jokes =
    {
        "Why did the scarecrow win an award? He was outstanding in his field.",
        "Why don't skeletons fight each other? They don't have the guts.",
        "What do you call a bear with no teeth? A gummy bear.",
        "Why did the bicycle fall over? It was two-tired.",
        "What do you call cheese that isn't yours? Nacho cheese.",
        "Why can't your nose be 12 inches long? Then it would be a foot.",
    };
    public override bool Matches(string low) => low.Contains("joke");
    public override string? Reply(string raw, Cognify.Core.Mind mind) =>
        FleetUtil.Rotate(mind, "joke#i", Jokes);
}

public class FleetPunModule : MicroModule
{
    public override string Name => "pun-book";
    private static readonly Dictionary<string, string> Puns = new()
    {
        ["time"] = "Clocks are too wound up to relax - they really need to unwind.",
        ["fish"] = "Fish are the best listeners - they never close their mouths.",
        ["bread"] = "Bread bakers rise to every occasion, they knead the work.",
        ["cats"] = "Cats refuse to deal with mice - they consider it beneath them.",
        ["coffee"] = "Coffee has a latte problems but it keeps things brewing.",
        ["space"] = "Space is not so far out after all - it has its own atmosphere.",
    };
    public override bool Matches(string low) =>
        low.Contains("pun about") || low.Trim().Equals("make a pun", StringComparison.Ordinal);
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var topic = FleetUtil.After(raw.ToLowerInvariant(), "pun about ");
        if (topic is null)
            return FleetUtil.Rotate(mind, "pun#i", Puns.Values.ToArray());
        var got = Puns.GetValueOrDefault(topic.Trim(" .?!".ToCharArray()));
        return got ?? FleetUtil.Honest($"a pun about '{topic.Trim()}'");
    }
}

public class FleetMagic8Module : MicroModule
{
    public override string Name => "magic-8ball";
    private static readonly string[] Answers =
    {
        "It is certain.", "Signs point to yes.", "Reply hazy - ask again.",
        "Don't count on it.", "Absolutely.", "Ask again later.",
        "My sources say no.", "Outlook good.",
    };
    public override bool Matches(string low) =>
        low.Contains("magic 8") || low.Contains("8 ball");
    public override string? Reply(string raw, Cognify.Core.Mind mind) =>
        "The 8 ball says: " + FleetUtil.Rotate(mind, "8ball#i", Answers);
}

public class FleetDiceModule : MicroModule
{
    public override string Name => "dice-roller";
    private static readonly int[] Sequence = { 5, 2, 6, 1, 4, 3 };
    public override bool Matches(string low) =>
        low.Contains("roll") && low.Contains("dice");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var payload = FleetUtil.After(raw.ToLowerInvariant(), "roll ");
        var count = 1;
        if (payload is not null)
        {
            var first = payload.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            var n = first is null ? null : FleetUtil.CountWord(first.Trim(" .?!".ToCharArray()));
            if (n is not null) count = n.Value;
        }
        var rolls = new List<int>();
        for (var i = 0; i < count; i++)
            rolls.Add(Sequence[FleetUtil.RotateInt(mind, "dice#i", Sequence.Length)]);
        if (count == 1) return $"I rolled a {rolls[0]}.";
        return $"{count} dice: {string.Join(", ", rolls)} - total {rolls.Sum()}.";
    }
}

public class FleetCoinModule : MicroModule
{
    public override string Name => "coin-flipper";
    private static readonly string[] Flips = { "heads", "tails" };
    public override bool Matches(string low) =>
        low.Contains("flip") && low.Contains("coin");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var payload = FleetUtil.After(raw.ToLowerInvariant(), "flip ");
        var count = 1;
        if (payload is not null)
        {
            var first = payload.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            if (first.All(char.IsDigit) && first.Length > 0) count = Math.Min(10, int.Parse(first));
        }
        var results = new List<string>();
        for (var i = 0; i < count; i++)
            results.Add(Flips[FleetUtil.RotateInt(mind, "coin#i", 2)]);
        if (count == 1) return $"It landed {results[0]}.";
        var heads = results.Count(r => r == "heads");
        return $"{count} flips: {heads} heads, {count - heads} tails.";
    }
}

public class FleetRpsModule : MicroModule
{
    public override string Name => "rock-paper-scissors";
    private static readonly string[] Opponent =
        { "paper", "scissors", "rock", "paper", "rock", "scissors" };
    public override bool Matches(string low) => low.Contains("rock paper scissors");
    public override string? Reply(string raw, Cognify.Core.Mind mind)
    {
        var mine = FleetUtil.Rotate(mind, "rps#i", Opponent);
        var low = raw.ToLowerInvariant();
        var payload = low.Split("rock paper scissors").Last().Trim(" .?!".ToCharArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (payload.Length == 0)
            return "Rock, paper or scissors? Say 'rock paper scissors rock' and I will play my hand.";
        var theirs = payload[0];
        if (theirs is not ("rock" or "paper" or "scissors"))
            return "That hand does not exist - rock, paper or scissors?";
        if (mine == theirs) return $"I played {mine} too - a draw!";
        var beats = new Dictionary<string, string>
        { ["rock"] = "scissors", ["paper"] = "rock", ["scissors"] = "paper" };
        return beats[mine] == theirs
            ? $"I played {mine} - {mine} beats {theirs}, I win this one!"
            : $"I played {mine} - {theirs} beats {mine}, that round is yours.";
    }
}
