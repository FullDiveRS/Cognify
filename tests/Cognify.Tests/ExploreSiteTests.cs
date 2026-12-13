using Cognify.Core;
using Cognify.Tools;

namespace Cognify.Tests;

/// <summary>
/// Tests for SITE exploration (WebExplorer.ExploreSite) and the mind-level
/// ExploreUrl path on the unified web stack: the explorer walks same-host
/// links focus-first, honors the exploration options, never wanders off the
/// starting host, and the mind learns from what she read. All offline
/// fixtures — no network.
/// </summary>
public class ExploreSiteTests
{
    private const string PortalHtml = """
        <html><head><title>Nature Portal</title></head>
        <body><main>
        <p>Welcome to the nature portal of this small quiet example website.</p>
        <ul>
          <li><a href="/wiki/Flower">Flower</a> and its many colorful kinds live here</li>
          <li><a href="https://other.example/rose">Rose</a> lives on another host entirely</li>
        </ul>
        </main></body></html>
        """;

    private const string FlowerHtml = """
        <html><head><title>Flower - Example</title></head>
        <body><div id="mw-content-text">
        <p>A flower is the reproductive structure of flowering plants, and bright petals attract pollinators.</p>
        <p><a href="/wiki/Rose">Rose</a> is a popular garden flower species with thorns.</p>
        </div></body></html>
        """;

    private const string RoseHtml = """
        <html><head><title>Rose - Example</title></head>
        <body><div id="mw-content-text">
        <p>A rose is a woody perennial flowering plant of the genus Rosa, in the family Rosaceae.</p>
        </div></body></html>
        """;

    private sealed class FakeFetcher : IWebPageFetcher
    {
        public int Calls;
        private readonly Dictionary<string, string> _pages;

        public FakeFetcher(Dictionary<string, string> pages) =>
            _pages = pages.ToDictionary(kv => kv.Key.TrimEnd('/').ToLowerInvariant(), kv => kv.Value);

        public string Fetch(string url)
        {
            Calls++;
            if (_pages.TryGetValue(url.TrimEnd('/').ToLowerInvariant(), out var html)) return html;
            throw new WebSearchException($"no fixture for {url}", WebSearchFailure.NoResults);
        }
    }

    private static FakeFetcher Fixtures() => new(new Dictionary<string, string>
    {
        ["https://site.example/"] = PortalHtml,
        ["https://site.example/wiki/flower"] = FlowerHtml,
        ["https://site.example/wiki/rose"] = RoseHtml,
    });

    [Fact]
    public void ExploreSite_FollowsFocusSteeredLinks_SameHostOnly()
    {
        var fetcher = Fixtures();
        var explorer = new WebExplorer(fetcher, new WebExplorationOptions().Pages(3));

        // Focus "flowers" folds to the "Flower" anchor — the external "Rose"
        // link on another host must never be followed.
        var exploration = explorer.ExploreSite("https://site.example/", "flowers");

        Assert.Equal(2, exploration.Pages.Count);
        Assert.Equal(2, fetcher.Calls);
        Assert.Equal("Flower - Example", exploration.Pages[1].Title);
        Assert.Contains("reproductive structure", exploration.CombinedText);
    }

    [Fact]
    public void ExploreSite_WithoutFocus_TakesBreadthOrder_InHost()
    {
        var fetcher = Fixtures();
        var explorer = new WebExplorer(fetcher, new WebExplorationOptions().Pages(3));

        // No focus: plain breadth-first, same-host links only.
        var exploration = explorer.ExploreSite("https://site.example/");

        Assert.Equal(3, exploration.Pages.Count);
        Assert.Equal(3, fetcher.Calls);
        Assert.DoesNotContain(exploration.Pages, p => p.Url.Contains("other.example"));
    }

    [Fact]
    public void ExploreSite_RespectsPagesCap_AndFollowSwitch()
    {
        var fetcher = Fixtures();

        var capped = new WebExplorer(fetcher, new WebExplorationOptions().Pages(1));
        Assert.Single(capped.ExploreSite("https://site.example/").Pages);
        Assert.Equal(1, fetcher.Calls);

        var noFollow = new WebExplorer(fetcher, new WebExplorationOptions().Pages(3).Follow(false));
        Assert.Single(noFollow.ExploreSite("https://site.example/").Pages);
        Assert.Equal(2, fetcher.Calls);   // the second call came from the first explorer
    }

    [Fact]
    public void ExploreSite_InvalidUrl_ThrowsWithReason()
    {
        var explorer = new WebExplorer(Fixtures());
        var ex = Assert.Throws<WebSearchException>(() => explorer.ExploreSite("not-a-url"));
        Assert.Equal(WebSearchFailure.NoResults, ex.Reason);
    }

    [Fact]
    public void ExploreSite_SkipsUnreadablePages()
    {
        var portalWithInternalRose = PortalHtml.Replace(
            """<a href="https://other.example/rose">Rose</a>""",
            """<a href="/wiki/Rose">Rose</a>""");
        var fetcher = new FakeFetcher(new Dictionary<string, string>
        {
            ["https://site.example/"] = portalWithInternalRose,
            // /wiki/Flower has no fixture → unreadable; the walk continues.
            ["https://site.example/wiki/rose"] = RoseHtml,
        });
        var explorer = new WebExplorer(fetcher, new WebExplorationOptions().Pages(3));

        var exploration = explorer.ExploreSite("https://site.example/");

        // Flower failed, Rose was reached through the portal anyway.
        Assert.Contains(exploration.Pages, p => p.Title == "Rose - Example");
    }

    [Fact]
    public void Options_FluentSetters_Clamp()
    {
        var options = new WebExplorationOptions();
        Assert.Equal(2, options.MaxPages);          // default

        Assert.Equal(6, options.Pages(99).MaxPages);
        Assert.Equal(1, options.Pages(0).MaxPages);
        Assert.False(options.Follow(false).FollowLinks);
        Assert.False(options.Explore(false).SearchPageReading);
        Assert.Equal(200, options.Chars(1).MaxPageChars);
        Assert.Equal(20000, options.Chars(99999).MaxPageChars);
    }

    [Fact]
    public void ExploreUrl_LearnsFromTheSite_Offline()
    {
        var fetcher = Fixtures();
        using var mind = MindBuilder.Create("Curious")
            .WithReasoning()
            .WithSelfLearning()
            .WithMemory()
            .WithWebSearch(t => { t.WebPageFetcher = fetcher; })
            .Build();

        var result = mind.ExploreUrl("https://site.example/", "flowers");

        Assert.True(result.Success, result.Output);
        Assert.Contains("followed 1 related page", result.Output);
        Assert.Equal(2, fetcher.Calls);
        Assert.Contains(mind.Memory!.LongTermMemories(),
            m => m.Content.Contains("reproductive structure", StringComparison.OrdinalIgnoreCase)
                 && m.Source == "web");
        Assert.True(mind.Knowledge!.FactCount > 0, "page facts should be distilled");
    }
}
