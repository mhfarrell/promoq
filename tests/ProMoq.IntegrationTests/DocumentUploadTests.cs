using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProMoq.Tests.Shared;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;

namespace ProMoq.IntegrationTests;

/// <summary>S2.1.1 (data side) and S2.1.2, through the real app, its worker and Postgres, with Fake embeddings.</summary>
[Collection(PostgresAppCollection.Name)]
public class DocumentUploadTests(PostgresAppFactory factory)
{
    private IServiceProvider Services => factory.Services;

    [Fact]
    [Trait("Story", "S2.1.1 AC1")]
    public async Task Three_pdfs_all_appear_with_name_pages_and_status_newest_first()
    {
        var ids = new List<Guid>();
        foreach (var (name, pages) in new[] { ("first.pdf", 1), ("second.pdf", 2), ("third.pdf", 3) })
        {
            ids.Add(await Services.UploadAcceptedAsync(name, DocumentTestSupport.ProsePdf(pages, seed: pages)));
        }

        foreach (var id in ids)
        {
            (await Services.WaitUntilDoneAsync(id)).Status.Should().Be(DocumentStatus.Ready);
        }

        await using var scope = Services.CreateAsyncScope();
        var listed = (await scope.ServiceProvider.GetRequiredService<IDocumentLibrary>().ListAsync(CancellationToken.None))
            .Where(d => ids.Contains(d.Id)).ToList();
        listed.Select(d => (d.Name, d.PageCount, d.PagesProcessed, d.Status, d.FailureReason)).Should().Equal(
            ("third.pdf", 3, 3, DocumentStatus.Ready, null),
            ("second.pdf", 2, 2, DocumentStatus.Ready, null),
            ("first.pdf", 1, 1, DocumentStatus.Ready, (string?)null));
    }

    [Fact]
    [Trait("Story", "S2.1.1 AC3")]
    public async Task One_bad_file_in_a_batch_does_not_stop_the_others()
    {
        var good = await Services.UploadAcceptedAsync("good.pdf", DocumentTestSupport.ProsePdf(2, seed: 11));
        var notPdf = await Services.UploadAsync("fake.pdf", Encoding.ASCII.GetBytes("just some text"));
        var damaged = await Services.UploadAcceptedAsync("damaged.pdf", TestPdfs.Damaged());
        var alsoGood = await Services.UploadAcceptedAsync("also-good.pdf", DocumentTestSupport.ProsePdf(3, seed: 12));

        notPdf.Accepted.Should().BeFalse();
        (await Services.WaitUntilDoneAsync(good)).Status.Should().Be(DocumentStatus.Ready);
        (await Services.WaitUntilDoneAsync(damaged)).Status.Should().Be(DocumentStatus.Failed);
        (await Services.WaitUntilDoneAsync(alsoGood)).Status.Should().Be(DocumentStatus.Ready);
    }

    [Theory]
    [Trait("Story", "S2.1.2 AC1")]
    [InlineData("notes.pdf")]
    [InlineData("notes.PDF")]
    [InlineData("no-extension")]
    public async Task Content_that_is_not_a_pdf_is_rejected_whatever_its_name(string fileName)
    {
        var before = await Services.DocumentCountAsync();

        var result = await Services.UploadAsync(fileName, Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>"));

        result.Should().Be(UploadResult.Rejected(DocumentMessages.NotPdf));
        result.Error.Should().Contain("PDF files only");
        (await Services.DocumentCountAsync()).Should().Be(before, "a rejected file creates no document");
    }

    [Fact]
    [Trait("Story", "S2.1.2 AC1")]
    public async Task A_pdf_is_accepted_whatever_its_name()
    {
        var id = await Services.UploadAcceptedAsync("lecture-notes.txt", DocumentTestSupport.ProsePdf(1, seed: 21));

        (await Services.WaitUntilDoneAsync(id)).Status.Should().Be(DocumentStatus.Ready);
    }

    [Fact]
    [Trait("Story", "S2.1.2 AC2")]
    public async Task A_file_over_the_size_limit_is_rejected_with_the_limit_stated()
    {
        const long limit = 2L * 1024 * 1024;
        using var host = factory.WithHost(settings: ("Documents:MaxUploadBytes", limit.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var before = await host.Services.DocumentCountAsync();
        var tooBig = new byte[limit + 1];
        "%PDF-1.7\n"u8.CopyTo(tooBig);

        var result = await host.Services.UploadAsync("big.pdf", tooBig);

        result.Should().Be(UploadResult.Rejected("Over the 2 MB size limit."));
        (await host.Services.DocumentCountAsync()).Should().Be(before);
        Directory.EnumerateFiles(factory.UploadDirectory).Should().BeEmpty();
    }

    [Fact]
    [Trait("Story", "S2.1.2 AC2")]
    public async Task A_pdf_over_the_page_limit_fails_before_any_page_is_processed()
    {
        // The real limit: 5,001 blank pages build quickly and only the page count is read.
        var id = await Services.UploadAcceptedAsync("too-long.pdf", TestPdfs.WithoutText(UploadLimits.MaxPages + 1));

        var summary = await Services.WaitUntilDoneAsync(id);

        summary.Status.Should().Be(DocumentStatus.Failed);
        summary.FailureReason.Should().Be("Over the 5,000-page limit (this PDF has 5,001 pages).");
        summary.PageCount.Should().Be(5_001);
        summary.PagesProcessed.Should().Be(0);
    }

    [Fact]
    [Trait("Story", "S2.1.2 AC2")]
    public async Task A_pdf_at_the_page_limit_is_processed()
    {
        using var host = factory.WithHost(settings: ("Documents:MaxPages", "3"));

        var atLimit = await host.Services.UploadAcceptedAsync("three.pdf", DocumentTestSupport.ProsePdf(3, seed: 31));
        var overLimit = await host.Services.UploadAcceptedAsync("four.pdf", DocumentTestSupport.ProsePdf(4, seed: 32));

        (await host.Services.WaitUntilDoneAsync(atLimit)).Status.Should().Be(DocumentStatus.Ready);
        var failed = await host.Services.WaitUntilDoneAsync(overLimit);
        failed.FailureReason.Should().Be("Over the 3-page limit (this PDF has 4 pages).");
        (await host.Services.PassagesAsync(overLimit)).Should().BeEmpty();
    }

    [Theory]
    [Trait("Story", "S2.1.2 AC3")]
    [InlineData("damaged")]
    [InlineData("encrypted")]
    [InlineData("scanned")]
    [InlineData("empty")]
    public async Task An_unreadable_pdf_fails_with_a_plain_reason_and_the_worker_carries_on(string kind)
    {
        var (bytes, reason) = kind switch
        {
            "damaged" => (TestPdfs.Damaged(), DocumentMessages.Damaged),
            "encrypted" => (TestPdfs.Encrypted(), DocumentMessages.Encrypted),
            "scanned" => (TestPdfs.WithoutText(3), DocumentMessages.NoText),
            _ => (new UglyToad.PdfPig.Writer.PdfDocumentBuilder().Build(), DocumentMessages.NoText),
        };

        var bad = await Services.UploadAcceptedAsync($"{kind}.pdf", bytes);
        var next = await Services.UploadAcceptedAsync("after.pdf", DocumentTestSupport.ProsePdf(1, seed: 41));

        var failed = await Services.WaitUntilDoneAsync(bad);
        failed.Status.Should().Be(DocumentStatus.Failed);
        failed.FailureReason.Should().Be(reason);
        (await Services.PassagesAsync(bad)).Should().BeEmpty();
        (await Services.WaitUntilDoneAsync(next)).Status.Should().Be(DocumentStatus.Ready);
    }

    [Fact]
    [Trait("Story", "S2.1.2 AC4")]
    public async Task A_hostile_file_name_is_stored_as_a_display_name_and_the_database_is_unaffected()
    {
        const string hostile = "'; DROP TABLE documents;--<script>.pdf";

        var id = await Services.UploadAcceptedAsync(hostile, DocumentTestSupport.ProsePdf(1, seed: 51));
        await Services.WaitUntilDoneAsync(id);

        (await Services.SummaryAsync(id)).Name.Should().Be(hostile);
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tables = await db.Database
            .SqlQuery<string>($"SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public'")
            .ToListAsync();
        tables.Should().Contain(["Documents", "Passages"]);
        (await db.Documents.AsNoTracking().SingleAsync(d => d.Id == id)).Name.Should().Be(hostile);
    }

    [Fact]
    [Trait("Story", "S2.1.2 AC4")]
    public async Task A_path_in_the_file_name_never_reaches_the_file_system()
    {
        var outside = Path.Combine(Path.GetTempPath(), "escaped-" + Guid.NewGuid().ToString("N") + ".pdf");
        var traversal = Path.GetRelativePath(factory.UploadDirectory, outside);

        var id = await Services.UploadAcceptedAsync(traversal, DocumentTestSupport.ProsePdf(1, seed: 52));
        await Services.WaitUntilDoneAsync(id);

        File.Exists(outside).Should().BeFalse();
        (await Services.SummaryAsync(id)).Name.Should().Be(Path.GetFileName(outside));
    }

    [Fact]
    [Trait("Story", "S2.1.2 AC5")]
    public async Task The_original_file_is_not_kept_after_processing()
    {
        var ready = await Services.UploadAcceptedAsync("kept.pdf", DocumentTestSupport.ProsePdf(3, seed: 61));
        var failed = await Services.UploadAcceptedAsync("broken.pdf", TestPdfs.Damaged());

        await Services.WaitUntilDoneAsync(ready);
        await Services.WaitUntilDoneAsync(failed);

        (await factory.UploadFilesLeftAsync()).Should().Be(0);
    }
}
