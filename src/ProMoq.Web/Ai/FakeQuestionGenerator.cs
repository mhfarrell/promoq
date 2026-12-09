namespace ProMoq.Web.Ai;

/// <summary>
/// Returns the same schema-valid question every time, citing passage IDs from its input. No network calls,
/// no cost: used by tests, CI and keyless runs.
/// </summary>
public sealed class FakeQuestionGenerator : IQuestionGenerator
{
    public const string Stem = "[Fake question] Which option is supported by the cited passages?";

    public const string Explanation = "[Fake question] Canned explanation: the supported statement is the correct one.";

    /// <summary>The correct index as generated; the pipeline shuffles the options before storing them (S3.2.3).</summary>
    public const int CorrectOptionIndex = 0;

    /// <summary>Cites the seed passage, plus the next distinct passage if there is one.</summary>
    public const int MaxCitations = 2;

    public static IReadOnlyList<string> Options { get; } =
    [
        "The supported statement",
        "An unsupported statement",
        "A contradicted statement",
        "An unrelated statement",
    ];

    public Task<GeneratedQuestion> GenerateAsync(IReadOnlyList<SourcePassage> passages, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(passages);
        if (passages.Count == 0)
        {
            throw new ArgumentException("At least one passage is needed to generate a question.", nameof(passages));
        }

        cancellationToken.ThrowIfCancellationRequested();

        var cited = passages.Select(p => p.Id).Distinct().Take(MaxCitations).ToArray();
        return Task.FromResult(new GeneratedQuestion(Stem, Options, CorrectOptionIndex, Explanation, cited));
    }

    /// <summary>Always passes: the Fake has no opinion. Tests that need a failing check mock the interface.</summary>
    public Task<QuestionCheck> CheckAsync(
        GeneratedQuestion question, IReadOnlyList<SourcePassage> citedPassages, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(citedPassages);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(QuestionCheck.Pass);
    }
}
