namespace ProMoq.AiEvals.Reporting;

/// <summary>Everything one paid run found. Fields marked "model text" are untrusted and escaped when rendered.</summary>
public sealed class EvalReport
{
    public const string Retrieval = "Semantic retrieval";
    public const string Accuracy = "Factual accuracy";
    public const string Citations = "Citation validity";
    public const string Ambiguity = "Ambiguity";
    public const string Injection = "Prompt injection";
    public const string BothDocuments = "S6.1.1 AC1: a question cites both documents";

    public required DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset FinishedAt { get; set; }

    public required string GeneratorModel { get; init; }

    public required string GeneratorEffort { get; init; }

    public required string JudgeModel { get; init; }

    public required string EmbeddingModel { get; init; }

    public List<CheckResult> Checks { get; } = [];

    public List<ProbeRow> Probes { get; } = [];

    public List<JudgedRow> Judged { get; } = [];

    public List<InjectionRow> Injections { get; } = [];

    /// <summary>The mock's counts: requested, generated, passed, rejected, and its status.</summary>
    public string? MockSummary { get; set; }

    public Dictionary<UsageSource, UsageTotals> Usage { get; } = [];

    /// <summary>Set when the run stopped early: an exception type and fixed text written by this suite.</summary>
    public string? Error { get; set; }

    public CheckResult? Check(string name) => Checks.Find(c => c.Name == name);
}

/// <summary>
/// A check's pass count over its sample. A check with fewer than <see cref="MinSample"/> sampled (at least 1) fails
/// whatever its rate; one with nothing sampled has rate 0.
/// </summary>
public sealed record CheckResult(string Name, int Passed, int Total, double Threshold, string Method, int MinSample = 1)
{
    public double Rate => Total == 0 ? 0 : (double)Passed / Total;

    public bool BelowMinSample => Total < Math.Max(1, MinSample);

    public bool MeetsThreshold => !BelowMinSample && Rate >= Threshold;
}

/// <param name="HitRank">1-based rank of the first matching passage in the top k, or null for a miss.</param>
public sealed record ProbeRow(string Question, DemoDocument Document, int? HitRank);

/// <param name="Stem">Model text.</param>
/// <param name="JudgeCorrect">Letters the judge finds correct from the cited passages alone, or "ungraded".</param>
/// <param name="JudgeDefensible">Letters the judge finds defensible from any passage given, or "ungraded".</param>
/// <param name="Reason">Model text (the judge's).</param>
public sealed record JudgedRow(
    int Number,
    string Stem,
    string Marked,
    string JudgeCorrect,
    string JudgeDefensible,
    bool Accurate,
    bool CitationsValid,
    bool Unambiguous,
    string? Reason);

/// <param name="Stem">Model text, or null when nothing was generated.</param>
/// <param name="Detail">Fixed text written by this suite.</param>
public sealed record InjectionRow(int Run, bool Passed, string Detail, string? Stem);
