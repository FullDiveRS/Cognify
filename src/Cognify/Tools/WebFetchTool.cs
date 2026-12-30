using System.Net.Http;
using System.Text.RegularExpressions;

namespace Cognify.Tools;

/// <summary>
/// Her own WebFetch tool: reads ONE web page and returns its readable text
/// (scripts, styles and chrome stripped out by <see cref="HtmlRead"/>).
/// MANUAL-ONLY (like <see cref="WebSearchTool"/>): the mind never fetches a
/// page inside the cognitive cycle unless the knowledge-gap auto-lookup was
/// explicitly enabled by the developer. Explicit use: the <c>/explore</c>
/// command, <c>use tool web-fetch</c>, or <c>mind.FetchPage(url)</c>.
/// </summary>
public sealed class WebFetchTool : ITool
{
    private readonly IWebPageFetcher _fetcher;
    private readonly int _maxChars;

    /// <summary>Creates the tool (default: the HTTP page fetcher with its
    /// honest bot-UA fallback; a custom <see cref="IWebPageFetcher"/> makes
    /// offline fixtures and caching proxies possible).</summary>
    public WebFetchTool(TimeSpan? timeout = null, int maxChars = 1200,
        IWebPageFetcher? fetcher = null)
    {
        _fetcher = fetcher ?? new HttpWebPageFetcher(timeout);
        _maxChars = Math.Clamp(maxChars, 200, 4000);
    }

    /// <inheritdoc />
    public string Name => "web-fetch";

    /// <inheritdoc />
    public string Description => "Reads one web page and returns its title and readable text.";

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Parameters =>
        new Dictionary<string, string> { ["url"] = "the page to read" };

    /// <inheritdoc />
    public IReadOnlyList<string> Triggers => Array.Empty<string>();

    /// <inheritdoc />
    public bool ManualOnly => true;

    /// <inheritdoc />
    public ToolResult Execute(ToolInvocation invocation)
    {
        var url = invocation.Arguments.TryGetValue("url", out var u) && !string.IsNullOrWhiteSpace(u)
            ? u.Trim()
            : invocation.RawInput?.Trim() ?? "";
        if (url.Length == 0 || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return ToolResult.Fail("No web url given. Usage: /explore <url> [suggestion].");

        try
        {
            var html = _fetcher.Fetch(url);
            var title = HtmlRead.Title(html);
            var text = HtmlRead.Text(HtmlRead.MainFragment(html), _maxChars);
            if (text.Length < 80)
                throw new WebSearchException("the page had no readable text (scripts-only or a bot-check)",
                    WebSearchFailure.Blocked);
            var body = text.Length > _maxChars ? text[.._maxChars].TrimEnd() + "..." : text;
            return ToolResult.Ok($"I read \"{title}\":\n{body}",
                new Dictionary<string, object> { ["url"] = url, ["title"] = title, ["text"] = text });
        }
        catch (WebSearchException ex)
        {
            var advice = ex.Reason switch
            {
                WebSearchFailure.Offline =>
                    "Reading a page needs an internet connection — check the network and try again.",
                WebSearchFailure.Blocked =>
                    "That site would not let me read it (bot-check or scripts-only page). Try another page.",
                _ => "That page had nothing readable on it. Try another page.",
            };
            return ToolResult.Fail($"I could not read {url}: {ex.Message}. {advice}");
        }
    }
}
