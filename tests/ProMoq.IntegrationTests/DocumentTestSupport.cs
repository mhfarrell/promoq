using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ProMoq.Tests.Shared;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;

namespace ProMoq.IntegrationTests;

/// <summary>Upload, wait and inspect helpers over a running host's services.</summary>
internal static class DocumentTestSupport
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    /// <summary>Uploads through <see cref="IDocumentLibrary"/> with a browser-like, async-only stream.</summary>
    public static async Task<UploadResult> UploadAsync(this IServiceProvider services, string fileName, byte[] content)
    {
        await using var scope = services.CreateAsyncScope();
        var library = scope.ServiceProvider.GetRequiredService<IDocumentLibrary>();
        return await library.UploadAsync(fileName, new AsyncOnlyStream(content), CancellationToken.None);
    }

    /// <summary>Uploads and returns the new document's ID; fails the test if the upload was rejected.</summary>
    public static async Task<Guid> UploadAcceptedAsync(this IServiceProvider services, string fileName, byte[] content)
    {
        var result = await services.UploadAsync(fileName, content);
        result.Accepted.Should().BeTrue(result.Error);
        return result.DocumentId!.Value;
    }

    /// <summary>
    /// Waits for Ready or Failed. Every test must wait: other tests start extra hosts on the same database, and each
    /// startup marks documents still Pending or Processing as interrupted.
    /// </summary>
    public static async Task<DocumentSummary> WaitUntilDoneAsync(this IServiceProvider services, Guid documentId)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (true)
        {
            var summary = await services.SummaryAsync(documentId);
            if (summary.Status is DocumentStatus.Ready or DocumentStatus.Failed)
            {
                return summary;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Document {documentId} is still {summary.Status}.");
            }

            await Task.Delay(50);
        }
    }

    public static async Task<DocumentSummary> SummaryAsync(this IServiceProvider services, Guid documentId)
    {
        await using var scope = services.CreateAsyncScope();
        var library = scope.ServiceProvider.GetRequiredService<IDocumentLibrary>();
        return (await library.ListAsync(CancellationToken.None)).Single(d => d.Id == documentId);
    }

    public static async Task<List<Passage>> PassagesAsync(this IServiceProvider services, Guid documentId)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Passages.AsNoTracking()
            .Where(p => p.DocumentId == documentId)
            .OrderBy(p => p.PageNumber).ThenBy(p => p.Position)
            .ToListAsync();
    }

    public static async Task<int> DocumentCountAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Documents.CountAsync();
    }

    /// <summary>A second host on the shared database with a different embedder and/or settings.</summary>
    public static WebApplicationFactory<Program> WithHost(
        this PostgresAppFactory factory, IEmbeddingProvider? embedder = null, params (string Key, string Value)[] settings) =>
        factory.WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }

            if (embedder is not null)
            {
                builder.ConfigureTestServices(services => services.AddTransient(_ => embedder));
            }
        });

    /// <summary>
    /// Temp uploads still on disk, once they're gone or after a few seconds. The status is saved just before the
    /// worker deletes the file, so a check right after the terminal status could race it.
    /// </summary>
    public static async Task<int> UploadFilesLeftAsync(this PostgresAppFactory factory)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (true)
        {
            var left = Directory.EnumerateFiles(factory.UploadDirectory).Count();
            if (left == 0 || DateTime.UtcNow > deadline)
            {
                return left;
            }

            await Task.Delay(50);
        }
    }

    /// <summary>One page per entry, each with a few sentences of distinct prose.</summary>
    public static byte[] ProsePdf(int pages, int seed = 0, int sentencesPerPage = 3) =>
        TestPdfs.WithPages(Enumerable.Range(1, pages).Select(page => TestPdfs.Prose(seed * 1000 + page, sentencesPerPage)).ToArray());
}

/// <summary>The Fake embedder, holding its second call until released or cancelled.</summary>
internal sealed class GatedEmbedder : IEmbeddingProvider
{
    private readonly FakeEmbeddingProvider _fake = new(Options.Create(new EmbeddingOptions()));
    private readonly TaskCompletionSource _secondCallStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _gate = new(0);
    private int _calls;

    public Task SecondCallStarted => _secondCallStarted.Task;

    public void Release() => _gate.Release();

    public async Task<IReadOnlyList<float[]>> EmbedAsync(
        IReadOnlyList<string> texts, EmbeddingInputType inputType, CancellationToken cancellationToken)
    {
        if (Interlocked.Increment(ref _calls) == 2)
        {
            _secondCallStarted.SetResult();
            await _gate.WaitAsync(cancellationToken);
        }

        return await _fake.EmbedAsync(texts, inputType, cancellationToken);
    }
}

/// <summary>
/// The Fake embedder, with chosen calls failing (1-based), recording every request. A failing call throws
/// <paramref name="failure"/>'s exception, or an <see cref="HttpRequestException"/> by default.
/// </summary>
internal sealed class ScriptedEmbedder(Func<int, bool> failOnCall, Func<Exception>? failure = null) : IEmbeddingProvider
{
    private readonly FakeEmbeddingProvider _fake = new(Options.Create(new EmbeddingOptions()));
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public ConcurrentQueue<(EmbeddingInputType InputType, int Count)> Requests { get; } = new();

    public Task<IReadOnlyList<float[]>> EmbedAsync(
        IReadOnlyList<string> texts, EmbeddingInputType inputType, CancellationToken cancellationToken)
    {
        var call = Interlocked.Increment(ref _calls);
        Requests.Enqueue((inputType, texts.Count));
        if (failOnCall(call))
        {
            throw failure?.Invoke() ?? new HttpRequestException("Simulated embedding outage.");
        }

        return _fake.EmbedAsync(texts, inputType, cancellationToken);
    }
}
