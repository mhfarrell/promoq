using FluentAssertions;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;

namespace ProMoq.UnitTests;

[Trait("Story", "S2.1.2 AC4")]
public class DocumentNamesTests
{
    [Fact]
    public void A_hostile_name_is_kept_unchanged_as_text()
    {
        const string hostile = "'; DROP TABLE documents;--<script>.pdf";

        DocumentNames.ToDisplayName(hostile).Should().Be(hostile);
    }

    [Theory]
    [InlineData("../../etc/passwd.pdf", "passwd.pdf")]
    [InlineData("..\\..\\Windows\\notes.pdf", "notes.pdf")]
    [InlineData("C:\\Users\\someone\\Desktop\\anatomy.pdf", "anatomy.pdf")]
    [InlineData("/var/tmp/./mixed\\sep.pdf", "sep.pdf")]
    public void Path_parts_are_removed(string fileName, string expected)
    {
        DocumentNames.ToDisplayName(fileName).Should().Be(expected);
    }

    [Fact]
    public void Control_characters_go_and_whitespace_collapses()
    {
        var name = "Week\t1\r\n  notes\0" + (char)0x07 + ".pdf ";

        DocumentNames.ToDisplayName(name).Should().Be("Week 1 notes.pdf");
    }

    [Fact]
    public void Bidi_overrides_and_unpaired_surrogates_are_removed()
    {
        var name = "invoice" + (char)0x202E + "fdp" + (char)0xD800 + ".exe" + (char)0xDC00;

        DocumentNames.ToDisplayName(name).Should().Be("invoicefdp.exe");
    }

    [Fact]
    public void Long_names_are_cut_to_the_column_size_without_splitting_a_pair()
    {
        var emoji = char.ConvertFromUtf32(0x1F4D6);
        var name = "ab" + string.Concat(Enumerable.Repeat(emoji, 200)) + ".pdf"; // A pair straddles character 255.

        var displayName = DocumentNames.ToDisplayName(name);

        displayName.Length.Should().BeLessThanOrEqualTo(Document.NameMaxLength);
        char.IsHighSurrogate(displayName[^1]).Should().BeFalse();
        name.Should().StartWith(displayName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("folder/")]
    [InlineData("\0\t")]
    public void A_name_with_nothing_left_gets_a_fallback(string? fileName)
    {
        DocumentNames.ToDisplayName(fileName).Should().Be(DocumentNames.Fallback);
    }
}
