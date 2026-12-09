namespace ProMoq.Web.Data;

/// <summary>
/// A generated mock exam (E3). Everything a sitting needs is stored here, so no AI is called after generation (D2).
/// </summary>
public class Mock
{
    /// <summary>Longest stored failure reason, in characters.</summary>
    public const int FailureReasonMaxLength = 500;

    public Guid Id { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Questions the user asked for.</summary>
    public int RequestedCount { get; set; }

    public MockStatus Status { get; set; }

    /// <summary>Questions the generator returned (each counted once, after its retry).</summary>
    public int GeneratedCount { get; set; }

    /// <summary>Questions that passed both checks and were stored (S3.2.3 AC4).</summary>
    public int PassedCount { get; set; }

    /// <summary>Questions discarded by a check, or skipped after the retry (S3.2.3 AC3, S3.2.1 AC4).</summary>
    public int RejectedCount { get; set; }

    /// <summary>Plain user-facing reason when <see cref="Status"/> is <see cref="MockStatus.Failed"/>.</summary>
    public string? FailureReason { get; set; }

    public List<MockQuestion> Questions { get; set; } = [];
}

/// <summary>
/// Generating: questions are being produced (progress in the counts). Ready: finished; usable if
/// <see cref="Mock.PassedCount"/> &gt; 0. Failed: nothing usable came out, see <see cref="Mock.FailureReason"/>.
/// </summary>
public enum MockStatus
{
    Generating,
    Ready,
    Failed,
}

/// <summary>A question that passed validation. Claude's output, stored only as data: never run, never rendered as HTML.</summary>
public class MockQuestion
{
    public long Id { get; set; }

    public Guid MockId { get; set; }

    public Mock? Mock { get; set; }

    /// <summary>1-based order within the mock.</summary>
    public int Number { get; set; }

    public required string Stem { get; set; }

    /// <summary>Exactly <see cref="Ai.GeneratedQuestion.OptionCount"/> options, in display order.</summary>
    public required List<string> Options { get; set; }

    /// <summary>Zero-based index into <see cref="Options"/>.</summary>
    public int CorrectOptionIndex { get; set; }

    public required string Explanation { get; set; }

    /// <summary>Every passage that backs the answer (1..n, many-to-many; S3.2.1 AC2).</summary>
    public List<MockQuestionSource> Sources { get; set; } = [];
}

/// <summary>
/// Links a question to one supporting passage. <see cref="PassageId"/> deliberately has no foreign key: if the
/// passage is ever gone, the review shows "source removed" instead of losing the reference (D4, S5.1.2 AC3).
/// </summary>
public class MockQuestionSource
{
    public long MockQuestionId { get; set; }

    public long PassageId { get; set; }
}
