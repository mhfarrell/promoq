using FluentAssertions;
using ProMoq.Tests.Shared;
using ProMoq.Web.Documents;

namespace ProMoq.UnitTests;

[Trait("Story", "S2.1.2 AC3")]
public sealed class PdfTextReaderTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("promoq-reader-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Pages_are_counted_and_read_one_at_a_time()
    {
        var path = Write(TestPdfs.WithParagraphs(
            ["The femur is long.", "It meets the hip."],
            ["The radius is lateral."]));

        using var reader = PdfTextReader.Open(path);

        reader.PageCount.Should().Be(2);
        TextCleaner.Clean(reader.ReadPage(1)).Should().Be("The femur is long.\n\nIt meets the hip.");
        TextCleaner.Clean(reader.ReadPage(2)).Should().Be("The radius is lateral.");
    }

    [Fact]
    public void Reopening_to_drop_the_parser_cache_reads_the_same_text()
    {
        var path = Write(TestPdfs.WithPages(Enumerable.Range(1, 5).Select(i => $"Page {i} text.").ToArray()));

        using var reader = PdfTextReader.Open(path, pagesPerReopen: 2);
        var pages = Enumerable.Range(1, 5).Select(i => TextCleaner.Clean(reader.ReadPage(i))).ToList();

        pages.Should().Equal(Enumerable.Range(1, 5).Select(i => $"Page {i} text."));
        reader.Opens.Should().Be(3, "pages 1-2, 3-4 and 5");
    }

    [Fact]
    public void A_page_without_text_reads_as_empty()
    {
        using var reader = PdfTextReader.Open(Write(TestPdfs.WithoutText(1)));

        TextCleaner.Clean(reader.ReadPage(1)).Should().BeEmpty();
    }

    [Fact]
    public void An_encrypted_pdf_fails_with_a_plain_reason()
    {
        var act = () => PdfTextReader.Open(Write(TestPdfs.Encrypted()));

        act.Should().Throw<UnreadablePdfException>().Which.Reason.Should().Be(DocumentMessages.Encrypted);
    }

    [Fact]
    public void A_damaged_pdf_fails_with_a_plain_reason()
    {
        var act = () => PdfTextReader.Open(Write(TestPdfs.Damaged()));

        act.Should().Throw<UnreadablePdfException>().Which.Reason.Should().Be(DocumentMessages.Damaged);
    }

    [Fact]
    public void The_file_is_released_after_a_failed_open()
    {
        var path = Write(TestPdfs.Damaged());

        var act = () => PdfTextReader.Open(path);
        act.Should().Throw<UnreadablePdfException>();

        File.Delete(path);
        File.Exists(path).Should().BeFalse();
    }

    private string Write(byte[] pdf)
    {
        var path = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".pdf");
        File.WriteAllBytes(path, pdf);
        return path;
    }
}
