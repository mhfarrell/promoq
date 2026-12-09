using Microsoft.EntityFrameworkCore;
using ProMoq.Web.Data;

namespace ProMoq.Web.Exams;

/// <summary>
/// <see cref="IAttemptReview"/> on PostgreSQL, from stored data only: it takes no AI provider (D2). Each call uses its
/// own short-lived context, so concurrent calls are safe.
/// </summary>
public sealed class AttemptReviewService(IDbContextFactory<AppDbContext> dbFactory) : IAttemptReview
{
    public async Task<IReadOnlyList<AttemptSummary>> ListAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var rows = await db.Attempts
            .AsNoTracking()
            .Where(a => a.SubmittedAt != null)
            .OrderByDescending(a => a.SubmittedAt)
            .ThenByDescending(a => a.Id)
            .Select(a => new { a.Id, a.MockId, SubmittedAt = a.SubmittedAt!.Value, a.CorrectCount, a.QuestionCount })
            .ToListAsync(cancellationToken);

        return [.. rows.Select(a => new AttemptSummary(a.Id, a.MockId, a.SubmittedAt, Score(a.CorrectCount, a.QuestionCount)))];
    }

    public async Task<AttemptReviewResult> GetAsync(Guid attemptId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        // The state first, so nothing marked (correct options, explanations) is read for an unsubmitted attempt.
        // Submit is one-way, so a submitted attempt stays submitted for the reads below.
        var attempt = await db.Attempts
            .AsNoTracking()
            .Where(a => a.Id == attemptId)
            .Select(a => new { a.MockId, a.SubmittedAt, a.CorrectCount, a.QuestionCount })
            .SingleOrDefaultAsync(cancellationToken);

        if (attempt is null)
        {
            return AttemptReviewResult.NotFound;
        }

        if (attempt.SubmittedAt is not { } submittedAt)
        {
            return AttemptReviewResult.NotSubmitted;
        }

        var questions = await db.MockQuestions
            .AsNoTracking()
            .Where(q => q.MockId == attempt.MockId)
            .OrderBy(q => q.Number)
            .Select(q => new
            {
                q.Number,
                q.Stem,
                q.Options,
                q.CorrectOptionIndex,
                q.Explanation,
                Selected = db.AttemptAnswers
                    .Where(x => x.AttemptId == attemptId && x.MockQuestionId == q.Id)
                    .Select(x => (int?)x.SelectedOptionIndex)
                    .FirstOrDefault(),
                PassageIds = q.Sources.Select(s => s.PassageId).ToList(),
            })
            .ToListAsync(cancellationToken);

        var sources = await LoadSourcesAsync(
            db, [.. questions.SelectMany(q => q.PassageIds).Distinct()], cancellationToken);

        var review = new AttemptReview(
            attemptId,
            attempt.MockId,
            submittedAt,
            Score(attempt.CorrectCount, attempt.QuestionCount),
            [
                .. questions.Select(q => new ReviewQuestion(
                    q.Number,
                    q.Stem,
                    q.Options,
                    q.Selected,
                    q.CorrectOptionIndex,
                    q.Explanation,
                    OrderSources(q.PassageIds.Select(id => sources.TryGetValue(id, out var found) ? found : Removed(id))))),
            ]);

        return new AttemptReviewResult(AttemptReviewStatus.Found, review);
    }

    /// <summary>
    /// Every source of the attempt in one query, projected so no passage embedding is read. A passage with no row (or
    /// no document) is simply absent from the result.
    /// </summary>
    private static async Task<Dictionary<long, ReviewSource>> LoadSourcesAsync(
        AppDbContext db, long[] passageIds, CancellationToken cancellationToken)
    {
        if (passageIds.Length == 0)
        {
            return [];
        }

        var rows = await db.Passages
            .AsNoTracking()
            .Where(p => passageIds.Contains(p.Id) && p.Document != null)
            .Select(p => new { p.Id, DocumentName = p.Document!.Name, p.PageNumber, p.Text })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            p => p.Id,
            p => new ReviewSource(p.Id, false, p.DocumentName, p.PageNumber, ReviewExcerpt.Create(p.Text)));
    }

    /// <summary>Found sources by document name (ordinal), page, passage ID; removed sources last, by passage ID.</summary>
    private static List<ReviewSource> OrderSources(IEnumerable<ReviewSource> sources) =>
    [
        .. sources
            .OrderBy(s => s.Removed)
            .ThenBy(s => s.DocumentName, StringComparer.Ordinal)
            .ThenBy(s => s.PageNumber)
            .ThenBy(s => s.PassageId),
    ];

    private static ReviewSource Removed(long passageId) => new(passageId, true, null, null, null);

    private static AttemptScore Score(int? correctCount, int questionCount) => new(correctCount ?? 0, questionCount);
}
