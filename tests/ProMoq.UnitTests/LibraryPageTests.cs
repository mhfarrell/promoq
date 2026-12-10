using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using Moq;
using ProMoq.Web.Components.Pages;
using ProMoq.Web.Components.Shared;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;

namespace ProMoq.UnitTests;

/// <summary>S2.1.1 and the user-facing parts of S2.1.2: the Library page, with IDocumentLibrary mocked.</summary>
public sealed class LibraryPageTests : BunitContext
{
    private const string Hostile = "'; DROP TABLE documents;--<script>alert(1)</script>.pdf";
    private const string Sentinel = "SENTINEL-do-not-leak-7f3a";

    private readonly Mock<IDocumentLibrary> _library = new();
    private readonly Queue<IReadOnlyList<DocumentSummary>> _lists = new();

    public LibraryPageTests()
    {
        Services.AddFluentUIComponents();
        Services.AddLogging();
        Services.AddSingleton(_library.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;

        // Each ListAsync call takes the next queued list; the last one repeats.
        _library.Setup(l => l.ListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _lists.Count > 1 ? _lists.Dequeue() : _lists.Count == 1 ? _lists.Peek() : []);
    }

    [Fact]
    public async Task S211_AC1_ThreeFilesListed()
    {
        _lists.Enqueue([]);
        _library.Setup(l => l.UploadAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UploadResult.Ok(Guid.NewGuid()));
        var cut = Render<Library>();
        cut.Find("[data-testid=empty]").TextContent.Should().Contain("No documents yet");

        _lists.Clear();
        _lists.Enqueue([Doc("a.pdf", 12, DocumentStatus.Ready), Doc("b.pdf", 3, DocumentStatus.Ready),
            Doc("c.pdf", null, DocumentStatus.Failed, "PDF has no text")]);
        await Choose(cut, File("a.pdf"), File("b.pdf"), File("c.pdf"));

        _library.Verify(l => l.UploadAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
        var rows = cut.FindAll("[data-testid=document]");
        rows.Select(r => r.QuerySelector("[data-testid=doc-name]")!.TextContent).Should().Equal("a.pdf", "b.pdf", "c.pdf");
        rows[0].TextContent.Should().Contain("12 pages");
        Status(rows[0]).Should().Be("Ready");
        rows[2].TextContent.Should().Contain("Pages: not known yet");
        Status(rows[2]).Should().Be("Failed | PDF has no text");
        cut.FindAll("[data-testid=upload-outcome]").Select(o => o.TextContent).Should().AllBe("Uploaded");
    }

    [Fact]
    public void S211_AC2_ProcessingThenDone()
    {
        var a = Doc("a.pdf", 10, DocumentStatus.Processing, pagesDone: 4);
        var b = Doc("b.pdf", null, DocumentStatus.Pending);
        _lists.Enqueue([a, b]);

        var cut = Render<Library>(p => p.Add(l => l.RefreshInterval, TimeSpan.FromMilliseconds(20)));

        // Refreshes keep returning the processing list until the finished one is queued.
        cut.FindAll("[data-testid=document]").Select(Status).Should()
            .Equal("Processing | 4 of 10 pages processed", "Processing");
        cut.FindAll("[data-testid=doc-progress]").Should().ContainSingle();
        cut.InvokeAsync(() => _lists.Enqueue([a with { Status = DocumentStatus.Ready, PagesProcessed = 10 },
            b with { Status = DocumentStatus.Failed, FailureReason = "PDF is encrypted" }]));

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=document]").Select(Status)
            .Should().Equal("Ready", "Failed | PDF is encrypted"), TimeSpan.FromSeconds(5));
        cut.FindAll("[data-testid=doc-progress]").Should().BeEmpty();
        var announcer = cut.Find("[data-testid=announcer]");
        announcer.GetAttribute("aria-live").Should().Be("polite");
        announcer.GetAttribute("aria-atomic").Should().Be("true");
        announcer.TextContent.Should().Contain("a.pdf: Ready.").And.Contain("b.pdf: Failed (PDF is encrypted).");
    }

    [Fact]
    public async Task S211_AC2_NoPollingWhenIdle()
    {
        _lists.Enqueue([Doc("a.pdf", 2, DocumentStatus.Ready)]);

        Render<Library>(p => p.Add(l => l.RefreshInterval, TimeSpan.FromMilliseconds(10)));
        await Task.Delay(150);

        _library.Verify(l => l.ListAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task S211_AC2_PollingStopsWhenDone()
    {
        _lists.Enqueue([Doc("a.pdf", 2, DocumentStatus.Processing)]);
        _lists.Enqueue([Doc("a.pdf", 2, DocumentStatus.Ready)]);

        var cut = Render<Library>(p => p.Add(l => l.RefreshInterval, TimeSpan.FromMilliseconds(10)));
        cut.WaitForAssertion(() => Status(cut.Find("[data-testid=document]")).Should().Be("Ready"));
        await Task.Delay(150);

        _library.Verify(l => l.ListAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task DisposeStopsPolling()
    {
        _lists.Enqueue([Doc("a.pdf", 2, DocumentStatus.Processing)]);
        var cut = Render<Library>(p => p.Add(l => l.RefreshInterval, TimeSpan.FromMilliseconds(10)));
        cut.WaitForAssertion(() => _library.Invocations.Count(i => i.Method.Name == "ListAsync").Should().BeGreaterThan(1));

        await DisposeComponentsAsync();
        await Task.Delay(50);
        var calls = _library.Invocations.Count(i => i.Method.Name == "ListAsync");
        await Task.Delay(150);

        _library.Invocations.Count(i => i.Method.Name == "ListAsync").Should().Be(calls);
    }

    [Fact]
    public async Task S211_AC3_OneFailsOthersSucceed()
    {
        _library.Setup(l => l.UploadAsync("ok.pdf", It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UploadResult.Ok(Guid.NewGuid()));
        _library.Setup(l => l.UploadAsync("boom.pdf", It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel));
        _library.Setup(l => l.UploadAsync("fake.pdf", It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UploadResult.Rejected("PDF files only"));
        _library.Setup(l => l.UploadAsync("ok2.pdf", It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UploadResult.Ok(Guid.NewGuid()));
        var cut = Render<Library>();

        await Choose(cut, File("ok.pdf"), File("boom.pdf"), File("fake.pdf"), File("ok2.pdf"));

        cut.FindAll("[data-testid=upload-outcome]").Select(o => o.TextContent).Should()
            .Equal("Uploaded", "Couldn't upload this file. Try again.", "PDF files only", "Uploaded");
        cut.Markup.Should().NotContain(Sentinel).And.NotContain(nameof(InvalidOperationException));
        cut.Find("[data-testid=announcer]").TextContent.Should().Contain("2 of 4 files accepted")
            .And.Contain("boom.pdf: Couldn't upload this file. Try again.").And.Contain("fake.pdf: PDF files only.");
    }

    [Fact]
    public async Task RepeatSummaryStillChanges()
    {
        _library.Setup(l => l.UploadAsync("x.pdf", It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UploadResult.Rejected("PDF files only"));
        var cut = Render<Library>();

        await Choose(cut, File("x.pdf"));
        var first = cut.Find("[data-testid=announcer]").TextContent;
        await Choose(cut, File("x.pdf"));
        var second = cut.Find("[data-testid=announcer]").TextContent;

        // A polite live region is silent unless its DOM text changes, even when the message itself repeats.
        first.Trim().Should().Be("Upload finished: 0 of 1 files accepted. x.pdf: PDF files only.");
        second.Trim().Should().Be(first.Trim());
        second.Should().NotBe(first);
    }

    [Fact]
    public async Task SummaryKeptWithStatusChange()
    {
        var book = Doc("Book.pdf", 10, DocumentStatus.Processing, pagesDone: 4);
        _lists.Enqueue([book]);
        _lists.Enqueue([book with { Status = DocumentStatus.Ready, PagesProcessed = 10 }]);
        _library.Setup(l => l.UploadAsync("notes.txt", It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UploadResult.Rejected("PDF files only"));
        var cut = Render<Library>(p => p.Add(l => l.RefreshInterval, TimeSpan.FromHours(1)));

        // The book finishes while the batch uploads; the reload after the batch finds both.
        await Choose(cut, File("notes.txt"));

        cut.Find("[data-testid=announcer]").TextContent.Should()
            .Contain("Upload finished: 0 of 1 files accepted.").And.Contain("notes.txt: PDF files only.")
            .And.Contain("Book.pdf: Ready.");
    }

    [Fact]
    public async Task SummaryKeptWhenListFails()
    {
        _library.SetupSequence(l => l.ListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([])
            .ThrowsAsync(new InvalidOperationException(Sentinel));
        _library.Setup(l => l.UploadAsync("notes.txt", It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UploadResult.Rejected("PDF files only"));
        var cut = Render<Library>();

        await Choose(cut, File("notes.txt"));

        cut.Find("[data-testid=load-error]").TextContent.Should().Contain("Couldn't load your documents");
        cut.Find("[data-testid=announcer]").TextContent.Should()
            .Contain("Upload finished: 0 of 1 files accepted.").And.Contain("notes.txt: PDF files only.");
    }

    [Fact]
    public async Task S212_OversizeNotStreamed()
    {
        var big = File("big.pdf", size: UploadLimits.MaxBytes + 1);
        var small = File("small.pdf");
        _library.Setup(l => l.UploadAsync("small.pdf", It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UploadResult.Ok(Guid.NewGuid()));
        var cut = Render<Library>();

        await Choose(cut, big, small);

        big.Opened.Should().BeFalse();
        _library.Verify(l => l.UploadAsync("big.pdf", It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Never);
        cut.FindAll("[data-testid=upload-outcome]").Select(o => o.TextContent).Should()
            .Equal("Over the 300 MB limit", "Uploaded");
        small.MaxAllowedSize.Should().Be(UploadLimits.MaxBytes + 1);
    }

    [Fact]
    public async Task S211_TooManyFilesRejected()
    {
        var cut = Render<Library>();

        var files = Enumerable.Range(1, UploadLimits.MaxFilesPerBatch + 1).Select(i => File($"f{i}.pdf")).ToArray();
        await Choose(cut, files);

        var error = cut.Find("[data-testid=batch-error]");
        error.GetAttribute("role").Should().Be("alert");
        error.TextContent.Should().Contain("Choose up to 10 files at a time");
        files.Should().OnlyContain(f => !f.Opened);
        _library.Verify(l => l.UploadAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task TooManyClearsLastBatch()
    {
        _library.Setup(l => l.UploadAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UploadResult.Ok(Guid.NewGuid()));
        var cut = Render<Library>();
        await Choose(cut, File("a.pdf"), File("b.pdf"));
        cut.FindAll("[data-testid=upload-row]").Should().HaveCount(2);

        await Choose(cut, Enumerable.Range(1, UploadLimits.MaxFilesPerBatch + 1).Select(i => File($"f{i}.pdf")).ToArray());

        cut.Find("[data-testid=batch-error]").TextContent.Should().Contain("Nothing was uploaded");
        cut.FindAll("[data-testid=upload-row]").Should().BeEmpty();
        cut.FindAll("[data-testid=upload-results]").Should().BeEmpty();
    }

    [Fact]
    public async Task S212_HostileNameIsText()
    {
        _lists.Enqueue([Doc(Hostile, 1, DocumentStatus.Failed, "<img src=x onerror=alert(1)>")]);
        _library.Setup(l => l.UploadAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UploadResult.Rejected("<b>nope</b>"));
        var cut = Render<Library>();

        await Choose(cut, File(Hostile));

        cut.FindAll("script").Should().BeEmpty();
        cut.FindAll("img").Should().BeEmpty();
        cut.FindAll("b").Should().BeEmpty();
        cut.Find("[data-testid=doc-name]").TextContent.Should().Be(Hostile);
        cut.Find("[data-testid=upload-row] span").TextContent.Should().Be(Hostile);
        cut.Markup.Should().Contain("&lt;script&gt;").And.Contain("&lt;img src=x");
    }

    [Fact]
    public void LoadErrorThenRetry()
    {
        _library.SetupSequence(l => l.ListAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(Sentinel))
            .ReturnsAsync([Doc("a.pdf", 1, DocumentStatus.Ready)]);

        var cut = Render<Library>();

        var error = cut.Find("[data-testid=load-error]");
        error.GetAttribute("role").Should().Be("alert");
        error.TextContent.Should().Contain("Couldn't load your documents");
        cut.Markup.Should().NotContain(Sentinel);

        cut.FindAll("fluent-button").Single(b => b.TextContent.Trim() == "Try again").Click();

        cut.FindAll("[data-testid=load-error]").Should().BeEmpty();
        cut.Find("[data-testid=doc-name]").TextContent.Should().Be("a.pdf");
    }

    [Fact]
    public void S631_UsesPageHeader()
    {
        var cut = Render<Library>();

        cut.FindComponent<PageHeader>().Instance.Title.Should().Be("Library");
        cut.FindAll("h1").Should().ContainSingle().Which.TextContent.Should().Be("Library");
    }

    [Fact]
    public void PickerAcceptsPdfMultiple()
    {
        var cut = Render<Library>();

        var input = cut.Find("input[type=file]");
        input.HasAttribute("multiple").Should().BeTrue();
        input.GetAttribute("accept").Should().Be(".pdf,application/pdf");
        cut.Find($"label[for={input.Id}]").TextContent.Should().Be("PDF files");
    }

    [Fact]
    public void S231_AC1_ConfirmDeletes()
    {
        var a = Doc("a.pdf", 3, DocumentStatus.Ready);
        var b = Doc("b.pdf", null, DocumentStatus.Failed, "PDF has no text");
        _lists.Enqueue([a, b]);
        _lists.Enqueue([b]);
        _library.Setup(l => l.DeleteAsync(a.Id, It.IsAny<CancellationToken>())).ReturnsAsync(DocumentDeleteResult.Deleted);
        var cut = Render<Library>();

        DeleteButton(cut, "a.pdf").Click();

        // Nothing is deleted until the confirm.
        cut.Find("[data-testid=delete-name]").TextContent.Should().Be("a.pdf");
        cut.Find("[data-testid=delete-text]").TextContent.Trim().Should().Be(DocumentMessages.DeleteConfirm);
        _library.Verify(l => l.DeleteAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);

        cut.Find("[data-testid=confirm-delete]").Click();

        _library.Verify(l => l.DeleteAsync(a.Id, It.IsAny<CancellationToken>()), Times.Once);
        cut.FindAll("[data-testid=doc-name]").Select(n => n.TextContent).Should().Equal("b.pdf");
        var outcome = cut.Find("[data-testid=delete-outcome]");
        outcome.GetAttribute("aria-live").Should().Be("polite");
        outcome.TextContent.Trim().Should().Be("Deleted a.pdf.");
        cut.FindAll("[data-testid=delete-name]").Should().BeEmpty();
        JSInterop.VerifyFocusAsyncInvoke().Arguments[0].Should().BeOfType<ElementReference>();
        cut.Find("h2#documents-heading").GetAttribute("tabindex").Should().Be("-1");
    }

    [Fact]
    public void S231_AC1_CancelKeepsAll()
    {
        var a = Doc("a.pdf", 3, DocumentStatus.Ready);
        _lists.Enqueue([a]);
        var cut = Render<Library>();

        DeleteButton(cut, "a.pdf").Click();
        cut.Find("[data-testid=cancel-delete]").Click();

        _library.Verify(l => l.DeleteAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        cut.FindAll("[data-testid=delete-name]").Should().BeEmpty();
        cut.FindAll("[data-testid=doc-name]").Select(n => n.TextContent).Should().Equal("a.pdf");
        cut.Find("[data-testid=delete-outcome]").TextContent.Should().BeEmpty();
        JSInterop.VerifyNotInvoke("Blazor._internal.domWrapper.focus");
    }

    [Theory]
    [InlineData(DocumentStatus.Pending)]
    [InlineData(DocumentStatus.Processing)]
    public void S231_AC2_ActiveConfirmText(DocumentStatus status)
    {
        var a = Doc("a.pdf", 10, status, pagesDone: 2);
        _lists.Enqueue([a]);
        _lists.Enqueue([]);
        _library.Setup(l => l.DeleteAsync(a.Id, It.IsAny<CancellationToken>())).ReturnsAsync(DocumentDeleteResult.Deleted);
        var cut = Render<Library>(p => p.Add(l => l.RefreshInterval, TimeSpan.FromHours(1)));

        DeleteButton(cut, "a.pdf").Click();

        cut.Find("[data-testid=delete-text]").TextContent.Trim().Should().Be(DocumentMessages.DeleteConfirmProcessing);
        cut.Find("[data-testid=confirm-delete]").Click();
        _library.Verify(l => l.DeleteAsync(a.Id, It.IsAny<CancellationToken>()), Times.Once);
        cut.Find("[data-testid=empty]").TextContent.Should().Contain("No documents yet");
    }

    [Fact]
    public void S231_AC4_AlreadyDeleted()
    {
        // Another tab deleted it after this page listed it.
        var a = Doc("a.pdf", 3, DocumentStatus.Ready);
        _lists.Enqueue([a]);
        _lists.Enqueue([]);
        _library.Setup(l => l.DeleteAsync(a.Id, It.IsAny<CancellationToken>())).ReturnsAsync(DocumentDeleteResult.AlreadyDeleted);
        var cut = Render<Library>();

        DeleteButton(cut, "a.pdf").Click();
        cut.Find("[data-testid=confirm-delete]").Click();

        cut.Find("[data-testid=delete-outcome]").TextContent.Trim().Should().Be(DocumentMessages.AlreadyDeleted);
        cut.FindAll("[data-testid=doc-name]").Should().BeEmpty();
        cut.FindAll("[data-testid=load-error]").Should().BeEmpty();
        JSInterop.VerifyFocusAsyncInvoke();
    }

    [Fact]
    public void S231_RepeatOutcomeChanges()
    {
        var a = Doc("a.pdf", 3, DocumentStatus.Ready);
        _lists.Enqueue([a]);
        _library.Setup(l => l.DeleteAsync(a.Id, It.IsAny<CancellationToken>())).ReturnsAsync(DocumentDeleteResult.Failed);
        var cut = Render<Library>();

        DeleteButton(cut, "a.pdf").Click();
        cut.Find("[data-testid=confirm-delete]").Click();
        var first = cut.Find("[data-testid=delete-outcome]").TextContent;
        DeleteButton(cut, "a.pdf").Click();
        cut.Find("[data-testid=confirm-delete]").Click();
        var second = cut.Find("[data-testid=delete-outcome]").TextContent;

        first.Trim().Should().Be(DocumentMessages.DeleteFailed);
        second.Trim().Should().Be(first.Trim());
        second.Should().NotBe(first, "a polite live region is silent unless its text changes");
    }

    [Fact]
    public void S231_FailedKeepsRow()
    {
        var a = Doc("a.pdf", 3, DocumentStatus.Ready);
        var b = Doc("b.pdf", 3, DocumentStatus.Ready);
        _lists.Enqueue([a, b]);
        _library.Setup(l => l.DeleteAsync(a.Id, It.IsAny<CancellationToken>())).ReturnsAsync(DocumentDeleteResult.Failed);
        _library.Setup(l => l.DeleteAsync(b.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException(Sentinel));
        var cut = Render<Library>();

        DeleteButton(cut, "a.pdf").Click();
        cut.Find("[data-testid=confirm-delete]").Click();
        cut.Find("[data-testid=delete-outcome]").TextContent.Trim().Should().Be(DocumentMessages.DeleteFailed);
        DeleteButton(cut, "b.pdf").Click();
        cut.Find("[data-testid=confirm-delete]").Click();

        cut.Find("[data-testid=delete-outcome]").TextContent.Trim().Should().Be(DocumentMessages.DeleteFailed);
        cut.FindAll("[data-testid=doc-name]").Select(n => n.TextContent).Should().Equal("a.pdf", "b.pdf");
        cut.Markup.Should().NotContain(Sentinel);
        JSInterop.VerifyNotInvoke("Blazor._internal.domWrapper.focus");
    }

    [Fact]
    public void S231_BusyIgnoresOtherRow()
    {
        var a = Doc("a.pdf", 3, DocumentStatus.Ready);
        var b = Doc("b.pdf", 3, DocumentStatus.Ready);
        _lists.Enqueue([a, b]);
        _lists.Enqueue([b]);
        var held = new TaskCompletionSource<DocumentDeleteResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _library.Setup(l => l.DeleteAsync(a.Id, It.IsAny<CancellationToken>())).Returns(held.Task);
        var cut = Render<Library>();

        DeleteButton(cut, "a.pdf").Click();
        cut.Find("[data-testid=confirm-delete]").Click();

        // Shown while the delete runs, and other rows' Delete buttons don't open the dialog meanwhile.
        cut.Find("[data-testid=delete-outcome]").TextContent.Trim(' ', (char)0xA0).Should().Be("Deleting a.pdf…");
        DeleteButton(cut, "b.pdf").Click();
        // The guard check: without it, b's click would replace the pending document and the dialog would name b.pdf.
        cut.FindAll("[data-testid=delete-name]").Select(n => n.TextContent).Should().NotContain("b.pdf");
        _library.Verify(l => l.DeleteAsync(a.Id, It.IsAny<CancellationToken>()), Times.Once);

        cut.InvokeAsync(() => held.SetResult(DocumentDeleteResult.Deleted));

        cut.WaitForAssertion(() => cut.Find("[data-testid=delete-outcome]").TextContent.Trim().Should().Be("Deleted a.pdf."));
        cut.FindAll("[data-testid=doc-name]").Select(n => n.TextContent).Should().Equal("b.pdf");
    }

    [Fact]
    public void S231_ReloadFailDropsRow()
    {
        var a = Doc("a.pdf", 3, DocumentStatus.Ready);
        var b = Doc("b.pdf", 3, DocumentStatus.Ready);
        var calls = 0;
        _library.Setup(l => l.ListAsync(It.IsAny<CancellationToken>())).Returns(() => ++calls == 1
            ? Task.FromResult<IReadOnlyList<DocumentSummary>>([a, b])
            : Task.FromException<IReadOnlyList<DocumentSummary>>(new InvalidOperationException(Sentinel)));
        _library.Setup(l => l.DeleteAsync(a.Id, It.IsAny<CancellationToken>())).ReturnsAsync(DocumentDeleteResult.Deleted);
        var cut = Render<Library>();

        DeleteButton(cut, "a.pdf").Click();
        cut.Find("[data-testid=confirm-delete]").Click();

        calls.Should().Be(2, "the list reloads after the delete");
        cut.FindAll("[data-testid=doc-name]").Select(n => n.TextContent).Should().Equal("b.pdf");
        cut.FindAll("[data-testid=load-error]").Should().ContainSingle();
        cut.Find("[data-testid=delete-outcome]").TextContent.Trim().Should().Be("Deleted a.pdf.");
        cut.Markup.Should().NotContain(Sentinel);
    }

    [Fact]
    public void S231_AnnouncerDropsDeleted()
    {
        var a = Doc("a.pdf", 3, DocumentStatus.Processing, pagesDone: 1);
        var b = Doc("b.pdf", 3, DocumentStatus.Ready);
        _lists.Enqueue([a, b]);
        var cut = Render<Library>(p => p.Add(l => l.RefreshInterval, TimeSpan.FromMilliseconds(20)));
        cut.InvokeAsync(() => _lists.Enqueue([a with { Status = DocumentStatus.Ready, PagesProcessed = 3 }, b]));
        cut.WaitForAssertion(() => cut.Find("[data-testid=announcer]").TextContent.Should().Contain("a.pdf: Ready."),
            TimeSpan.FromSeconds(5));
        cut.InvokeAsync(() =>
        {
            _lists.Clear();
            _lists.Enqueue([b]);
        });
        _library.Setup(l => l.DeleteAsync(a.Id, It.IsAny<CancellationToken>())).ReturnsAsync(DocumentDeleteResult.Deleted);

        DeleteButton(cut, "a.pdf").Click();
        cut.Find("[data-testid=confirm-delete]").Click();

        cut.Find("[data-testid=delete-outcome]").TextContent.Trim().Should().Be("Deleted a.pdf.");
        cut.Find("[data-testid=announcer]").TextContent.Trim(' ', (char)0xA0).Should().BeEmpty("a.pdf is gone and nothing else changed");
    }

    [Fact]
    public void S231_HostileNameIsText()
    {
        _lists.Enqueue([Doc(Hostile, 1, DocumentStatus.Ready)]);
        var cut = Render<Library>();

        DeleteButton(cut, Hostile).Click();

        cut.Find("[data-testid=delete-name]").TextContent.Should().Be(Hostile);
        cut.FindAll("script").Should().BeEmpty();
        cut.Markup.Should().Contain("&lt;script&gt;");
    }

    [Fact]
    public void S231_DialogIsLabelled()
    {
        _lists.Enqueue([Doc("a.pdf", 1, DocumentStatus.Ready)]);
        var cut = Render<Library>();

        var dialog = cut.Find("[data-testid=delete-dialog]");
        dialog.TagName.Should().BeEquivalentTo("fluent-dialog", dialog.OuterHtml);
        dialog.GetAttribute("aria-label").Should().Be("Delete document");
        cut.Find("[data-testid=cancel-delete]").HasAttribute("autofocus").Should().BeTrue("Enter mustn't delete by accident");
        cut.Find("[data-testid=delete]").TextContent.Trim().Should().Be("Delete a.pdf", "each button names its document");
    }

    [Fact]
    [Trait("Story", "S6.3.1 AC5")]
    public void S631_LibStatusBadges()
    {
        _lists.Enqueue([Doc("a.pdf", 2, DocumentStatus.Ready), Doc("b.pdf", 3, DocumentStatus.Processing, pagesDone: 1),
            Doc("c.pdf", null, DocumentStatus.Pending), Doc("d.pdf", null, DocumentStatus.Failed)]);

        var cut = Render<Library>(p => p.Add(l => l.RefreshInterval, TimeSpan.FromHours(1)));

        var badges = cut.FindAll("[data-testid=status-badge]");
        badges.Should().OnlyContain(b => b.TagName.Equals("fluent-badge", StringComparison.OrdinalIgnoreCase));
        badges.Select(b => b.GetAttribute("color")).Should().Equal("success", "brand", "brand", "danger");
        cut.FindAll("[data-testid=document]").Select(Status).Should()
            .Equal("Ready", "Processing | 1 of 3 pages processed", "Processing", "Failed | Unknown reason");
    }

    [Fact]
    [Trait("Story", "S6.3.1 AC5")]
    public void S631_LibProgressBar()
    {
        // 12 of 10 can't overfill the bar; a document with no page count yet has no bar.
        _lists.Enqueue([Doc("a.pdf", 10, DocumentStatus.Processing, pagesDone: 4),
            Doc("b.pdf", 10, DocumentStatus.Processing, pagesDone: 12), Doc("c.pdf", null, DocumentStatus.Pending)]);

        var cut = Render<Library>(p => p.Add(l => l.RefreshInterval, TimeSpan.FromHours(1)));

        var bars = cut.FindAll("[data-testid=doc-progress]");
        bars.Should().HaveCount(2);
        bars.Should().OnlyContain(b => b.TagName.Equals("fluent-progress-bar", StringComparison.OrdinalIgnoreCase));
        bars.Select(b => b.GetAttribute("aria-label")).Should().Equal("Processing a.pdf", "Processing b.pdf");
        bars.Select(b => b.GetAttribute("max")).Should().Equal("10", "10");
        bars.Select(b => b.GetAttribute("value")).Should().Equal("4", "10");
        cut.FindAll("[data-testid=document]")[2].QuerySelector("[data-testid=doc-progress]").Should().BeNull();
    }

    [Fact]
    [Trait("Story", "S6.3.1 AC4")]
    public void S631_LibLongNameWraps()
    {
        // One unbroken word far wider than 360px. bUnit can't measure layout, so this checks the wrap classes.
        var name = new string('a', 120) + ".pdf";
        _lists.Enqueue([Doc(name, 1, DocumentStatus.Failed, new string('b', 120))]);

        var cut = Render<Library>();

        var card = cut.Find("[data-testid=document]");
        card.TagName.Should().BeEquivalentTo("li");
        card.ClassList.Should().Contain("wrap-anywhere").And.Contain("min-w-0").And.Contain("border-solid");
        var nameColumn = card.QuerySelector("[data-testid=doc-name]")!.ParentElement!;
        nameColumn.ClassList.Should().Contain("min-w-0", "a flex item can't shrink below its longest word without it");
        card.QuerySelector("[data-testid=status-detail]")!.ClassList.Should().Contain("min-w-0");
        cut.Find("[data-testid=upload-panel]").ClassList.Should().Contain("wrap-anywhere").And.Contain("min-w-0");
        cut.Find("[data-testid=doc-name]").TextContent.Should().Be(name);
        cut.Markup.Should().NotContain("style=\"", "Tailwind and Fluent tokens only, no inline style");
    }

    [Fact]
    [Trait("Story", "S6.3.1 AC4")]
    public void S631_LibOutcomeWraps()
    {
        var name = new string('a', 120) + ".pdf";
        _lists.Enqueue([Doc(name, 1, DocumentStatus.Ready)]);
        _library.Setup(l => l.DeleteAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(DocumentDeleteResult.Deleted);
        var cut = Render<Library>();

        DeleteButton(cut, name).Click();
        cut.Find("[data-testid=delete-name]").ClassList.Should().Contain("wrap-anywhere");
        cut.Find("[data-testid=confirm-delete]").Click();

        var outcome = cut.Find("[data-testid=delete-outcome]");
        outcome.TextContent.Trim().Should().Be($"Deleted {name}.");
        outcome.ClassList.Should().Contain("wrap-anywhere");
    }

    /// <summary>The visible status: badge text, then " | " and the detail when there is one.</summary>
    private static string Status(IElement row)
    {
        var status = row.QuerySelector("[data-testid=doc-status]")!;
        status.QuerySelector(".sr-only")!.TextContent.Should().Be("Status:", "screen readers hear what the badge is");
        var badge = status.QuerySelector("[data-testid=status-badge]")!.TextContent.Trim();
        var detail = status.QuerySelector("[data-testid=status-detail]")?.TextContent.Trim();
        return detail is null ? badge : $"{badge} | {detail}";
    }

    private static IElement DeleteButton(IRenderedComponent<Library> cut, string name) =>
        cut.FindAll("[data-testid=document]")
            .Single(row => row.QuerySelector("[data-testid=doc-name]")!.TextContent == name)
            .QuerySelector("[data-testid=delete]")!;

    private static Task Choose(IRenderedComponent<Library> cut, params FakeFile[] files)
    {
        var picker = cut.FindComponent<InputFile>();
        return cut.InvokeAsync(() => picker.Instance.OnChange.InvokeAsync(new InputFileChangeEventArgs(files)));
    }

    private static FakeFile File(string name, long size = 1024) => new(name, size);

    private static DocumentSummary Doc(string name, int? pages, DocumentStatus status, string? reason = null, int pagesDone = 0) =>
        new(Guid.NewGuid(), name, pages, pagesDone, status, reason, DateTimeOffset.UtcNow);

    /// <summary>Reports any size without holding the bytes, and records whether it was streamed.</summary>
    private sealed class FakeFile(string name, long size) : IBrowserFile
    {
        public bool Opened { get; private set; }

        public long? MaxAllowedSize { get; private set; }

        public string Name => name;

        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;

        public long Size => size;

        public string ContentType => "application/pdf";

        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default)
        {
            Opened = true;
            MaxAllowedSize = maxAllowedSize;
            return new MemoryStream("%PDF-1.7"u8.ToArray());
        }
    }
}
