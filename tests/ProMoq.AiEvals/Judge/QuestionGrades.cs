namespace ProMoq.AiEvals.Judge;

/// <summary>The three judged checks for one question. An ungraded verdict fails all three.</summary>
public sealed record QuestionGrade(bool Accurate, bool CitationsValid, bool Unambiguous);

public static class QuestionGrades
{
    /// <param name="markedIndex">The stored correct option.</param>
    /// <param name="citedPassageIds">Every passage the stored question cites.</param>
    /// <param name="existingPassageIds">Which of those are still in the database (the existence half of citation validity).</param>
    /// <param name="verdict">The judge's verdict on the passages that exist.</param>
    public static QuestionGrade Grade(
        int markedIndex, IReadOnlyCollection<long> citedPassageIds, IReadOnlySet<long> existingPassageIds, JudgeVerdict verdict)
    {
        ArgumentNullException.ThrowIfNull(citedPassageIds);
        ArgumentNullException.ThrowIfNull(existingPassageIds);
        ArgumentNullException.ThrowIfNull(verdict);
        if (!verdict.Graded)
        {
            return new QuestionGrade(false, false, false);
        }

        var accurate = verdict.CorrectOptionIndexes.Contains(markedIndex);
        var citationsValid = citedPassageIds.Count > 0
            && citedPassageIds.All(id => existingPassageIds.Contains(id)
                && verdict.PassageSupports.TryGetValue(id, out var supports) && supports);
        // The union, so two correct options on the cited passages alone still fail, and so does a second option that
        // only an uncited related passage makes defensible.
        var unambiguous = verdict.CorrectOptionIndexes.Union(verdict.DefensibleOptionIndexes).Count() <= 1;
        return new QuestionGrade(accurate, citationsValid, unambiguous);
    }
}
