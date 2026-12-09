using System.Text;
using FluentAssertions;
using ProMoq.Web.Documents;

namespace ProMoq.UnitTests;

[Trait("Story", "S2.2.1 AC2 AC3")]
public class PassageChunkerTests
{
    private const int Max = PassageChunker.DefaultMaxChars;

    [Fact]
    public void Empty_text_gives_no_passages()
    {
        PassageChunker.Split(string.Empty).Should().BeEmpty();
    }

    [Fact]
    public void A_short_page_is_one_passage()
    {
        const string page = "The femur is the longest bone.\n\nIt articulates with the hip.";

        PassageChunker.Split(page).Should().Equal(page);
    }

    [Fact]
    public void A_long_page_never_exceeds_the_cap_and_keeps_every_word()
    {
        var page = TextCleaner.Clean(string.Join("\n\n", Enumerable.Range(0, 40).Select(Paragraph)));

        var passages = PassageChunker.Split(page);

        passages.Should().HaveCountGreaterThan(5);
        passages.Should().OnlyContain(p => p.Length <= Max && p.Length > 0);
        Words(string.Join(" ", passages)).Should().Equal(Words(page));
    }

    [Fact]
    public void Splits_fall_between_paragraphs_when_they_fit()
    {
        var paragraphs = Enumerable.Range(0, 5).Select(i => Sentences(i, 5)).ToArray(); // About 390 characters each.
        paragraphs.Should().OnlyContain(p => p.Length > 300 && p.Length < 500);

        var passages = PassageChunker.Split(string.Join("\n\n", paragraphs));

        passages.Should().Equal(
            paragraphs[0] + "\n\n" + paragraphs[1],
            paragraphs[2] + "\n\n" + paragraphs[3],
            paragraphs[4]);
    }

    [Fact]
    public void A_long_paragraph_splits_between_sentences()
    {
        var paragraph = Sentences(0, 30); // About 3,000 characters, no paragraph breaks.

        var passages = PassageChunker.Split(paragraph);

        passages.Should().HaveCountGreaterThan(2).And.OnlyContain(p => p.Length <= Max);
        passages.Should().OnlyContain(p => p.StartsWith("Sentence ", StringComparison.Ordinal) && p.EndsWith('.'));
        string.Join(" ", passages).Should().Be(paragraph);
    }

    [Fact]
    public void Abbreviations_followed_by_lower_case_do_not_end_a_sentence()
    {
        // Split after "e.g.", the greedy packer would give ["First one here. See e.g.", "the end."].
        var passages = PassageChunker.Split("First one here. See e.g. the end.", maxChars: 30);

        passages.Should().Equal("First one here.", "See e.g. the end.");
    }

    [Fact]
    public void Lines_that_end_mid_sentence_are_joined_not_split()
    {
        // OCR'd scans report every wrapped line as a paragraph.
        const string page = "The brachial artery begins at\n\nthe lower border of the teres major.\n\nRelations\n\nIt is superficial.";

        PassageChunker.Split(page).Should().Equal(
            "The brachial artery begins at the lower border of the teres major.\n\nRelations It is superficial.");
    }

    [Fact]
    public void A_sentence_over_the_cap_splits_between_words()
    {
        var words = Enumerable.Range(0, 400).Select(i => $"word{i}").ToArray();
        var sentence = string.Join(' ', words);

        var passages = PassageChunker.Split(sentence);

        passages.Should().HaveCountGreaterThan(1).And.OnlyContain(p => p.Length <= Max);
        Words(string.Join(" ", passages)).Should().Equal(words);
    }

    [Fact]
    public void A_word_over_the_cap_is_cut_without_breaking_surrogate_pairs()
    {
        var word = "a" + string.Concat(Enumerable.Repeat(char.ConvertFromUtf32(0x1F600), 700)); // 1,401 UTF-16 chars.

        var passages = PassageChunker.Split(word);

        passages.Should().OnlyContain(p => p.Length <= Max);
        passages.Should().OnlyContain(p => !char.IsHighSurrogate(p[p.Length - 1]) && !char.IsLowSurrogate(p[0]));
        string.Concat(passages).Should().Be(word);
    }

    [Fact]
    public void The_same_page_always_gives_the_same_passages()
    {
        var page = TextCleaner.Clean(string.Join("\n\n", Enumerable.Range(0, 25).Select(Paragraph)));

        var first = PassageChunker.Split(page);
        var second = PassageChunker.Split(new string(page.AsSpan()));

        second.Should().Equal(first);
    }

    [Fact]
    public void Output_is_pinned_for_a_fixed_input()
    {
        // A regression pin: a change to the algorithm changes stored passages, so it should be deliberate.
        var page = string.Join("\n\n", Enumerable.Range(0, 12).Select(Paragraph));

        var passages = PassageChunker.Split(TextCleaner.Clean(page));

        passages.Select(p => p.Length).Should().Equal(PinnedLengths);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    public void A_tiny_cap_is_rejected(int maxChars)
    {
        var act = () => PassageChunker.Split("text", maxChars);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    private static readonly int[] PinnedLengths =
        [461, 710, 947, 947, 236, 947, 473, 947, 710, 947, 947, 473, 710, 947, 959, 239, 959, 479];

    // Paragraph i has (i % 7) + 2 sentences, so some pack together and some are long.
    private static string Paragraph(int i) => Sentences(i * 100, (i % 7 + 2) * 3);

    private static string Sentences(int seed, int count)
    {
        var builder = new StringBuilder();
        for (var s = 0; s < count; s++)
        {
            if (s > 0)
            {
                builder.Append(' ');
            }

            builder.Append("Sentence ").Append(seed + s).Append(" describes the course and relations of a structure in some detail.");
        }

        return builder.ToString();
    }

    private static string[] Words(string text) => text.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries);
}
