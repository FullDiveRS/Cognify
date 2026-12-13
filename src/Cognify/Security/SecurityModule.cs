using System.Text.RegularExpressions;
using Cognify.Core;

namespace Cognify.Security;

/// <summary>
/// Cyber security — DEFENSIVE audit tooling: vulnerability patterns in code,
/// password strength, and log anomaly screening. This module reviews code or
/// logs you already have, flags risky patterns with a fix for each, scores
/// password strength, and summarizes suspicious activity in auth-style logs.
/// It does not attack, exploit, bypass or evade anything.
/// </summary>
public sealed class SecurityModule : CognitiveModuleBase
{
    private static readonly Regex Triggers = new(
        @"\b(audit|security|vulnerab\w*|secure|sanitize|password strength|passwords?|credentials?|secrets?|log analysis|suspicious|brute ?force)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly (string Id, string Severity, Regex Pattern, string Message, string Fix)[] CodeRules =
    [
        ("SQLI-CONCAT", "high",
            new Regex(@"(SELECT|INSERT|UPDATE|DELETE)[^\n]*(\+\s*\w+|%s?\s*%\s*\w*|\{.*\}\.format|f""[^""]*\{)", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "SQL built by string concatenation/formatting",
            "use parameterized queries (placeholders + bound arguments)"),
        ("EVAL-USE", "high",
            new Regex(@"\b(eval|exec)\s*\(", RegexOptions.Compiled),
            "eval/exec executes arbitrary input as code",
            "parse strictly (json/ast.literal_eval) or dispatch via a lookup table"),
        ("SHELL-TRUE", "high",
            new Regex(@"shell\s*=\s*True", RegexOptions.Compiled),
            "subprocess with shell=True enables command injection",
            "pass an argument list and shell=False; validate inputs"),
        ("OS-SYSTEM", "high",
            new Regex(@"\bos\.(system|popen)\s*\(", RegexOptions.Compiled),
            "os.system/os.popen runs a shell command line",
            "prefer Process.Start with an argument list, no shell"),
        ("PICKLE", "medium",
            new Regex(@"pickle\.loads?\s*\(", RegexOptions.Compiled),
            "pickle deserializes untrusted data into executable objects",
            "prefer JSON; restrict pickle to trusted, authenticated data only"),
        ("YAML-LOAD", "medium",
            new Regex(@"yaml\.load\s*\((?![^)]*Loader)", RegexOptions.Compiled),
            "yaml.load without an explicit Loader is unsafe",
            "use yaml.safe_load"),
        ("HARDCRED", "high",
            new Regex(@"(password|passwd|secret|api[_-]?key|token|aws[_-]?access)\s*[=:]\s*[""'][^""']{6,}[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "hardcoded credential in source",
            "move secrets to environment variables or a secret manager"),
        ("WEAK-HASH", "medium",
            new Regex(@"(md5|sha1)\s*\(.*(pass|pwd|secret|token|cred)", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "MD5/SHA1 used for a password or secret",
            "use a slow KDF (argon2, scrypt, bcrypt, or PBKDF2 with many iterations)"),
        ("TLS-DISABLE", "high",
            new Regex(@"(CERT_NONE|verify\s*=\s*False|check_hostname\s*=\s*False|InsecureSkipVerify)", RegexOptions.Compiled),
            "TLS verification disabled",
            "keep certificate verification on; pin expected certificates instead"),
        ("XSS-DOM", "medium",
            new Regex(@"(innerHTML\s*=|document\.write\s*\(|dangerouslySetInnerHTML|v-html)", RegexOptions.Compiled),
            "unescaped HTML insertion (XSS sink)",
            "use textContent / template escaping; sanitize with a DOM purifier"),
        ("RAND-TOKEN", "low",
            new Regex(@"(token|secret|password)[^\n]*Random\(", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "security token generated with a non-cryptographic RNG",
            "use RandomNumberGenerator / cryptographic randomness"),
    ];

    private static readonly string[] WeakFragments =
    [
        "password", "123456", "qwerty", "letmein", "admin", "welcome",
        "iloveyou", "monkey", "dragon", "summer", "winter",
    ];

    /// <inheritdoc />
    public override string Name => "security";

    /// <inheritdoc />
    public override int Order => 18;   // perception band

    /// <inheritdoc />
    public override void Process(CognitiveContext context)
    {
        string text = context.Stimulus.Content ?? "";
        if (text.Length == 0 || !Triggers.IsMatch(text)) return;

        string? code = ExtractCode(text);
        if (code is not null && Regex.IsMatch(text, @"\b(audit|security|vulnerab|secure|sanitize)\b", RegexOptions.IgnoreCase))
        {
            var findings = AuditCode(code);
            int score = SecurityScore(findings);
            context.Bag["security.findings"] = findings;
            context.Bag["security.score"] = score;
            string description = findings.Count == 0
                ? $"Security audit: score {score}/100 — no known risky patterns found."
                : $"Security audit: score {score}/100, {findings.Count} finding(s). Top issues: " +
                  string.Join("; ", findings.Take(6).Select(v => $"{v.RuleId} (line {v.Line}, {v.Severity})")) + ".";
            context.Response = new ResponseDraft(description, 0.85, 868, "security-audit");
            return;
        }
        if (text.Split('\n').Length <= 2 || Regex.IsMatch(text, @"\bstrength\b", RegexOptions.IgnoreCase))
        {
            var pw = ExtractPassword(text);
            if (pw is not null)
            {
                var report = PasswordStrength(pw);
                context.Bag["security.password"] = report;
                context.Response = new ResponseDraft(
                    $"Password: {report.Verdict} ({report.Score}/4, ~{report.EntropyBits:0.#} bits of entropy, {report.Length} chars)" +
                    (report.Suggestions.Count > 0 ? $". Suggestion: {report.Suggestions[0]}." : "."),
                    0.8, 868, "password-strength");
                return;
            }
        }
        var log = ExtractLog(text);
        if (log is not null)
        {
            var report = AuditLog(log);
            context.Bag["security.log"] = report;
            context.Response = new ResponseDraft(
                $"Log screening: {report.Events} events. " +
                (report.Findings.Count > 0
                    ? $"{report.Findings.Count} finding(s): " + string.Join("; ", report.Findings.Take(4)) + "."
                    : "No anomalies detected."),
                0.75, 868, "log-audit");
            return;
        }
    }

    /// <summary>Scans code for the defensive rule set, severity-ranked, de-duplicated.</summary>
    public static List<Vulnerability> AuditCode(string code)
    {
        var findings = new List<Vulnerability>();
        var lines = code.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        foreach (var (id, severity, pattern, message, fix) in CodeRules)
            if (pattern.IsMatch(lines[i]))
                findings.Add(new Vulnerability(id, severity, i + 1, message, fix));
        return findings
            .GroupBy(v => (v.RuleId, v.Line)).Select(g => g.First())
            .OrderBy(v => v.Severity switch { "high" => 0, "medium" => 1, _ => 2 })
            .ThenBy(v => v.Line).ToList();
    }

    /// <summary>Scores a password: length, character classes, entropy bits,
    /// verdict — leetspeak spellings of weak fragments are caught too.</summary>
    public static PasswordReport PasswordStrength(string password)
    {
        int pool = 0;
        if (Regex.IsMatch(password, "[a-z]")) pool += 26;
        if (Regex.IsMatch(password, "[A-Z]")) pool += 26;
        if (Regex.IsMatch(password, "[0-9]")) pool += 10;
        if (Regex.IsMatch(password, "[^a-zA-Z0-9]")) pool += 33;
        double entropy = pool > 0 && password.Length > 0
            ? password.Length * Math.Log2(pool) : 0;
        string normalized = password.ToLowerInvariant()
            .Replace('0', 'o').Replace('1', 'i').Replace('3', 'e').Replace('4', 'a')
            .Replace('5', 's').Replace('7', 't').Replace('@', 'a').Replace('$', 's').Replace('!', 'i');
        string? fragment = WeakFragments.FirstOrDefault(f => normalized.Contains(f, StringComparison.Ordinal));
        int classes = (Regex.IsMatch(password, "[a-z]") ? 1 : 0) + (Regex.IsMatch(password, "[A-Z]") ? 1 : 0)
            + (Regex.IsMatch(password, "[0-9]") ? 1 : 0) + (Regex.IsMatch(password, "[^a-zA-Z0-9]") ? 1 : 0);
        int score = 0;
        if (password.Length >= 8) score++;
        if (password.Length >= 12) score++;
        if (classes >= 3) score++;
        if (entropy >= 60) score++;
        if (fragment is not null) score = Math.Min(score, 1);
        var verdicts = new[] { "very weak", "weak", "fair", "strong", "very strong" };
        var suggestions = new List<string>();
        if (password.Length < 12) suggestions.Add("make it at least 12 characters");
        if (classes < 3) suggestions.Add("mix letters, digits and symbols");
        if (fragment is not null) suggestions.Add($"avoid the guessable fragment '{fragment}'");
        if (password.Length <= 8) suggestions.Add("passphrases beat short passwords");
        return new PasswordReport(score, entropy, password.Length, classes,
            fragment, verdicts[score], suggestions);
    }

    /// <summary>Screens an auth-style log: failed-login bursts per source
    /// (brute force), repeated 4xx/5xx per path.</summary>
    public static LogReport AuditLog(string text)
    {
        int events = 0;
        var failedBySource = new Dictionary<string, int>();
        var errorsByPath = new Dictionary<string, int>();
        var findings = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            if (line.Trim().Length == 0) continue;
            events++;
            string? source = Ip(line);
            if (source is not null && Regex.IsMatch(line, @"(failed|invalid|denied|unauthorized|401|403)", RegexOptions.IgnoreCase))
                failedBySource[source] = failedBySource.GetValueOrDefault(source) + 1;
            string? path = Path(line);
            if (path is not null && Regex.IsMatch(line, @"\b(4\d\d|5\d\d)\b"))
                errorsByPath[path] = errorsByPath.GetValueOrDefault(path) + 1;
        }
        foreach (var (source, count) in failedBySource)
            if (count >= 5) findings.Add($"brute-force pattern from {source}: {count} failed attempts");
        foreach (var (path, count) in errorsByPath)
            if (count >= 5) findings.Add($"{count} repeated error responses on {path}");
        return new LogReport(events, failedBySource, errorsByPath, findings);
    }

    /// <summary>0-100 score: starts at 100, deducts per finding by severity.</summary>
    public static int SecurityScore(List<Vulnerability> findings) =>
        Math.Max(0, 100 - findings.Sum(v => v.Severity switch
        {
            "high" => 18, "medium" => 9, _ => 4,
        }));

    private static string? Ip(string line)
    {
        var match = Regex.Match(line, @"\b(\d{1,3}(?:\.\d{1,3}){3})\b");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string? Path(string line)
    {
        var match = Regex.Match(line, @"(?:GET|POST|PUT|DELETE)\s+(/\S*)");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string? ExtractCode(string text)
    {
        var fence = Regex.Match(text, "```[a-zA-Z]*\\n(.*?)```", RegexOptions.Singleline);
        if (fence.Success) return fence.Groups[1].Value;
        var codeish = new Regex(@"(def |class |import |from |const |var |let |function |os\.|eval\(|exec\(|SELECT |INSERT |UPDATE |shell\s*=\s*True|pickle\.|yaml\.load|innerHTML|Random\()",
            RegexOptions.IgnoreCase | RegexOptions.Multiline);
        return codeish.Matches(text).Count >= 3 ? text : null;
    }

    private static string? ExtractPassword(string text)
    {
        if (!text.Contains("password", StringComparison.OrdinalIgnoreCase)) return null;
        var labeled = Regex.Match(text, @"password(?:\s+is)?\s*[:=]?\s*(\S+)", RegexOptions.IgnoreCase);
        if (labeled.Success) return labeled.Groups[1].Value;
        var quoted = Regex.Match(text, "[\"']([^\"']{4,})[\"']");
        return quoted.Success ? quoted.Groups[1].Value : null;
    }

    private static string? ExtractLog(string text)
    {
        var fence = Regex.Match(text, "```[a-zA-Z]*\\n(.*?)```", RegexOptions.Singleline);
        string body = fence.Success ? fence.Groups[1].Value : text;
        int hits = body.Split('\n').Count(l =>
            Regex.IsMatch(l, @"(failed|invalid|denied|GET|POST|401|403|500)", RegexOptions.IgnoreCase));
        return hits >= 2 ? body : null;
    }

    /// <summary>One flagged pattern with severity, location and a concrete fix.</summary>
    public sealed record Vulnerability(string RuleId, string Severity, int Line, string Message, string Fix);

    /// <summary>Password strength verdict.</summary>
    public sealed record PasswordReport(int Score, double EntropyBits, int Length,
        int CharacterClasses, string? WeakFragment, string Verdict, List<string> Suggestions);

    /// <summary>Log screening result.</summary>
    public sealed record LogReport(int Events, Dictionary<string, int> FailedBySource,
        Dictionary<string, int> ErrorsByPath, List<string> Findings);
}
