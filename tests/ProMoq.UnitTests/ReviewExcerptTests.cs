using FluentAssertions;
using ProMoq.Web.Exams;

namespace ProMoq.UnitTests;

/// <summary>The short excerpt shown on each source link (S5.1.2 AC1).</summary>
public class ReviewExcerptTests
{
    private const int Max = ReviewText.ExcerptMaxLength;

    [Fact]
    [Trait("Story", "S5.1.2 AC1")]
    public void S5_1_2_AC1_Short_unchanged()
    {
        ReviewExcerpt.Create("The femur is the longest bone.").Should().Be("The femur is the longest bone.");
        ReviewExcerpt.Create("").Should().BeEmpty();
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC1")]
    public void S5_1_2_AC1_Exact_limit_no_cut()
    {
        var text = new string('a', Max - 6) + " bbbbb";
        text.Length.Should().Be(Max);

        ReviewExcerpt.Create(text).Should().Be(text, "text at the limit isn't cut, so it gets no ellipsis");
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC1")]
    public void S5_1_2_AC1_Long_cut_at_word()
    {
        // 31 words of 5 letters: the limit falls inside the 27th word.
        var text = string.Join(' ', Enumerable.Range(0, 31).Select(i => $"w{i:D3}x"));

        var excerpt = ReviewExcerpt.Create(text);

        excerpt.Should().EndWith(ReviewText.Ellipsis);
        var body = excerpt[..^ReviewText.Ellipsis.Length];
        body.Length.Should().BeLessThanOrEqualTo(Max);
        body.Should().Be(string.Join(' ', Enumerable.Range(0, 26).Select(i => $"w{i:D3}x")), "the cut is at a word boundary");
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC1")]
    public void S5_1_2_AC1_Space_after_limit()
    {
        // The word ends exactly at the limit, so the whole of it is kept.
        var text = new string('a', Max - 6) + " bbbbb cc";

        ReviewExcerpt.Create(text).Should().Be(new string('a', Max - 6) + " bbbbb" + ReviewText.Ellipsis);
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC1")]
    public void S5_1_2_AC1_Whitespace_collapsed()
    {
        ReviewExcerpt.Create("  The\tfemur \r\n\r\n is  long.  ").Should().Be("The femur is long.");
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC1")]
    public void S5_1_2_AC1_Collapse_first()
    {
        // Long only before collapsing: no cut and no ellipsis.
        var text = "Short" + new string(' ', Max * 2) + "text.";

        ReviewExcerpt.Create(text).Should().Be("Short text.");
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC1")]
    public void S5_1_2_AC1_No_space_hard_cut()
    {
        var text = new string('x', Max + 40);

        ReviewExcerpt.Create(text).Should().Be(new string('x', Max) + ReviewText.Ellipsis);
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC1")]
    public void S5_1_2_AC1_Early_space_hard_cut()
    {
        // The only space is too early to cut at without losing most of the excerpt.
        var text = "ab " + new string('x', Max + 40);

        ReviewExcerpt.Create(text).Should().Be(text[..Max] + ReviewText.Ellipsis);
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC1")]
    public void S5_1_2_AC1_Keeps_surrogates()
    {
        // An emoji straddles the limit: it's dropped whole, never split.
        var text = new string('x', Max - 1) + "\U0001F9B4" + "yyyy";

        ReviewExcerpt.Create(text).Should().Be(new string('x', Max - 1) + ReviewText.Ellipsis);
    }
}
