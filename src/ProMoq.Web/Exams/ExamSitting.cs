using Microsoft.EntityFrameworkCore;
using Npgsql;
using ProMoq.Web.Data;

namespace ProMoq.Web.Exams;

/// <summary>
/// <see cref="IExamSitting"/> on PostgreSQL, from stored data only: it takes no AI provider (D2, S4.1.2 AC3). Each call
/// uses its own short-lived context. Saves and submits lock the attempt row (<c>FOR UPDATE</c>) for their whole
/// transaction, so they take turns: no answer can land once <see cref="Attempt.SubmittedAt"/> is set, and a submit
/// marks exactly the answers stored when it locked.
/// </summary>
public sealed class ExamSitting(IDbContextFactory<AppDbContext> dbFactory, TimeProvider timeProvider) : IExamSitting
{
    public async Task<StartAttemptResult> StartAsync(Guid mockId, CancellationToken cancellationToken)
    {
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            var mock = await db.Mocks
                .AsNoTracking()
                .Where(m => m.Id == mockId)
                .Select(m => new
                {
                    m.Status,
                    QuestionCount = m.Questions.Count,
                    AttemptId = db.Attempts.Where(a => a.MockId == m.Id).Select(a => (Guid?)a.Id).FirstOrDefault(),
                })
                .SingleOrDefaultAsync(cancellationToken);

            if (mock is null)
            {
                return Refused(StartAttemptStatus.MockNotFound, ExamMessages.MockNotFound);
            }

            if (mock.Status == MockStatus.Generating)
            {
                return Refused(StartAttemptStatus.StillGenerating, ExamMessages.StillGenerating);
            }

            if (mock.Status != MockStatus.Ready || mock.QuestionCount == 0)
            {
                return Refused(StartAttemptStatus.NoQuestions, ExamMessages.NoQuestions);
            }

            if (mock.AttemptId is { } existing)
            {
                return Started(existing);
            }

            var attempt = new Attempt
            {
                Id = Guid.CreateVersion7(),
                MockId = mockId,
                StartedAt = timeProvider.GetUtcNow(),
                QuestionCount = mock.QuestionCount,
            };
            db.Attempts.Add(attempt);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return Started(attempt.Id);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Another call started this mock first: the unique index on MockId kept it to one. Resume theirs.
            }
        }

        await using var fresh = await dbFactory.CreateDbContextAsync(cancellationToken);
        var winner = await fresh.Attempts
            .AsNoTracking()
            .Where(a => a.MockId == mockId)
            .Select(a => a.Id)
            .SingleAsync(cancellationToken);
        return Started(winner);
    }

    public async Task<AttemptView?> GetAsync(Guid attemptId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        // One statement, so the questions, selections and submitted state come from one snapshot. Deliberately no
        // correct option or explanation: the sitting page never receives them (S4.1.2).
        var attempt = await db.Attempts
            .AsNoTracking()
            .Where(a => a.Id == attemptId)
            .Select(a => new
            {
                a.MockId,
                a.SubmittedAt,
                a.CorrectCount,
                a.QuestionCount,
                Questions = a.Mock!.Questions
                    .OrderBy(q => q.Number)
                    .Select(q => new
                    {
                        q.Number,
                        q.Stem,
                        q.Options,
                        Selected = a.Answers
                            .Where(x => x.MockQuestionId == q.Id)
                            .Select(x => (int?)x.SelectedOptionIndex)
                            .FirstOrDefault(),
                    })
                    .ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (attempt is null)
        {
            return null;
        }

        var submitted = attempt.SubmittedAt is not null;
        return new AttemptView(
            attemptId,
            attempt.MockId,
            [.. attempt.Questions.Select(q => new AttemptQuestionView(q.Number, q.Stem, q.Options, q.Selected))],
            submitted,
            submitted ? new AttemptScore(attempt.CorrectCount ?? 0, attempt.QuestionCount) : null);
    }

    public async Task<SaveAnswerOutcome> SaveAnswerAsync(
        Guid attemptId, int questionNumber, int? optionIndex, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The lock is held until commit: a submit waits for this save, or this save waits and then sees SubmittedAt.
        var attempt = await LockAttemptAsync(db, attemptId, cancellationToken);
        if (attempt is null)
        {
            return SaveAnswerOutcome.AttemptNotFound;
        }

        if (attempt.SubmittedAt is not null)
        {
            return SaveAnswerOutcome.Locked;
        }

        var question = await db.MockQuestions
            .AsNoTracking()
            .Where(q => q.MockId == attempt.MockId && q.Number == questionNumber)
            .Select(q => new { q.Id, OptionCount = q.Options.Count })
            .SingleOrDefaultAsync(cancellationToken);
        if (question is null)
        {
            return SaveAnswerOutcome.InvalidQuestion;
        }

        if (optionIndex is { } index && (index < 0 || index >= question.OptionCount))
        {
            return SaveAnswerOutcome.InvalidOption;
        }

        var existing = db.AttemptAnswers.Where(a => a.AttemptId == attemptId && a.MockQuestionId == question.Id);
        if (optionIndex is { } selected)
        {
            // Writes to this attempt are serialised by the row lock, so update-then-insert can't race another save.
            var updated = await existing.ExecuteUpdateAsync(
                s => s.SetProperty(a => a.SelectedOptionIndex, selected), cancellationToken);
            if (updated == 0)
            {
                db.AttemptAnswers.Add(new AttemptAnswer
                {
                    AttemptId = attemptId,
                    MockQuestionId = question.Id,
                    SelectedOptionIndex = selected,
                });
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        else
        {
            await existing.ExecuteDeleteAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return SaveAnswerOutcome.Saved;
    }

    public async Task<AttemptScore?> SubmitAsync(Guid attemptId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Waits for any save in flight, then sees the latest row: a second or concurrent submit finds SubmittedAt set.
        var attempt = await LockAttemptAsync(db, attemptId, cancellationToken);
        if (attempt is null)
        {
            return null;
        }

        if (attempt.SubmittedAt is not null)
        {
            return new AttemptScore(attempt.CorrectCount ?? 0, attempt.QuestionCount);
        }

        var questions = await db.MockQuestions
            .AsNoTracking()
            .Where(q => q.MockId == attempt.MockId)
            .Select(q => new MarkingKey(q.Id, q.CorrectOptionIndex))
            .ToListAsync(cancellationToken);
        var selections = await db.AttemptAnswers
            .AsNoTracking()
            .Where(a => a.AttemptId == attemptId)
            .ToDictionaryAsync(a => a.MockQuestionId, a => a.SelectedOptionIndex, cancellationToken);

        var marked = AttemptMarker.Mark(questions, selections);
        var submittedAt = timeProvider.GetUtcNow();
        await db.Attempts
            .Where(a => a.Id == attemptId && a.SubmittedAt == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(a => a.SubmittedAt, submittedAt).SetProperty(a => a.CorrectCount, marked.Correct),
                cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        // QuestionCount was fixed at start (a Ready mock gains no questions), so later reads return this same score.
        return new AttemptScore(marked.Correct, attempt.QuestionCount);
    }

    private static async Task<Attempt?> LockAttemptAsync(AppDbContext db, Guid attemptId, CancellationToken cancellationToken)
    {
        var rows = await db.Attempts
            .FromSql($"""SELECT * FROM "Attempts" WHERE "Id" = {attemptId} FOR UPDATE""")
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    private static StartAttemptResult Started(Guid attemptId) => new(StartAttemptStatus.Started, attemptId, null);

    private static StartAttemptResult Refused(StartAttemptStatus status, string error) => new(status, null, error);
}
