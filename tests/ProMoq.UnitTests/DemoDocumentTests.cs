using FluentAssertions;
using ProMoq.Web.Documents;

namespace ProMoq.UnitTests;

/// <summary>The demo PDFs in <c>demo/</c> must have a text layer the app's own extractor (PdfPig) can read.</summary>
[Trait("Story", "S6.1.1")]
public sealed class DemoDocumentTests
{
    [Theory]
    [InlineData("grays-1918-brachial-plexus.pdf", "musculocutaneous")]
    [InlineData("wikipedia-brachial-plexus.pdf", "musculocutaneous nerve")]
    public void Demo_pdf_has_plexus_text(string file, string branch)
    {
        using var reader = PdfTextReader.Open(Path.Combine(AppContext.BaseDirectory, "demo", file));
        var pages = Enumerable.Range(1, reader.PageCount).Select(p => TextCleaner.Clean(reader.ReadPage(p))).ToList();
        var text = string.Join(" ", string.Join(" ", pages).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToLowerInvariant();

        pages.Count(p => p.Length > 0).Should().BeGreaterThan(reader.PageCount / 2, "most pages carry text");
        text.Should().Contain("brachial plexus").And.Contain("posterior cord").And.Contain("medial cord")
            .And.Contain(branch).And.Contain("ulnar nerve").And.Contain("radial nerve");
    }
}
