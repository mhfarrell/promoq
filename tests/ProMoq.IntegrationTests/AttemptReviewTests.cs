using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;
using ProMoq.Web.Exams;
using MockEntity = ProMoq.Web.Data.Mock;

namespace ProMoq.IntegrationTests;

/// <summary>Results and source review on Postgres (S5.1.1, S5.1.2), from attempts seeded straight into the database.</summary>
[Collection(PostgresAppCollection.Name)]
public class AttemptReviewTests(PostgresAppFactory factory)
{
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 9, 0, 0, TimeSpan.Zero);

    private IAttemptReview Review => factory.Services.GetRequiredService<IAttemptReview>();

    [Fact]
    [Trait("Story", "S5.1.1 AC3")]
    public async Task S5_1_1_AC3_Newest_first()
    {
        var older = await SeedAttemptAsync(Start.AddHours(1), 1, Question(0, 0), Question(1, 2));
        var newest = await SeedAttemptAsync(Start.AddHours(3), 0, Question(0, 1));
        var middle = await SeedAttemptAsync(Start.AddHours(2), 2, Question(0, 0), Question(1, 1), Question(2, null));
        var unsubmitted = await SeedAttemptAsync(null, null, Question(0, 0));

        var list = await Review.ListAsync(CancellationToken.None);

        // Other tests share the database, so only this test's attempts are checked for content.
        list.Should().BeInDescendingOrder(a => a.SubmittedAt);
        list.Should().NotContain(a => a.AttemptId == unsubmitted.AttemptId, "only submitted attempts are listed");
        list.Where(a => a.AttemptId == older.AttemptId || a.AttemptId == newest.AttemptId || a.AttemptId == middle.AttemptId)
            .Should().Equal(
                new AttemptSummary(newest.AttemptId, newest.MockId, Start.AddHours(3), new AttemptScore(0, 1)),
                new AttemptSummary(middle.AttemptId, middle.MockId, Start.AddHours(2), new AttemptScore(2, 3)),
                new AttemptSummary(older.AttemptId, older.MockId, Start.AddHours(1), new AttemptScore(1, 2)));
    }

    [Fact]
    [Trait("Story", "S5.1.1 AC1")]
    public async Task S5_1_1_AC1_Refuses_unknown()
    {
        var unsubmitted = await SeedAttemptAsync(null, null, Question(0, 0));

        (await Review.GetAsync(Guid.NewGuid(), CancellationToken.None)).Should().Be(AttemptReviewResult.NotFound);
        var refused = await Review.GetAsync(unsubmitted.AttemptId, CancellationToken.None);
        refused.Status.Should().Be(AttemptReviewStatus.NotSubmitted);
        refused.Review.Should().BeNull("no correct answer or explanation leaves the server before submit");
    }

    [Fact]
    [Trait("Story", "S5.1.1 AC1, S5.1.1 AC2")]
    public async Task S5_1_1_AC2_Right_wrong_blank()
    {
        var seeded = await SeedAttemptAsync(Start, 1, Question(2, 2), Question(3, 0), Question(1, null));

        var result = await Review.GetAsync(seeded.AttemptId, CancellationToken.None);

        result.Status.Should().Be(AttemptReviewStatus.Found);
        var review = result.Review!;
        review.Should().BeEquivalentTo(new { seeded.AttemptId, seeded.MockId, SubmittedAt = Start, Score = new AttemptScore(1, 3) });
        review.Questions.Select(q => q.Number).Should().Equal(1, 2, 3);
        review.Questions.Select(q => q.SelectedOptionIndex).Should().Equal(2, 0, null);
        review.Questions.Select(q => q.CorrectOptionIndex).Should().Equal(2, 3, 1);
        review.Questions.Select(q => q.IsCorrect).Should().Equal(true, false, false);
        review.Questions.Should().AllSatisfy(q =>
        {
            q.Stem.Should().Be(StemOf(q.Number));
            q.Options.Should().Equal(OptionsOf(q.Number), "options keep their stored order");
            q.Explanation.Should().Be(ExplanationOf(q.Number));
            q.Sources.Should().BeEmpty();
        });
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC1")]
    public async Task S5_1_2_AC1_One_source()
    {
        var longText = "The femur  is the\nlongest bone. " + string.Join(' ', Enumerable.Repeat("It bears the body's weight.", 12));
        var passages = await SeedDocumentAsync("Gray's Anatomy (1918).pdf", (12, longText));
        var seeded = await SeedAttemptAsync(Start, 1, Question(0, 0, passages[0]));

        var question = (await Review.GetAsync(seeded.AttemptId, CancellationToken.None)).Review!.Questions.Single();

        var source = question.Sources.Should().ContainSingle().Subject;
        source.Should().Be(new ReviewSource(passages[0], false, "Gray's Anatomy (1918).pdf", 12, ReviewExcerpt.Create(longText)));
        source.Excerpt.Should().StartWith("The femur is the longest bone.").And.EndWith(ReviewText.Ellipsis);

        // The review's link opens that passage on the real host. Not-found is a 200 too, so check the body.
        using var client = factory.CreateClient();
        var page = await (await client.GetAsync("/" + ReviewText.SourceHref(passages[0]))).Content.ReadAsStringAsync();
        page.Should().Contain("longest bone.");
        page.Should().NotContain("data-testid=\"not-found\"");
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC2")]
    public async Task S5_1_2_AC2_Two_documents()
    {
        var bones = await SeedDocumentAsync("Bones.pdf", (7, "Bones passage."));
        var arteries = await SeedDocumentAsync("Arteries.pdf", (3, "Arteries passage."), (2, "Unused passage."));
        var seeded = await SeedAttemptAsync(Start, 0, Question(0, 1, bones[0], arteries[0]));

        var question = (await Review.GetAsync(seeded.AttemptId, CancellationToken.None)).Review!.Questions.Single();

        question.Sources.Should().Equal(
            new ReviewSource(arteries[0], false, "Arteries.pdf", 3, "Arteries passage."),
            new ReviewSource(bones[0], false, "Bones.pdf", 7, "Bones passage."));
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC2")]
    public async Task S5_1_2_AC2_Source_order()
    {
        // Ordinal name order puts "Z" before "b"; within a document, page order beats insertion order.
        var lower = await SeedDocumentAsync("b.pdf", (9, "Page nine."), (4, "Page four."));
        var upper = await SeedDocumentAsync("Z.pdf", (1, "Page one."));
        var seeded = await SeedAttemptAsync(Start, 0, Question(0, 1, lower[0], lower[1], upper[0]));

        var question = (await Review.GetAsync(seeded.AttemptId, CancellationToken.None)).Review!.Questions.Single();

        question.Sources.Select(s => s.PassageId).Should().Equal(upper[0], lower[1], lower[0]);
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC3")]
    public async Task S5_1_2_AC3_Removed()
    {
        var kept = await SeedDocumentAsync("Kept.pdf", (1, "Kept passage."), (2, "Other kept passage."));
        var doomed = await SeedDocumentAsync("Doomed.pdf", (5, "Doomed passage."));
        var seeded = await SeedAttemptAsync(Start, 1, Question(0, 0, doomed[0], kept[0]), Question(1, 0, kept[1]));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            // No foreign key from sources to passages, so the reference outlives the row.
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Passages
                .Where(p => p.Id == doomed[0])
                .ExecuteDeleteAsync();
        }

        var result = await Review.GetAsync(seeded.AttemptId, CancellationToken.None);

        result.Status.Should().Be(AttemptReviewStatus.Found, "the rest of the review still works");
        var questions = result.Review!.Questions;
        questions[0].Sources.Should().Equal(
            new ReviewSource(kept[0], false, "Kept.pdf", 1, "Kept passage."),
            new ReviewSource(doomed[0], true, null, null, null));
        questions[1].Sources.Should().Equal(new ReviewSource(kept[1], false, "Kept.pdf", 2, "Other kept passage."));
    }

    [Fact]
    [Trait("Story", "S2.3.1 AC3, S5.1.2 AC3, S2.2.3 AC3")]
    public async Task S2_3_1_AC3_Deleted_source()
    {
        var kept = await SeedDocumentAsync("Kept.pdf", (1, "Kept passage."), (2, "Other kept passage."));
        var doomed = await SeedDocumentAsync("Doomed.pdf", (5, "Doomed passage."), (6, "Second doomed passage."));
        var seeded = await SeedAttemptAsync(Start, 1, Question(0, 0, doomed[0], kept[0]), Question(1, 2, doomed[1]));
        var before = (await Review.GetAsync(seeded.AttemptId, CancellationToken.None)).Review!;
        var documentId = await DocumentOfAsync(doomed[0]);

        // Deleted for real, through the library (S2.3.1), not by removing passage rows.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IDocumentLibrary>().DeleteAsync(documentId, CancellationToken.None))
                .Should().Be(DocumentDeleteResult.Deleted);
        }

        var after = (await Review.GetAsync(seeded.AttemptId, CancellationToken.None)).Review!;

        after.Score.Should().Be(before.Score).And.Be(new AttemptScore(1, 2));
        after.Questions.Select(q => (q.SelectedOptionIndex, q.CorrectOptionIndex, q.IsCorrect)).Should()
            .Equal(before.Questions.Select(q => (q.SelectedOptionIndex, q.CorrectOptionIndex, q.IsCorrect)));
        after.Questions[0].Sources.Should().Equal(
            new ReviewSource(kept[0], false, "Kept.pdf", 1, "Kept passage."),
            new ReviewSource(doomed[0], true, null, null, null));
        after.Questions[1].Sources.Should().Equal(new ReviewSource(doomed[1], true, null, null, null));

        // Both pages on the real host. An in-page not-found is a 200 too, so check the body.
        using var client = factory.CreateClient();
        var review = await (await client.GetAsync("/" + ReviewText.ResultHref(seeded.AttemptId))).Content.ReadAsStringAsync();
        review.Should().Contain("data-testid=\"score\"").And.Contain("Score: 1 / 2 (50%)");
        review.Should().Contain("data-testid=\"source-removed\"").And.Contain("Kept.pdf");
        review.Should().NotContain("Doomed.pdf").And.NotContain("data-testid=\"load-error\"");

        var source = await (await client.GetAsync("/" + ReviewText.SourceHref(doomed[0]))).Content.ReadAsStringAsync();
        source.Should().Contain("data-testid=\"not-found\"").And.Contain("Source removed or not found");
        source.Should().NotContain("Doomed passage.");
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC1")]
    public async Task S5_1_2_AC1_Hostile_text_kept()
    {
        const string name = "<script>alert('x')</script>'; DROP TABLE \"Attempts\"; --.pdf";
        const string text = "<img src=x onerror=alert(1)> Robert'); DROP TABLE \"Passages\";-- & \"quotes\"";
        var passages = await SeedDocumentAsync(name, (1, text));
        var seeded = await SeedAttemptAsync(Start, 0, Question(0, 1, passages[0]));

        var source = (await Review.GetAsync(seeded.AttemptId, CancellationToken.None)).Review!.Questions.Single().Sources.Single();

        source.Should().Be(new ReviewSource(passages[0], false, name, 1, text), "stored text comes back as plain data, unchanged");
    }

    [Fact]
    [Trait("Story", "S5.1.2 AC1")]
    public async Task S5_1_2_Back_link_on_host()
    {
        var passages = await SeedDocumentAsync("Back.pdf", (4, "Back link passage."));
        var attemptId = Guid.NewGuid();
        using var client = factory.CreateClient();

        var page = await (await client.GetAsync($"/sources/{passages[0]}?attempt={attemptId:D}&q=3")).Content.ReadAsStringAsync();

        page.Should().Contain("Back link passage.");
        var link = Regex.Match(page, """<a\b[^>]*\bdata-testid="back-to-question"[^>]*>""");
        link.Success.Should().BeTrue("the review's query adds a link back to the question");
        Regex.Match(link.Value, """\bhref="([^"]*)""").Groups[1].Value.Should().EndWith($"results/{attemptId:D}#question-3");
    }

    [Theory]
    [Trait("Story", "S5.1.2 AC1")]
    [InlineData("attempt=nope&q=3")]
    [InlineData("attempt=7d6c2c1e-4f0a-4b8e-9a51-2f3b8d1c6e90&q=0")]
    public async Task S5_1_2_Bad_query_no_link(string query)
    {
        var passages = await SeedDocumentAsync("NoBack.pdf", (2, "No back link passage."));
        using var client = factory.CreateClient();

        var page = await (await client.GetAsync($"/sources/{passages[0]}?{query}")).Content.ReadAsStringAsync();

        page.Should().Contain("No back link passage.", "a bad query still renders the passage");
        page.Should().NotContain("data-testid=\"back-to-question\"");
    }

    [Fact]
    [Trait("Story", "E5 follow-up: prerender")]
    public async Task Prerender_state_is_capped()
    {
        var small = await SeedAttemptAsync(Start, 1, Question(0, 0), Question(1, 1));
        var large = await SeedAttemptAsync(Start, 0, [.. Enumerable.Range(0, IMockGeneratorMax).Select(_ => Question(0, 1))]);
        await InflateAsync(large.MockId);
        using var client = factory.CreateClient();

        var smallPage = await client.GetStringAsync("/" + ReviewText.ResultHref(small.AttemptId));
        var largePage = await client.GetStringAsync("/" + ReviewText.ResultHref(large.AttemptId));

        // The browser returns this state over SignalR when the circuit starts, capped at 32 KB by default: a
        // 20-question review at maximum lengths (about 290 KB encoded) must not be handed over, or the circuit
        // can't start. It still prerenders in full and loads again on the circuit.
        StateLength(largePage).Should().BeLessThan(StateLength(smallPage), "the small review is handed over, the large one isn't");
        StateLength(largePage).Should().BeLessThan(32 * 1024);
        Regex.Matches(largePage, "data-testid=\"review-question\"").Should().HaveCount(IMockGeneratorMax);
        StateLength(smallPage).Should().BeLessThan(32 * 1024);
    }

    [Fact]
    [Trait("Story", "E5 follow-up: prerender")]
    public async Task Prerender_state_at_cap()
    {
        // A 20-question review padded so its handed-over JSON lands just under the cap: the worst case still handed over.
        var seeded = await SeedAttemptAsync(Start, 0, [.. Enumerable.Range(0, IMockGeneratorMax).Select(_ => Question(0, 1))]);
        var padding = MaxBytes - await SavedReviewBytesAsync(seeded.AttemptId) - 8;
        await PadExplanationsAsync(seeded.MockId, padding);
        var jsonBytes = await SavedReviewBytesAsync(seeded.AttemptId);
        jsonBytes.Should().BeInRange(MaxBytes - 64, MaxBytes, "the case under test is a review right at the cap");
        using var client = factory.CreateClient();

        var page = await client.GetStringAsync("/" + ReviewText.ResultHref(seeded.AttemptId));

        // The circuit-start message carries the state and the root-component descriptors (HeadOutlet and Routes);
        // SignalR caps it at 32 KB by default, so the two together must leave headroom.
        var state = StateLength(page);
        var descriptors = Regex.Matches(page, "<!--Blazor:\\{.*?\\}-->", RegexOptions.Singleline).Sum(m => m.Length);
        state.Should().BeGreaterThan(MaxBytes, "a review under the cap is handed over");
        descriptors.Should().BePositive();
        (state + descriptors).Should().BeLessThan(30 * 1024, $"state {state} + descriptors {descriptors}, JSON {jsonBytes}");
    }

    private const int MaxBytes = ProMoq.Web.Components.Shared.PrerenderHandoff.MaxBytes;

    private async Task<int> SavedReviewBytesAsync(Guid attemptId)
    {
        var result = await Review.GetAsync(attemptId, CancellationToken.None);
        var saved = new ProMoq.Web.Components.Pages.AttemptResult.SavedReview(attemptId, result);
        return System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(saved, System.Text.Json.JsonSerializerOptions.Web).Length;
    }

    /// <summary>Spreads <paramref name="total"/> ASCII characters over the mock's explanations, within the validator's limit.</summary>
    private async Task PadExplanationsAsync(Guid mockId, int total)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var questions = await db.MockQuestions.Where(q => q.MockId == mockId).OrderBy(q => q.Number).ToListAsync();
        foreach (var (question, i) in questions.Select((q, i) => (q, i)))
        {
            var share = total / questions.Count + (i < total % questions.Count ? 1 : 0);
            question.Explanation += new string('x', share);
            question.Explanation.Length.Should().BeLessThanOrEqualTo(ProMoq.Web.Mocks.QuestionValidator.MaxExplanationLength);
        }

        await db.SaveChangesAsync();
    }

    private const int IMockGeneratorMax = ProMoq.Web.Mocks.IMockGenerator.MaxQuestions;

    private static int StateLength(string page)
    {
        var match = Regex.Match(page, "<!--Blazor-Server-Component-State:(.*?)-->", RegexOptions.Singleline);
        return match.Success ? match.Groups[1].Value.Length : -1;
    }

    /// <summary>Fills every question of a mock to the validator's maximum lengths.</summary>
    private async Task InflateAsync(Guid mockId)
    {
        static string Text(int length) => string.Concat(Enumerable.Repeat("long text ", length / 10 + 1))[..length];

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var question in await db.MockQuestions.Where(q => q.MockId == mockId).ToListAsync())
        {
            question.Stem = Text(ProMoq.Web.Mocks.QuestionValidator.MaxStemLength);
            question.Options = [.. Enumerable.Range(0, 4).Select(_ => Text(ProMoq.Web.Mocks.QuestionValidator.MaxOptionLength))];
            question.Explanation = Text(ProMoq.Web.Mocks.QuestionValidator.MaxExplanationLength);
        }

        await db.SaveChangesAsync();
    }

    private static string StemOf(int number) => $"Review question {number}?";

    private static List<string> OptionsOf(int number) => [$"Delta {number}", $"Alpha {number}", $"Charlie {number}", $"Bravo {number}"];

    private static string ExplanationOf(int number) => $"Explanation {number}.";

    private static SeedQuestion Question(int correct, int? selected, params long[] sources) => new(correct, selected, sources);

    private sealed record SeedQuestion(int Correct, int? Selected, long[] Sources);

    private sealed record Seeded(Guid AttemptId, Guid MockId);

    /// <summary>A document with one passage per entry (no embedding), returning the passage IDs in entry order.</summary>
    private async Task<long[]> SeedDocumentAsync(string name, params (int Page, string Text)[] passages)
    {
        var document = new Document
        {
            Id = Guid.NewGuid(),
            Name = name,
            Status = DocumentStatus.Ready,
            CreatedAt = Start,
            PageCount = 20,
            PagesProcessed = 20,
            Passages = [.. passages.Select((p, i) => new Passage { PageNumber = p.Page, Position = i, Text = p.Text })],
        };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Documents.Add(document);
        await db.SaveChangesAsync();
        return [.. document.Passages.Select(p => p.Id)];
    }

    private async Task<Guid> DocumentOfAsync(long passageId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Passages
            .Where(p => p.Id == passageId)
            .Select(p => p.DocumentId)
            .SingleAsync();
    }

    /// <summary>
    /// A Ready mock with one question per entry (inserted in reverse number order) and an attempt on it, submitted at
    /// <paramref name="submittedAt"/> (null: still being sat), with each entry's selection saved.
    /// </summary>
    private async Task<Seeded> SeedAttemptAsync(DateTimeOffset? submittedAt, int? correctCount, params SeedQuestion[] questions)
    {
        var mock = new MockEntity
        {
            Id = Guid.NewGuid(),
            CreatedAt = Start,
            RequestedCount = questions.Length,
            Status = MockStatus.Ready,
            GeneratedCount = questions.Length,
            PassedCount = questions.Length,
            Questions =
            [
                .. questions
                    .Select((q, i) => new MockQuestion
                    {
                        Number = i + 1,
                        Stem = StemOf(i + 1),
                        Options = OptionsOf(i + 1),
                        CorrectOptionIndex = q.Correct,
                        Explanation = ExplanationOf(i + 1),
                        Sources = [.. q.Sources.Select(id => new MockQuestionSource { PassageId = id })],
                    })
                    .Reverse(),
            ],
        };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Mocks.Add(mock);
        await db.SaveChangesAsync();

        var attempt = new Attempt
        {
            Id = Guid.CreateVersion7(),
            MockId = mock.Id,
            StartedAt = Start.AddMinutes(-30),
            SubmittedAt = submittedAt,
            CorrectCount = correctCount,
            QuestionCount = questions.Length,
            Answers =
            [
                .. mock.Questions
                    .Where(q => questions[q.Number - 1].Selected is not null)
                    .Select(q => new AttemptAnswer { MockQuestionId = q.Id, SelectedOptionIndex = questions[q.Number - 1].Selected!.Value }),
            ],
        };
        db.Attempts.Add(attempt);
        await db.SaveChangesAsync();
        return new Seeded(attempt.Id, mock.Id);
    }
}
