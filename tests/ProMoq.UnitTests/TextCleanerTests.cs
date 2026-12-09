using FluentAssertions;
using ProMoq.Web.Documents;

namespace ProMoq.UnitTests;

[Trait("Story", "S2.2.1 AC1")]
public class TextCleanerTests
{
    // Built from code points so no invisible or unpaired character sits in the source.
    private static readonly string Emoji = char.ConvertFromUtf32(0x1F600);
    private const char HighSurrogate = (char)0xD83D;
    private const char LowSurrogate = (char)0xDC00;
    private const char SoftHyphen = (char)0x00AD;
    private const char ZeroWidthSpace = (char)0x200B;
    private const char RightToLeftOverride = (char)0x202E;
    private const char ByteOrderMark = (char)0xFEFF;
    private const char NoBreakSpace = (char)0x00A0;
    private const char ParagraphSeparator = (char)0x2029;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \r\n\t \n ")]
    public void Empty_or_blank_text_cleans_to_empty(string? raw)
    {
        TextCleaner.Clean(raw).Should().BeEmpty();
    }

    [Fact]
    public void Nul_and_other_control_characters_are_removed()
    {
        var raw = "fe\0mur" + (char)0x01 + " is" + (char)0x1B + " long" + (char)0x7F;

        TextCleaner.Clean(raw).Should().Be("femur is long");
    }

    [Fact]
    public void Unpaired_surrogates_are_removed_and_pairs_kept()
    {
        var raw = "a" + HighSurrogate + "b" + LowSurrogate + "c " + Emoji + " d" + HighSurrogate;

        TextCleaner.Clean(raw).Should().Be("abc " + Emoji + " d");
    }

    [Fact]
    public void Invisible_format_characters_are_removed()
    {
        var raw = "hu" + SoftHyphen + "merus" + ZeroWidthSpace + " " + RightToLeftOverride + "radius" + ByteOrderMark;

        TextCleaner.Clean(raw).Should().Be("humerus radius");
    }

    [Fact]
    public void Whitespace_runs_collapse_to_one_space()
    {
        var raw = "  The \t  brachial" + NoBreakSpace + NoBreakSpace + " artery  ";

        TextCleaner.Clean(raw).Should().Be("The brachial artery");
    }

    [Fact]
    public void Wrapped_lines_join_and_blank_lines_split_paragraphs()
    {
        var raw = "First line of a\r\nparagraph.\r\n\r\n \r\nSecond\rparagraph" + ParagraphSeparator + "Third.";

        TextCleaner.Clean(raw).Should().Be("First line of a paragraph.\n\nSecond paragraph\n\nThird.");
    }

    [Fact]
    public void Script_and_sql_text_is_kept_as_plain_text()
    {
        const string hostile = "<script>alert(1)</script> '; DROP TABLE \"Passages\";--";

        TextCleaner.Clean(hostile).Should().Be(hostile);
    }

    [Fact]
    public void Cleaning_twice_changes_nothing()
    {
        var once = TextCleaner.Clean("a\0 b\r\n\r\nc" + SoftHyphen + "  d\n e");

        TextCleaner.Clean(once).Should().Be(once);
    }
}
