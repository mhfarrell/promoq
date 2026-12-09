using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;
using ProMoq.Web.Mocks;
using ProMoq.Web.Retrieval;

namespace ProMoq.IntegrationTests;

/// <summary>Mock generation end to end on Postgres, with stub retrieval and the Fake generator.</summary>
[Collection(PostgresAppCollection.Name)]
public class MockGenerationTests(PostgresAppFactory factory)
{
    [Fact]
    [Trait("Story", "S3.2.1 AC2, S3.2.3 AC4")]
    public async Task S3_2_3_AC4_Sources_from_two_documents_and_counts_are_stored()
    {
        // Seeds 2 and 5 have gone, so they're rejected; the rest pass, saved by 3 workers at once.
        var retriever = new StubRetriever(9_100_000, unusableSeeds: [2, 5]);
        using var host = factory.WithMockHost(retriever);

        var id = await host.Services.StartMockAsync(8);
        var progress = await host.Services.WaitForAsync(id);

        progress.Should().BeEquivalentTo(new { Status = MockStatus.Ready, Requested = 8, Generated = 6, Passed = 6, Rejected = 2, FailureReason = (string?)null });
        progress.CanStart.Should().BeTrue();

        var questions = await QuestionsAsync(id);
        questions.Select(q => q.Number).Should().Equal(1, 2, 3, 4, 5, 6);
        questions.Should().AllSatisfy(q =>
        {
            q.Stem.Should().Be(FakeQuestionGenerator.Stem);
            q.Options.Should().Equal(SeededRandomSource.ExpectedOptions(
                FakeQuestionGenerator.Options, FakeQuestionGenerator.CorrectOptionIndex, SeedOf(q, retriever.Base)));
            q.Options[q.CorrectOptionIndex].Should().Be(FakeQuestionGenerator.Options[FakeQuestionGenerator.CorrectOptionIndex]);
            q.Explanation.Should().Be(FakeQuestionGenerator.Explanation);
            q.Sources.Should().HaveCount(2);
            var seed = q.Sources.Min(s => s.PassageId);
            q.Sources.Select(s => s.PassageId).Should().BeEquivalentTo(
                new[] { seed, seed + StubRetriever.RelatedOffset }, "the seed's document and the related one are both cited");
        });
        questions.Select(q => q.Sources.Min(s => s.PassageId) - retriever.Base)
            .Should().BeEquivalentTo(new long[] { 1, 3, 4, 6, 7, 8 });
    }

    [Fact]
    [Trait("Story", "S3.2.3 AC3")]
    public async Task S3_2_3_AC3_Nothing_passing_fails_it()
    {
        var retriever = new StubRetriever(9_300_000, unusableSeeds: [1, 2, 3, 4, 5]);
        using var host = factory.WithMockHost(retriever);

        var id = await host.Services.StartMockAsync(5);
        var progress = await host.Services.WaitForAsync(id);

        progress.Should().BeEquivalentTo(new { Status = MockStatus.Failed, Requested = 5, Generated = 0, Passed = 0, Rejected = 5, FailureReason = MockMessages.NoneGenerated });
        progress.CanStart.Should().BeFalse();
        (await QuestionsAsync(id)).Should().BeEmpty();
    }

    [Fact]
    [Trait("Story", "S3.2.5 AC1")]
    public async Task S3_2_5_AC1_No_credit_stored()
    {
        using var host = factory.WithMockHost(new StubRetriever(9_500_000), new NoCreditGenerator());

        var id = await host.Services.StartMockAsync(5);
        var progress = await host.Services.WaitForAsync(id);

        progress.Should().BeEquivalentTo(new { Status = MockStatus.Failed, Generated = 0, Passed = 0, Rejected = 5, FailureReason = MockMessages.NoCredit });
    }

    [Fact]
    [Trait("Story", "S3.2.4 AC1")]
    public async Task S3_2_4_AC1_Progress_is_readable_while_generating()
    {
        var generator = new GatedQuestionGenerator();
        using var host = factory.WithMockHost(
            new StubRetriever(9_200_000), generator, ("Generation:MaxParallel", "1"));

        var id = await host.Services.StartMockAsync(5);
        try
        {
            var midway = await host.Services.WaitForAsync(id, p => p.Passed == 1);

            midway.Status.Should().Be(MockStatus.Generating);
            midway.Requested.Should().Be(5);
            midway.CanStart.Should().BeFalse();
            (await QuestionsAsync(id)).Should().ContainSingle("the first question is saved as soon as it passes");
        }
        finally
        {
            generator.Release();
        }

        var done = await host.Services.WaitForAsync(id);
        done.Status.Should().Be(MockStatus.Ready);
        done.Passed.Should().Be(5);
    }

    [Fact]
    [Trait("Story", "S3.2.4 AC2")]
    public async Task S3_2_4_AC2_Startup_keeps_what_passed_and_fails_the_rest()
    {
        var withPassed = await SeedAsync(passed: 2);
        var withNone = await SeedAsync(passed: 0);
        var ready = await SeedAsync(passed: 3, MockStatus.Ready);

        using (var restarted = factory.WithHost())
        {
            _ = restarted.Server; // Startup runs the recovery before serving.
        }

        var kept = await StoredProgressAsync(withPassed);
        kept.Status.Should().Be(MockStatus.Ready);
        kept.CanStart.Should().BeTrue();

        var failed = await StoredProgressAsync(withNone);
        failed.Status.Should().Be(MockStatus.Failed);
        failed.FailureReason.Should().Be(MockMessages.Interrupted);

        (await StoredProgressAsync(ready)).Status.Should().Be(MockStatus.Ready);
    }

    [Fact]
    [Trait("Story", "S3.2.1 AC2, S3.2.3 AC2, S3.2.3 AC3, S3.2.3 AC4")]
    public async Task S3_2_3_AC3_Rejected_after_generating()
    {
        // Seeds 1 and 2 share a related passage; 3 and 5 fail the model check; 4 cites an invented passage.
        var retriever = new SharingRetriever(9_400_000, sharedBy: [1, 2]);
        var generator = new ScriptedGenerator(retriever.Base, failCheck: [3, 5], invent: 4);
        using var host = factory.WithMockHost(retriever, generator);

        var id = await host.Services.StartMockAsync(6);
        var progress = await host.Services.WaitForAsync(id);

        progress.Should().BeEquivalentTo(new { Status = MockStatus.Ready, Requested = 6, Generated = 6, Passed = 3, Rejected = 3 });
        progress.Generated.Should().BeGreaterThan(progress.Passed);

        var questions = await QuestionsAsync(id);
        questions.Select(q => SeedOf(q, retriever.Base)).Should().BeEquivalentTo(new long[] { 1, 2, 6 }, "no row for a rejected seed");
        questions.Should().AllSatisfy(q =>
        {
            q.Options.Should().Equal(SeededRandomSource.ExpectedOptions(ScriptedGenerator.Options, 2, SeedOf(q, retriever.Base)));
            q.Options[q.CorrectOptionIndex].Should().Be("Gamma");
        });
        questions.Select(q => q.CorrectOptionIndex).Distinct().Should().HaveCountGreaterThan(1, "the options are shuffled");
        questions.Where(q => SeedOf(q, retriever.Base) <= 2).Should().HaveCount(2).And.AllSatisfy(q =>
            q.Sources.Select(s => s.PassageId).Should().Contain(retriever.SharedId));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sharing = await db.Set<MockQuestionSource>().Where(s => s.PassageId == retriever.SharedId).CountAsync();
        sharing.Should().Be(2, "one passage backs two stored questions");
    }

    [Fact]
    [Trait("Story", "S3.2.4 AC2")]
    public async Task S3_2_4_AC2_Settle_keeps_passed()
    {
        var store = factory.Services.GetRequiredService<IMockStore>();
        var withPassed = await store.CreateAsync(3, CancellationToken.None);
        await store.SavePassedAsync(withPassed, new GeneratedQuestion("Stem?", ScriptedGenerator.Options, 2, "Why.", [9_600_001]), CancellationToken.None);
        await store.RecordRejectedAsync(withPassed, generated: true, CancellationToken.None);
        var withNone = await store.CreateAsync(3, CancellationToken.None);
        await store.RecordRejectedAsync(withNone, generated: true, CancellationToken.None);

        await store.SettleAsync(withPassed, MockMessages.Unexpected);
        await store.SettleAsync(withNone, MockMessages.Unexpected);

        var kept = await StoredProgressAsync(withPassed);
        kept.Should().BeEquivalentTo(new { Status = MockStatus.Ready, Passed = 1, Rejected = 1, FailureReason = (string?)null });
        kept.CanStart.Should().BeTrue();
        (await QuestionsAsync(withPassed)).Should().ContainSingle().Which.CorrectOptionIndex.Should().Be(2);

        var failed = await StoredProgressAsync(withNone);
        failed.Should().BeEquivalentTo(new { Status = MockStatus.Failed, Passed = 0, FailureReason = MockMessages.Unexpected });
    }

    private static long SeedOf(MockQuestion question, long @base) => question.Sources.Min(s => s.PassageId) - @base;

    // The shared host has no retrieval, so read through the store rather than IMockGenerator.
    private async Task<MockProgress> StoredProgressAsync(Guid mockId) =>
        (await factory.Services.GetRequiredService<IMockStore>().GetProgressAsync(mockId, CancellationToken.None))!;

    private async Task<List<MockQuestion>> QuestionsAsync(Guid mockId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.MockQuestions
            .AsNoTracking()
            .Include(q => q.Sources)
            .Where(q => q.MockId == mockId)
            .OrderBy(q => q.Number)
            .ToListAsync();
    }

    private async Task<Guid> SeedAsync(int passed, MockStatus status = MockStatus.Generating)
    {
        var mock = new Mock
        {
            Id = Guid.NewGuid(),
            CreatedAt = DateTimeOffset.UtcNow,
            RequestedCount = 5,
            Status = status,
            GeneratedCount = passed,
            PassedCount = passed,
        };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Mocks.Add(mock);
        await db.SaveChangesAsync();
        return mock.Id;
    }
}

/// <summary>Seeds 1..N above <see cref="Base"/>; each has its own related passage, except that chosen seeds share one.</summary>
internal sealed class SharingRetriever(long @base, params long[] sharedBy) : IPassageRetriever
{
    public long Base => @base;

    public long SharedId => @base + 99_999;

    public Task<int> CountUsableAsync(CancellationToken cancellationToken) => Task.FromResult(50);

    public Task<IReadOnlyList<long>> PickSeedsAsync(int count, Random random, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<long>>([.. Enumerable.Range(1, count).Select(i => @base + i)]);

    public Task<IReadOnlyList<RetrievedPassage>> FindRelatedAsync(long seedPassageId, CancellationToken cancellationToken)
    {
        var related = sharedBy.Contains(seedPassageId - @base) ? SharedId : seedPassageId + StubRetriever.RelatedOffset;
        return Task.FromResult<IReadOnlyList<RetrievedPassage>>(
        [
            new(seedPassageId, StubRetriever.DocumentA, 1, "Seed passage text.", 1),
            new(related, StubRetriever.DocumentB, 4, "Related passage text.", 0.9),
        ]);
    }
}

/// <summary>
/// Marks option C (index 2) correct and cites every passage it's given, except that one seed cites an invented ID on
/// every attempt, and chosen seeds fail the model check.
/// </summary>
internal sealed class ScriptedGenerator(long @base, long[] failCheck, long invent) : IQuestionGenerator
{
    public static readonly IReadOnlyList<string> Options = ["Alpha", "Beta", "Gamma", "Delta"];

    public Task<GeneratedQuestion> GenerateAsync(IReadOnlyList<SourcePassage> passages, CancellationToken cancellationToken)
    {
        IReadOnlyList<long> cited = passages[0].Id - @base == invent
            ? [passages[0].Id, 1]
            : [.. passages.Select(p => p.Id)];
        return Task.FromResult(new GeneratedQuestion("Which option is right?", Options, 2, "Because the passage says so.", cited));
    }

    public Task<QuestionCheck> CheckAsync(
        GeneratedQuestion question, IReadOnlyList<SourcePassage> citedPassages, CancellationToken cancellationToken) =>
        Task.FromResult(failCheck.Contains(citedPassages[0].Id - @base) ? QuestionCheck.Fail("not supported") : QuestionCheck.Pass);
}

/// <summary>Every call fails as Claude does when the account's credit balance is too low (S3.2.5).</summary>
internal sealed class NoCreditGenerator : IQuestionGenerator
{
    public Task<GeneratedQuestion> GenerateAsync(IReadOnlyList<SourcePassage> passages, CancellationToken cancellationToken) =>
        Task.FromException<GeneratedQuestion>(Failure());

    public Task<QuestionCheck> CheckAsync(
        GeneratedQuestion question, IReadOnlyList<SourcePassage> citedPassages, CancellationToken cancellationToken) =>
        Task.FromException<QuestionCheck>(Failure());

    private static QuestionGenerationException Failure() =>
        new("The Claude API call failed (status 400).", null, GenerationFailureCause.NoCredit);
}
