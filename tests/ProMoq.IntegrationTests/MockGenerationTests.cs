using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;
using ProMoq.Web.Mocks;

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
            q.Options.Should().Equal(FakeQuestionGenerator.Options);
            q.CorrectOptionIndex.Should().Be(FakeQuestionGenerator.CorrectOptionIndex);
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
