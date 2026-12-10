using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using ProMoq.Tests.Shared;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;
using ProMoq.Web.Exams;
using ProMoq.Web.Mocks;

namespace ProMoq.E2ETests;

/// <summary>
/// A Playwright page test against the app hosted for this fixture only (its own database), so fixtures never share
/// data and can run in any order. Navigation goes through <see cref="GotoInteractiveAsync"/>, which waits for the
/// Blazor circuit: pages prerender, and a click or upload before the circuit is up would be lost.
/// </summary>
public abstract class AppPageTest : PageTest
{
    private static readonly TimeSpan SeedTimeout = TimeSpan.FromSeconds(60);

    // Counts render batches (binary frames invoking JS.RenderBatch) from the Blazor circuit's socket, after the circuit's
    // own handler has applied them (setTimeout 0). Registered before any page script, so it wraps the WebSocket
    // blazor.web.js opens.
    private const string CircuitProbe = """
        (() => {
          window.__promoqFrames = 0;
          const Native = window.WebSocket;
          window.WebSocket = class extends Native {
            constructor(...args) {
              super(...args);
              if (String(args[0]).includes('_blazor')) {
                this.addEventListener('message', e => {
                  if (e.data instanceof ArrayBuffer && new TextDecoder().decode(e.data).includes('JS.RenderBatch')) {
                    setTimeout(() => { window.__promoqFrames++; }, 0);
                  }
                });
              }
            }
          };
        })();
        """;

    protected E2EAppFactory App { get; private set; } = default!;

    [OneTimeSetUp]
    public async Task StartAppAsync()
    {
        App = new E2EAppFactory("e2e_" + GetType().Name.ToLowerInvariant());
        App.Start();
        await SeedAsync();
    }

    [OneTimeTearDown]
    public async Task StopAppAsync()
    {
        if (App is not null)
        {
            await App.DisposeAsync();
        }
    }

    [SetUp]
    public async Task AddCircuitProbeAsync() => await Context.AddInitScriptAsync(CircuitProbe);

    public override BrowserNewContextOptions ContextOptions() => new() { BaseURL = App.BaseAddress.ToString() };

    /// <summary>Data a fixture needs before its tests, created through the app's services (not under test).</summary>
    protected virtual Task SeedAsync() => Task.CompletedTask;

    /// <summary>A full page load that returns once the interactive circuit has applied its first render batch.</summary>
    protected async Task GotoInteractiveAsync(string relativeUrl)
    {
        await Page.GotoAsync(relativeUrl);
        await Page.WaitForFunctionAsync("() => window.__promoqFrames > 0");
    }

    /// <summary>
    /// <paramref name="count"/> one-paragraph pages, each a distinct sentence tagged with <paramref name="tag"/>. Two
    /// documents built from the same tag hold identical passages, so under the Fake embedder each passage's nearest
    /// neighbour is its twin in the other document.
    /// </summary>
    protected static string[] PageTexts(string tag, int count) =>
        Enumerable.Range(1, count)
            .Select(i => string.Create(
                CultureInfo.InvariantCulture,
                $"Study note {tag} {i}. The brachial plexus fact number {i} for this test is recorded here in full."))
            .ToArray();

    protected static FilePayload Pdf(string name, string[] pageTexts) =>
        new() { Name = name, MimeType = "application/pdf", Buffer = TestPdfs.WithPages(pageTexts) };

    /// <summary>Chooses files on Library once its InputFile is wired to the circuit.</summary>
    protected async Task UploadOnLibraryAsync(params FilePayload[] files)
    {
        await GotoInteractiveAsync("library");
        await Page.WaitForFunctionAsync(
            "() => document.getElementById('pdf-files')?._blazorInputFileNextFileId !== undefined");
        await Page.GetByLabel("PDF files").SetInputFilesAsync(files);
    }

    /// <summary>Uploads a PDF through the library service and waits until it's Ready.</summary>
    protected async Task<Guid> SeedDocumentAsync(string name, string[] pageTexts)
    {
        await using var scope = App.Services.CreateAsyncScope();
        var library = scope.ServiceProvider.GetRequiredService<IDocumentLibrary>();
        using var content = new MemoryStream(TestPdfs.WithPages(pageTexts));
        var upload = await library.UploadAsync(name, content, CancellationToken.None);
        upload.Accepted.Should().BeTrue(upload.Error);
        var id = upload.DocumentId!.Value;

        await WaitUntilAsync(async () =>
        {
            var docs = await library.ListAsync(CancellationToken.None);
            var status = docs.Single(d => d.Id == id).Status;
            status.Should().NotBe(DocumentStatus.Failed);
            return status == DocumentStatus.Ready;
        });
        return id;
    }

    /// <summary>Generates a mock of <paramref name="count"/> questions, answers each with option 0 and submits it.</summary>
    protected async Task<Guid> SeedSubmittedAttemptAsync(int count)
    {
        await using var scope = App.Services.CreateAsyncScope();
        var generator = scope.ServiceProvider.GetRequiredService<IMockGenerator>();
        var started = await generator.StartAsync(count, CancellationToken.None);
        started.Started.Should().BeTrue(started.Error);
        var mockId = started.MockId!.Value;

        await WaitUntilAsync(async () =>
        {
            var progress = await generator.GetProgressAsync(mockId, CancellationToken.None);
            progress!.Status.Should().NotBe(MockStatus.Failed);
            return progress.Status == MockStatus.Ready;
        });

        var sitting = scope.ServiceProvider.GetRequiredService<IExamSitting>();
        var attempt = await sitting.StartAsync(mockId, CancellationToken.None);
        attempt.Started.Should().BeTrue(attempt.Error);
        var attemptId = attempt.AttemptId!.Value;
        var view = await sitting.GetAsync(attemptId, CancellationToken.None);
        foreach (var question in view!.Questions)
        {
            await sitting.SaveAnswerAsync(attemptId, question.Number, 0, CancellationToken.None);
        }

        (await sitting.SubmitAsync(attemptId, CancellationToken.None)).Should().NotBeNull();
        return attemptId;
    }

    /// <summary>Polls a background state change (processing, generation) with a deadline; not used for page state.</summary>
    private static async Task WaitUntilAsync(Func<Task<bool>> done)
    {
        var deadline = DateTime.UtcNow + SeedTimeout;
        while (!await done())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Seeding didn't finish in time.");
            }

            await Task.Delay(100);
        }
    }
}
