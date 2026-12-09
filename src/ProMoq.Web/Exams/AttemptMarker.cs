namespace ProMoq.Web.Exams;

/// <summary>One question's stored correct option, as the marker needs it.</summary>
public readonly record struct MarkingKey(long QuestionId, int CorrectOptionIndex);

/// <summary>
/// Deterministic marking (D7, S4.1.3 AC2): each stored selection is compared with the question's stored correct option.
/// No AI, no randomness and no clock, so the same answers always give the same score (S4.1.3 AC3).
/// </summary>
public static class AttemptMarker
{
    /// <summary>
    /// Marks <paramref name="selections"/> (question ID to selected option index) against <paramref name="questions"/>.
    /// A question with no selection counts as wrong; a selection for a question not in <paramref name="questions"/> is
    /// ignored. <see cref="AttemptScore.Total"/> is the number of questions.
    /// </summary>
    public static AttemptScore Mark(IReadOnlyCollection<MarkingKey> questions, IReadOnlyDictionary<long, int> selections)
    {
        ArgumentNullException.ThrowIfNull(questions);
        ArgumentNullException.ThrowIfNull(selections);

        var correct = questions.Count(q => selections.TryGetValue(q.QuestionId, out var selected) && selected == q.CorrectOptionIndex);
        return new AttemptScore(correct, questions.Count);
    }
}
