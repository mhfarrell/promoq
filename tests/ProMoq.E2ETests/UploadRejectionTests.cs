using Microsoft.Playwright;
using ProMoq.Web.Documents;

namespace ProMoq.E2ETests;

/// <summary>S6.2.3 AC2: a file that isn't a PDF is rejected on Library with the plain-text reason.</summary>
[Category("E2E")]
public sealed class UploadRejectionTests : AppPageTest
{
    [Test]
    public async Task S6_2_3_AC2_NonPdfRejected()
    {
        var notes = new FilePayload
        {
            Name = "notes.txt",
            MimeType = "text/plain",
            Buffer = "Plain text notes, not a PDF."u8.ToArray(),
        };

        await UploadOnLibraryAsync(notes);

        var row = Page.GetByTestId("upload-row");
        await Expect(row).ToContainTextAsync("notes.txt");
        await Expect(row.GetByTestId("upload-outcome")).ToHaveTextAsync(DocumentMessages.NotPdf);
    }
}
