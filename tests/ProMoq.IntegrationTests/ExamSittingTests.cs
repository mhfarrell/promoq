using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;
using ProMoq.Web.Exams;
using MockEntity = ProMoq.Web.Data.Mock;

namespace ProMoq.IntegrationTests;

/// <summary>Sitting and marking a mock on Postgres (S4.1.2, S4.1.3), from mocks seeded straight into the database.</summary>
[Collection(PostgresAppCollection.Name)]
public class ExamSittingTests(PostgresAppFactory factory)
{
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);
    private readonly SteppingClock _clock = new(Start);

    private ExamSitting Sitting => new(factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>(), _clock);

    [Fact]
    [Trait("Story", "S4.1.2 AC1")]
    public async Task S4_1_2_AC1_Unknown_mock_refused()
    {
        var result = await Sitting.StartAsync(Guid.NewGuid(), CancellationToken.None);

        result.Should().Be(new StartAttemptResult(StartAttemptStatus.MockNotFound, null, ExamMessages.MockNotFound));
        result.Started.Should().BeFalse();
    }

    [Fact]
    [Trait("Story", "S4.1.2 AC1")]
    public async Task S4_1_2_AC1_Generating_refused()
    {
        // No host starts between seeding and starting, so startup recovery can't settle it first.
        var mockId = await SeedMockAsync(MockStatus.Generating, 0, 1);

        var result = await Sitting.StartAsync(mockId, CancellationToken.None);

        result.Should().Be(new StartAttemptResult(StartAttemptStatus.StillGenerating, null, ExamMessages.StillGenerating));
        (await AttemptCountAsync(mockId)).Should().Be(0);
    }

    [Fact]
    [Trait("Story", "S4.1.2 AC1")]
    public async Task S4_1_2_AC1_Empty_mocks_refused()
    {
        var failed = await SeedMockAsync(MockStatus.Failed);
        var readyButEmpty = await SeedMockAsync(MockStatus.Ready);

        foreach (var mockId in new[] { failed, readyButEmpty })
        {
            var result = await Sitting.StartAsync(mockId, CancellationToken.None);

            result.Should().Be(new StartAttemptResult(StartAttemptStatus.NoQuestions, null, ExamMessages.NoQuestions));
            (await AttemptCountAsync(mockId)).Should().Be(0);
        }
    }

    [Fact]
    [Trait("Story", "S4.1.2 AC1, S4.1.2 AC2")]
    public async Task S4_1_2_AC1_Start_resumes()
    {
        var mockId = await SeedMockAsync(MockStatus.Ready, 0, 1, 2);

        var first = await Sitting.StartAsync(mockId, CancellationToken.None);
        var again = await Sitting.StartAsync(mockId, CancellationToken.None);

        first.Started.Should().BeTrue();
        first.Error.Should().BeNull();
        again.Should().Be(first, "opening the mock again resumes the same sitting");
        var stored = await StoredAttemptAsync(first.AttemptId!.Value);
        stored.Should().BeEquivalentTo(new { MockId = mockId, StartedAt = Start, SubmittedAt = (DateTimeOffset?)null, CorrectCount = (int?)null, QuestionCount = 3 });
        (await AttemptCountAsync(mockId)).Should().Be(1);
    }

    [Fact]
    [Trait("Story", "S4.1.2 AC1")]
    public async Task S4_1_2_AC1_Parallel_starts_one()
    {
        var mockId = await SeedMockAsync(MockStatus.Ready, 0, 1);
        var sitting = Sitting;

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => sitting.StartAsync(mockId, CancellationToken.None))));

        results.Should().AllSatisfy(r => r.Started.Should().BeTrue());
        results.Select(r => r.AttemptId).Distinct().Should().ContainSingle();
        (await AttemptCountAsync(mockId)).Should().Be(1);
    }

    [Fact]
    [Trait("Story", "S4.1.2 AC1")]
    public async Task S4_1_2_AC1_Lost_race_resumes()
    {
        // Another start has inserted but not committed: this start's insert waits on the unique index, then loses.
        var mockId = await SeedMockAsync(MockStatus.Ready, 0, 1);
        var winner = Guid.NewGuid();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Attempts.Add(new Attempt { Id = winner, MockId = mockId, StartedAt = Start, QuestionCount = 2 });
        await db.SaveChangesAsync();

        var start = Sitting.StartAsync(mockId, CancellationToken.None);
        await WaitForBlockedAsync(db);
        await transaction.CommitAsync();

        (await start).Should().Be(new StartAttemptResult(StartAttemptStatus.Started, winner, null));
        (await AttemptCountAsync(mockId)).Should().Be(1);
    }

    [Fact]
    [Trait("Story", "S4.1.2 AC1")]
    public async Task S4_1_2_AC1_View_in_stored_order()
    {
        var mockId = await SeedMockAsync(MockStatus.Ready, 3, 0, 2);
        var attemptId = await StartAsync(mockId);

        var view = await Sitting.GetAsync(attemptId, CancellationToken.None);

        view.Should().NotBeNull();
        view!.AttemptId.Should().Be(attemptId);
        view.MockId.Should().Be(mockId);
        view.Questions.Select(q => q.Number).Should().Equal(1, 2, 3);
        view.Questions.Should().AllSatisfy(q =>
        {
            q.Stem.Should().Be(StemOf(q.Number));
            q.Options.Should().Equal(OptionsOf(q.Number), "options keep their stored order, never reshuffled");
            q.SelectedOptionIndex.Should().BeNull();
        });
        view.Submitted.Should().BeFalse();
        view.Score.Should().BeNull("nothing is marked before submit");
        view.UnansweredCount.Should().Be(3);
        (await Sitting.GetAsync(Guid.NewGuid(), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    [Trait("Story", "S4.1.2 AC2")]
    public async Task S4_1_2_AC2_Selection_is_kept()
    {
        var mockId = await SeedMockAsync(MockStatus.Ready, 0, 1, 2);
        var attemptId = await StartAsync(mockId);
        var sitting = Sitting;

        (await sitting.SaveAnswerAsync(attemptId, 1, 2, CancellationToken.None)).Should().Be(SaveAnswerOutcome.Saved);
        (await SelectionsAsync(attemptId)).Should().Equal(2, null, null);
        await ViewShowsAsync(sitting, attemptId, 2, [2, null, null]);

        (await sitting.SaveAnswerAsync(attemptId, 1, 3, CancellationToken.None)).Should().Be(SaveAnswerOutcome.Saved);
        (await sitting.SaveAnswerAsync(attemptId, 2, 0, CancellationToken.None)).Should().Be(SaveAnswerOutcome.Saved);
        (await SelectionsAsync(attemptId)).Should().Equal(3, 0, null);
        await ViewShowsAsync(sitting, attemptId, 1, [3, 0, null]);

        (await sitting.SaveAnswerAsync(attemptId, 1, null, CancellationToken.None)).Should().Be(SaveAnswerOutcome.Saved);
        (await sitting.SaveAnswerAsync(attemptId, 3, null, CancellationToken.None)).Should().Be(SaveAnswerOutcome.Saved);
        (await SelectionsAsync(attemptId)).Should().Equal(null, 0, null);
        await ViewShowsAsync(sitting, attemptId, 2, [null, 0, null]);
        (await AnswerRowsAsync(attemptId)).Should().Be(1, "clearing a selection deletes its row");
    }

    /// <summary>The sitting view (what the page reads) shows the stored selections and unanswered count.</summary>
    private static async Task ViewShowsAsync(ExamSitting sitting, Guid attemptId, int unanswered, int?[] selections)
    {
        var view = await sitting.GetAsync(attemptId, CancellationToken.None);
        view.Should().NotBeNull();
        view!.Questions.Select(q => q.SelectedOptionIndex).Should().Equal(selections);
        view.UnansweredCount.Should().Be(unanswered);
    }

    [Fact]
    [Trait("Story", "S4.1.2 AC2")]
    public async Task S4_1_2_AC2_Bad_input_refused()
    {
        var mockId = await SeedMockAsync(MockStatus.Ready, 0, 1, 2);
        var otherMock = await SeedMockAsync(MockStatus.Ready, 0, 1, 2, 3, 0);
        var attemptId = await StartAsync(mockId);
        await StartAsync(otherMock);
        var sitting = Sitting;

        (await sitting.SaveAnswerAsync(Guid.NewGuid(), 1, 0, CancellationToken.None)).Should().Be(SaveAnswerOutcome.AttemptNotFound);
        foreach (var number in new[] { 0, -1, 4, 5 })
        {
            // 5 exists, but only in the other mock.
            (await sitting.SaveAnswerAsync(attemptId, number, 0, CancellationToken.None)).Should().Be(SaveAnswerOutcome.InvalidQuestion);
        }

        foreach (var option in new[] { -1, 4, int.MaxValue })
        {
            (await sitting.SaveAnswerAsync(attemptId, 1, option, CancellationToken.None)).Should().Be(SaveAnswerOutcome.InvalidOption);
        }

        (await AnswerRowsAsync(attemptId)).Should().Be(0);
    }

    [Fact]
    [Trait("Story", "S4.1.3 AC2")]
    public async Task S4_1_3_AC2_Submit_locks_marks()
    {
        var mockId = await SeedMockAsync(MockStatus.Ready, 0, 3, 1, 2);
        var attemptId = await StartAsync(mockId);
        var sitting = Sitting;
        await sitting.SaveAnswerAsync(attemptId, 1, 0, CancellationToken.None); // right
        await sitting.SaveAnswerAsync(attemptId, 2, 1, CancellationToken.None); // wrong
        await sitting.SaveAnswerAsync(attemptId, 3, 1, CancellationToken.None); // right; 4 unanswered

        var score = await sitting.SubmitAsync(attemptId, CancellationToken.None);

        score.Should().Be(new AttemptScore(2, 4), "the unanswered question counts as wrong");
        score!.Percent.Should().Be(50);
        var stored = await StoredAttemptAsync(attemptId);
        stored.SubmittedAt.Should().Be(_clock.Issued[^1]);
        stored.CorrectCount.Should().Be(2);

        (await sitting.SaveAnswerAsync(attemptId, 2, 3, CancellationToken.None)).Should().Be(SaveAnswerOutcome.Locked);
        (await sitting.SaveAnswerAsync(attemptId, 4, 2, CancellationToken.None)).Should().Be(SaveAnswerOutcome.Locked);
        (await sitting.SaveAnswerAsync(attemptId, 1, null, CancellationToken.None)).Should().Be(SaveAnswerOutcome.Locked);
        (await SelectionsAsync(attemptId)).Should().Equal(0, 1, 1, null);

        var view = await sitting.GetAsync(attemptId, CancellationToken.None);
        view!.Submitted.Should().BeTrue();
        view.Score.Should().Be(new AttemptScore(2, 4));
    }

    [Fact]
    [Trait("Story", "S4.1.3 AC3")]
    public async Task S4_1_3_AC3_Resubmit_same_score()
    {
        var mockId = await SeedMockAsync(MockStatus.Ready, 2, 2, 0);
        var attemptId = await StartAsync(mockId);
        var sitting = Sitting;
        await sitting.SaveAnswerAsync(attemptId, 1, 2, CancellationToken.None);
        await sitting.SaveAnswerAsync(attemptId, 3, 1, CancellationToken.None);

        var first = await sitting.SubmitAsync(attemptId, CancellationToken.None);
        var before = await StoredAttemptAsync(attemptId);
        var second = await sitting.SubmitAsync(attemptId, CancellationToken.None);
        var after = await StoredAttemptAsync(attemptId);

        first.Should().Be(new AttemptScore(1, 3));
        second.Should().Be(first);
        after.Should().BeEquivalentTo(before, "submitting again changes nothing");
        (await sitting.SubmitAsync(Guid.NewGuid(), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    [Trait("Story", "S4.1.3 AC3")]
    public async Task S4_1_3_AC3_Double_submit_once()
    {
        var mockId = await SeedMockAsync(MockStatus.Ready, 1, 1, 1, 1);
        var attemptId = await StartAsync(mockId);
        var sitting = Sitting;
        await sitting.SaveAnswerAsync(attemptId, 1, 1, CancellationToken.None);
        await sitting.SaveAnswerAsync(attemptId, 2, 1, CancellationToken.None);
        await sitting.SaveAnswerAsync(attemptId, 3, 0, CancellationToken.None);
        var stampsBefore = _clock.Issued.Count;

        var scores = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => Task.Run(() => sitting.SubmitAsync(attemptId, CancellationToken.None))));

        scores.Should().AllBeEquivalentTo(new AttemptScore(2, 4));
        _clock.Issued.Should().HaveCount(stampsBefore + 1, "only one submit marks and stamps the attempt");
        var stored = await StoredAttemptAsync(attemptId);
        stored.SubmittedAt.Should().Be(_clock.Issued[^1]);
        stored.CorrectCount.Should().Be(2);
    }

    [Fact]
    [Trait("Story", "S4.1.3 AC2")]
    public async Task S4_1_3_AC2_Lock_blocks_save()
    {
        var mockId = await SeedMockAsync(MockStatus.Ready, 0, 1);
        var attemptId = await StartAsync(mockId);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await LockAsync(db, attemptId);

        var save = Sitting.SaveAnswerAsync(attemptId, 1, 0, CancellationToken.None);
        await WaitForBlockedAsync(db);
        save.IsCompleted.Should().BeFalse("the save waits for the attempt row");

        // A submit lands while the save waits: once it commits, the save must see the lock.
        await db.Attempts.Where(a => a.Id == attemptId).ExecuteUpdateAsync(
            s => s.SetProperty(a => a.SubmittedAt, Start).SetProperty(a => a.CorrectCount, 0));
        await transaction.CommitAsync();

        (await save).Should().Be(SaveAnswerOutcome.Locked);
        (await AnswerRowsAsync(attemptId)).Should().Be(0, "no save lands after SubmittedAt is set");
    }

    [Fact]
    [Trait("Story", "S4.1.3 AC2")]
    public async Task S4_1_3_AC2_Submit_waits_save()
    {
        var mockId = await SeedMockAsync(MockStatus.Ready, 0, 1);
        var attemptId = await StartAsync(mockId);
        var questionId = await QuestionIdAsync(mockId, 2);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await LockAsync(db, attemptId);

        var submit = Sitting.SubmitAsync(attemptId, CancellationToken.None);
        await WaitForBlockedAsync(db);
        submit.IsCompleted.Should().BeFalse("the submit waits for the attempt row");

        // A save in flight when submit is pressed: it commits first, so it's marked.
        db.AttemptAnswers.Add(new AttemptAnswer { AttemptId = attemptId, MockQuestionId = questionId, SelectedOptionIndex = 1 });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        (await submit).Should().Be(new AttemptScore(1, 2));
        (await StoredAttemptAsync(attemptId)).CorrectCount.Should().Be(1);
    }

    [Fact]
    [Trait("Story", "S4.1.3 AC2")]
    public async Task S4_1_3_AC2_Saves_race_submit()
    {
        const int questions = 6;
        var sitting = Sitting;
        for (var round = 0; round < 5; round++)
        {
            var mockId = await SeedMockAsync(MockStatus.Ready, [.. Enumerable.Repeat(0, questions)]);
            var attemptId = await StartAsync(mockId);
            for (var number = 1; number <= questions; number++)
            {
                await sitting.SaveAnswerAsync(attemptId, number, 1, CancellationToken.None); // all wrong
            }

            // Every save turns a wrong answer right, racing one submit.
            using var go = new ManualResetEventSlim();
            var saves = Enumerable.Range(1, questions)
                .Select(number => Task.Run(() =>
                {
                    go.Wait();
                    return sitting.SaveAnswerAsync(attemptId, number, 0, CancellationToken.None);
                }))
                .ToList();
            var submit = Task.Run(() =>
            {
                go.Wait();
                return sitting.SubmitAsync(attemptId, CancellationToken.None);
            });
            go.Set();

            var outcomes = await Task.WhenAll(saves);
            var score = await submit;

            outcomes.Should().OnlyContain(o => o == SaveAnswerOutcome.Saved || o == SaveAnswerOutcome.Locked);
            var saved = outcomes.Count(o => o == SaveAnswerOutcome.Saved);
            score.Should().Be(new AttemptScore(saved, questions), "a save is either marked or refused, never lost");
            (await StoredAttemptAsync(attemptId)).CorrectCount.Should().Be(saved);
            (await SelectionsAsync(attemptId)).Count(s => s == 0).Should().Be(saved, "nothing changed after the submit");
        }
    }

    [Fact]
    [Trait("Story", "S4.1.2 AC3, D2 (E5 review)")]
    public async Task S4_1_2_AC3_No_AI_while_sitting()
    {
        var mockId = await SeedMockAsync(MockStatus.Ready, 1, 3);
        var generator = new Mock<IQuestionGenerator>(MockBehavior.Strict);
        var embedder = new Mock<IEmbeddingProvider>(MockBehavior.Strict);
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(generator.Object);
            services.AddSingleton(embedder.Object);
        }));
        var sitting = host.Services.GetRequiredService<IExamSitting>();
        using var client = host.CreateClient();
        // An unknown source passage renders its not-found state in the page, so it's still a 200.
        string[] pages = ["/", "/library", "/mocks/new", $"/mocks/new?mock={mockId}", $"/mocks/{mockId}", "/results", "/sources/987654321"];

        var started = await sitting.StartAsync(mockId, CancellationToken.None);
        started.Started.Should().BeTrue(started.Error);
        var attemptId = started.AttemptId!.Value;
        (await sitting.GetAsync(attemptId, CancellationToken.None)).Should().NotBeNull();
        (await sitting.SaveAnswerAsync(attemptId, 1, 1, CancellationToken.None)).Should().Be(SaveAnswerOutcome.Saved);
        foreach (var page in pages)
        {
            // Every page, including the sitting page itself, renders without calling a provider.
            var response = await client.GetAsync(page);
            response.StatusCode.Should().Be(HttpStatusCode.OK, page);
        }

        // The sitting page really loaded the mock, and shows no explanation before submit.
        var sittingPage = await (await client.GetAsync($"/mocks/{mockId}")).Content.ReadAsStringAsync();
        sittingPage.Should().Contain(StemOf(1)).And.Contain("Question 1 of 2");
        sittingPage.Should().NotContain("data-testid=\"load-error\"");
        sittingPage.Should().NotContain(SeededExplanation);

        var review = host.Services.GetRequiredService<IAttemptReview>();
        (await review.GetAsync(attemptId, CancellationToken.None)).Status.Should().Be(AttemptReviewStatus.NotSubmitted);
        // Markers and ASCII only: the page's fixed text and marks are HTML-encoded in the prerendered body.
        var early = await (await client.GetAsync($"/results/{attemptId}")).Content.ReadAsStringAsync();
        early.Should().Contain("data-testid=\"not-submitted\"");
        early.Should().NotContain(SeededExplanation);

        (await sitting.SubmitAsync(attemptId, CancellationToken.None)).Should().Be(new AttemptScore(1, 2));
        (await sitting.GetAsync(attemptId, CancellationToken.None))!.Submitted.Should().BeTrue();
        var submitted = await client.GetAsync($"/mocks/{mockId}");
        submitted.StatusCode.Should().Be(HttpStatusCode.OK);
        (await submitted.Content.ReadAsStringAsync()).Should().Contain("1 / 2");

        // Reviewing the marked attempt reads stored data only (E5).
        (await review.ListAsync(CancellationToken.None)).Should().Contain(a => a.AttemptId == attemptId);
        var reviewed = await review.GetAsync(attemptId, CancellationToken.None);
        reviewed.Status.Should().Be(AttemptReviewStatus.Found);
        reviewed.Review!.Score.Should().Be(new AttemptScore(1, 2));
        var results = await client.GetAsync($"/results/{attemptId}");
        results.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await results.Content.ReadAsStringAsync();
        body.Should().Contain("Score: 1 / 2 (50%)");
        body.Should().Contain(SeededExplanation, "the pre-submit NotContain is not vacuous");
        body.Should().NotContain("data-testid=\"load-error\"");
        var list = await (await client.GetAsync("/results")).Content.ReadAsStringAsync();
        list.Should().Contain($"href=\"results/{attemptId:D}\"");
        list.Should().NotContain("data-testid=\"load-error\"");

        generator.VerifyNoOtherCalls();
        embedder.VerifyNoOtherCalls();
    }

    private const string SeededExplanation = "Because the passage says so.";

    private static string StemOf(int number) => $"Question {number}: which option is right?";

    // Deliberately not alphabetical, so a sort or reshuffle would show.
    private static List<string> OptionsOf(int number) => [$"Delta {number}", $"Alpha {number}", $"Charlie {number}", $"Bravo {number}"];

    /// <summary>A mock with one question per entry of <paramref name="correctIndexes"/>, inserted in reverse number order.</summary>
    private async Task<Guid> SeedMockAsync(MockStatus status, params int[] correctIndexes)
    {
        var mock = new MockEntity
        {
            Id = Guid.NewGuid(),
            CreatedAt = Start,
            RequestedCount = Math.Max(5, correctIndexes.Length),
            Status = status,
            GeneratedCount = correctIndexes.Length,
            PassedCount = correctIndexes.Length,
            FailureReason = status == MockStatus.Failed ? "Nothing passed." : null,
            Questions =
            [
                .. correctIndexes
                    .Select((correct, i) => new MockQuestion
                    {
                        Number = i + 1,
                        Stem = StemOf(i + 1),
                        Options = OptionsOf(i + 1),
                        CorrectOptionIndex = correct,
                        Explanation = SeededExplanation,
                    })
                    .Reverse(),
            ],
        };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Mocks.Add(mock);
        await db.SaveChangesAsync();
        return mock.Id;
    }

    private async Task<Guid> StartAsync(Guid mockId)
    {
        var result = await Sitting.StartAsync(mockId, CancellationToken.None);
        result.Started.Should().BeTrue(result.Error);
        return result.AttemptId!.Value;
    }

    private async Task<Attempt> StoredAttemptAsync(Guid attemptId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Attempts.AsNoTracking().SingleAsync(a => a.Id == attemptId);
    }

    private async Task<int> AttemptCountAsync(Guid mockId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Attempts.CountAsync(a => a.MockId == mockId);
    }

    private async Task<int> AnswerRowsAsync(Guid attemptId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().AttemptAnswers.CountAsync(a => a.AttemptId == attemptId);
    }

    private async Task<long> QuestionIdAsync(Guid mockId, int number)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().MockQuestions
            .Where(q => q.MockId == mockId && q.Number == number)
            .Select(q => q.Id)
            .SingleAsync();
    }

    /// <summary>The stored selection per question, in question order (null when unanswered), read from the database.</summary>
    private async Task<List<int?>> SelectionsAsync(Guid attemptId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var mockId = await db.Attempts.Where(a => a.Id == attemptId).Select(a => a.MockId).SingleAsync();
        var questions = await db.MockQuestions.Where(q => q.MockId == mockId).OrderBy(q => q.Number).Select(q => q.Id).ToListAsync();
        var answers = await db.AttemptAnswers.Where(a => a.AttemptId == attemptId)
            .ToDictionaryAsync(a => a.MockQuestionId, a => a.SelectedOptionIndex);
        return [.. questions.Select(id => answers.TryGetValue(id, out var selected) ? selected : (int?)null)];
    }

    private static Task LockAsync(AppDbContext db, Guid attemptId) =>
        db.Attempts.FromSql($"""SELECT * FROM "Attempts" WHERE "Id" = {attemptId} FOR UPDATE""").AsNoTracking().ToListAsync();

    /// <summary>Waits until another connection is queued on a row lock (the tests in this collection run one at a time).</summary>
    private static async Task WaitForBlockedAsync(AppDbContext db)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM pg_locks WHERE NOT granted""").SingleAsync() == 0)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Nothing waited on the attempt row lock.");
            }

            await Task.Delay(20);
        }
    }

    /// <summary>A clock that moves on a second per reading, keeping every time it hands out.</summary>
    private sealed class SteppingClock(DateTimeOffset start) : TimeProvider
    {
        private readonly List<DateTimeOffset> _issued = [];
        private readonly Lock _gate = new();

        public IReadOnlyList<DateTimeOffset> Issued
        {
            get
            {
                lock (_gate)
                {
                    return [.. _issued];
                }
            }
        }

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                var now = start.AddSeconds(_issued.Count);
                _issued.Add(now);
                return now;
            }
        }
    }
}
