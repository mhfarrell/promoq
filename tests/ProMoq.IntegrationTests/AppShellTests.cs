using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace ProMoq.IntegrationTests;

/// <summary>S1.1.2 AC1 and AC4, on the server-rendered HTML and CSS of the real app.</summary>
[Collection(PostgresAppCollection.Name)]
public partial class AppShellTests(PostgresAppFactory factory)
{
    private static readonly (string Text, string Href)[] NavLinks =
        [("Library", "library"), ("New mock", "mocks/new"), ("Results", "results")];

    [Theory]
    [InlineData("/")]
    [InlineData("/library")]
    [InlineData("/mocks/new")]
    [InlineData("/results")]
    public async Task S1_1_2_AC1_Given_the_app_is_running_when_I_open_a_page_then_I_see_the_navigation(string path)
    {
        var nav = MainNav(await GetHtmlAsync(path));

        Anchors(nav).Select(a => (a.Text, a.Href)).Should().Equal(NavLinks);
    }

    [Theory]
    [InlineData("/library", "Library")]
    [InlineData("/mocks/new", "New mock")]
    [InlineData("/results", "Results")]
    public async Task S1_1_2_AC1_Each_nav_destination_renders_and_its_link_is_current(string path, string heading)
    {
        var html = await GetHtmlAsync(path);

        // Any attributes: pages now render their h1 through PageHeader (S6.3.1).
        html.Should().MatchRegex($"<h1[^>]*>{Regex.Escape(heading)}</h1>");
        // Every destination is a real page now (E5 replaced the Results placeholder).
        html.Should().NotContain("Coming soon");
        Anchors(MainNav(html)).Should().ContainSingle(a => a.Tag.Contains("aria-current=\"page\""))
            .Which.Text.Should().Be(heading);
    }

    [Fact]
    public async Task S1_1_2_AC4_Given_a_keyboard_user_then_every_nav_link_is_an_anchor_in_the_tab_order()
    {
        var anchors = Anchors(MainNav(await GetHtmlAsync("/")));

        anchors.Should().HaveCount(NavLinks.Length);
        anchors.Should().OnlyContain(a => !string.IsNullOrEmpty(a.Href), "an <a> without href isn't focusable");
        anchors.Should().OnlyContain(a => !a.Tag.Contains("tabindex") && !a.Tag.Contains("disabled") && !a.Tag.Contains("aria-hidden"),
            "nothing takes a link out of the tab order");
    }

    [Fact]
    public async Task S1_1_2_AC4_Given_a_keyboard_user_then_each_nav_link_has_a_visible_focus_style_in_the_served_CSS()
    {
        var html = await GetHtmlAsync("/");
        var anchors = Anchors(MainNav(html));
        anchors.Should().NotBeEmpty();
        // S6.3.1 moved the ring from per-link utilities to one global a:focus-visible rule, so no link may
        // suppress it with its own outline utility.
        anchors.Should().OnlyContain(a => !ClassAttribute().Match(a.Tag).Groups[1].Value.Contains("outline-none"),
            "no nav link hides the focus ring");

        var cssHref = StylesheetHrefs().Matches(html).Select(m => m.Groups[1].Value)
            .Should().ContainSingle(href => href.StartsWith("css/app.", StringComparison.Ordinal), "App.razor links the Tailwind build").Subject;
        using var client = factory.CreateClient();
        var css = await client.GetStringAsync(cssHref);

        // The stylesheet the page loads draws a visible ring on every keyboard-focused link.
        css.Should().MatchRegex(@"(^|[}\s,])a:focus-visible\s*\{[^}]*outline:\s*2px\s+solid",
            "the global link focus ring is built into the served CSS");
    }

    private async Task<string> GetHtmlAsync(string path)
    {
        using var client = factory.CreateClient();
        var response = await client.GetAsync(path);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await response.Content.ReadAsStringAsync();
    }

    private static string MainNav(string html)
    {
        var match = MainNavElement().Match(html);
        match.Success.Should().BeTrue("the page has a <nav aria-label=\"Main\"> landmark");
        return match.Value;
    }

    private static List<(string Tag, string Href, string Text)> Anchors(string html) =>
        AnchorTag().Matches(html)
            .Select(m => (m.Groups["tag"].Value, m.Groups["href"].Value, WebUtility.HtmlDecode(Tags().Replace(m.Groups["body"].Value, "")).Trim()))
            .ToList();

    [GeneratedRegex("""<nav aria-label="Main".*?</nav>""", RegexOptions.Singleline)]
    private static partial Regex MainNavElement();

    [GeneratedRegex("""(?<tag><a\b[^>]*?\bhref="(?<href>[^"]*)"[^>]*>)(?<body>.*?)</a>""", RegexOptions.Singleline)]
    private static partial Regex AnchorTag();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex("""\bclass="([^"]*)"(?=[\s>/])""")]
    private static partial Regex ClassAttribute();

    [GeneratedRegex("""<link rel="stylesheet" href="([^"]+)"(?=[\s>/])""")]
    private static partial Regex StylesheetHrefs();
}
