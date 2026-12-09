using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;
using ProMoq.Web.Mocks;
using ProMoq.Web.Retrieval;

namespace ProMoq.IntegrationTests;

/// <summary>Hosts, start and wait helpers for mock generation.</summary>
internal static class MockTestSupport
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// A host on the shared database whose retrieval is <paramref name="retriever"/>, and optionally another generator.
    /// The generation queue lives in this host, so start and watch mocks through its services.
    /// </summary>
    public static WebApplicationFactory<Program> WithMockHost(
        this PostgresAppFactory factory,
        IPassageRetriever retriever,
        IQuestionGenerator? generator = null,
        params (string Key, string Value)[] settings) =>
        factory.WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IRandomSource>(new SeededRandomSource());
                services.AddSingleton(retriever);
                if (generator is not null)
                {
                    services.AddSingleton(generator);
                }
            });
        });

    public static async Task<Guid> StartMockAsync(this IServiceProvider services, int count)
    {
        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IMockGenerator>().StartAsync(count, CancellationToken.None);
        result.Started.Should().BeTrue(result.Error);
        return result.MockId!.Value;
    }

    public static async Task<MockProgress> ProgressAsync(this IServiceProvider services, Guid mockId)
    {
        await using var scope = services.CreateAsyncScope();
        var progress = await scope.ServiceProvider.GetRequiredService<IMockGenerator>().GetProgressAsync(mockId, CancellationToken.None);
        return progress ?? throw new InvalidOperationException($"Mock {mockId} not found.");
    }

    /// <summary>
    /// Waits until <paramref name="done"/> holds, by default until the mock is Ready or Failed. Every test must reach
    /// a terminal status before its host goes: each host startup settles mocks still Generating.
    /// </summary>
    public static async Task<MockProgress> WaitForAsync(
        this IServiceProvider services, Guid mockId, Func<MockProgress, bool>? done = null)
    {
        done ??= p => p.Status is MockStatus.Ready or MockStatus.Failed;
        var deadline = DateTime.UtcNow + Timeout;
        while (true)
        {
            var progress = await services.ProgressAsync(mockId);
            if (done(progress))
            {
                return progress;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Mock {mockId} is still {progress.Status} with {progress.Passed} passed.");
            }

            await Task.Delay(50);
        }
    }
}

/// <summary>A new <c>Random(Seed)</c> per mock, so option orders are repeatable (S3.2.3).</summary>
internal sealed class SeededRandomSource : IRandomSource
{
    public const int Seed = 7;

    public Random Create() => new(Seed);

    /// <summary>
    /// The options a question generated with <paramref name="options"/> is stored with, for the seed at 1-based
    /// <paramref name="seedNumber"/> in pick order. The stub retrievers draw nothing, so seed n gets the nth permutation.
    /// </summary>
    public static IReadOnlyList<string> ExpectedOptions(IReadOnlyList<string> options, int correctIndex, long seedNumber)
    {
        var random = new Random(Seed);
        int[] order = [];
        for (var i = 1; i <= seedNumber; i++)
        {
            order = OptionShuffle.Draw(random);
        }

        return OptionShuffle.Apply(new GeneratedQuestion("Stem", options, correctIndex, "Why.", [1]), order).Options;
    }
}

/// <summary>
/// Retrieval without vectors: seeds are 1..N above <see cref="Base"/>, and each seed's related passage comes from a
/// second document. Chosen seeds return nothing, as if their document had gone.
/// </summary>
internal sealed class StubRetriever(long @base, params long[] unusableSeeds) : IPassageRetriever
{
    public const long RelatedOffset = 100_000;

    public static readonly Guid DocumentA = Guid.NewGuid();

    public static readonly Guid DocumentB = Guid.NewGuid();

    public long Base => @base;

    public Task<int> CountUsableAsync(CancellationToken cancellationToken) => Task.FromResult(50);

    public Task<IReadOnlyList<long>> PickSeedsAsync(int count, Random random, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<long>>([.. Enumerable.Range(1, count).Select(i => @base + i)]);

    public Task<IReadOnlyList<RetrievedPassage>> FindRelatedAsync(long seedPassageId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RetrievedPassage>>(unusableSeeds.Contains(seedPassageId - @base)
            ? []
            :
            [
                new(seedPassageId, DocumentA, 1, "Seed passage text.", 1),
                new(seedPassageId + RelatedOffset, DocumentB, 4, "Related passage text from another document.", 0.9),
            ]);
}

/// <summary>The Fake generator, holding every call after the first until released.</summary>
internal sealed class GatedQuestionGenerator : IQuestionGenerator
{
    private readonly FakeQuestionGenerator _fake = new();
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _calls;

    public void Release() => _released.TrySetResult();

    public async Task<GeneratedQuestion> GenerateAsync(IReadOnlyList<SourcePassage> passages, CancellationToken cancellationToken)
    {
        if (Interlocked.Increment(ref _calls) > 1)
        {
            await _released.Task.WaitAsync(cancellationToken);
        }

        return await _fake.GenerateAsync(passages, cancellationToken);
    }

    public Task<QuestionCheck> CheckAsync(
        GeneratedQuestion question, IReadOnlyList<SourcePassage> citedPassages, CancellationToken cancellationToken) =>
        _fake.CheckAsync(question, citedPassages, cancellationToken);
}
