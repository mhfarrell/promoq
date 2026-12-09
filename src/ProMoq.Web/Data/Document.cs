namespace ProMoq.Web.Data;

/// <summary>An uploaded study PDF. Deletion is planned in S2.3.1 (backlog D4, reversed 9 Dec 2026); passages cascade from it.</summary>
public class Document
{
    /// <summary>Longest stored display name, in characters.</summary>
    public const int NameMaxLength = 255;

    /// <summary>Longest stored failure reason, in characters.</summary>
    public const int FailureReasonMaxLength = 500;

    public Guid Id { get; set; }

    /// <summary>Display name only (the uploaded file name, cleaned). Never used as a path.</summary>
    public required string Name { get; set; }

    public DocumentStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Null until the PDF has been opened.</summary>
    public int? PageCount { get; set; }

    /// <summary>Pages extracted, chunked and embedded so far.</summary>
    public int PagesProcessed { get; set; }

    /// <summary>Plain user-facing reason when <see cref="Status"/> is <see cref="DocumentStatus.Failed"/>.</summary>
    public string? FailureReason { get; set; }

    public List<Passage> Passages { get; set; } = [];
}

/// <summary>
/// Pending: accepted and queued. Processing: being extracted and embedded. Ready: every passage embedded, so it can be
/// searched. Failed: see <see cref="Document.FailureReason"/>; a failed document keeps no passages.
/// </summary>
public enum DocumentStatus
{
    Pending,
    Processing,
    Ready,
    Failed,
}
