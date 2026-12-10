using ProMoq.Web.Data;

namespace ProMoq.Web.Documents;

/// <summary>
/// The study-material boundary the UI talks to (E2). Uploads are untrusted (D6); processing (extract, chunk, embed)
/// runs in the background, so <see cref="UploadAsync"/> returns as soon as the file is accepted or rejected.
/// </summary>
public interface IDocumentLibrary
{
    /// <summary>
    /// Validates and accepts one PDF. Rejects (without creating a document) a file that doesn't start with
    /// <c>%PDF-</c> or exceeds <see cref="UploadLimits.MaxBytes"/> (counted while streaming, never trusted from the
    /// caller). An accepted file is queued for processing; the page limit and unreadable PDFs show up later as
    /// <see cref="DocumentStatus.Failed"/> with a reason. Never throws for a bad file.
    /// </summary>
    Task<UploadResult> UploadAsync(string fileName, Stream content, CancellationToken cancellationToken);

    /// <summary>All documents, newest first.</summary>
    Task<IReadOnlyList<DocumentSummary>> ListAsync(CancellationToken cancellationToken);

    /// <summary>A passage with the other passages on its page, or null if it doesn't exist (S2.2.3).</summary>
    Task<SourcePassageView?> GetSourceAsync(long passageId, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a document and, by cascade, all its passages (S2.3.1, D4). A Pending or Processing document's run is
    /// cancelled and its temp file removed. Mocks and attempts are kept; their missing sources show as removed. Never
    /// throws for a missing document or a database failure: those are <see cref="DocumentDeleteResult.AlreadyDeleted"/>
    /// and <see cref="DocumentDeleteResult.Failed"/>.
    /// </summary>
    Task<DocumentDeleteResult> DeleteAsync(Guid documentId, CancellationToken cancellationToken);
}

/// <summary>Outcome of <see cref="IDocumentLibrary.DeleteAsync"/>.</summary>
public enum DocumentDeleteResult
{
    Deleted,

    /// <summary>No such document: deleted earlier, in another tab, or never existed.</summary>
    AlreadyDeleted,

    /// <summary>The delete itself failed (for example the database was unavailable); nothing changed.</summary>
    Failed,
}

/// <summary>Upload limits (Matt, 9 Dec 2026: raised from 20 MB / 300 pages so whole textbooks fit).</summary>
public static class UploadLimits
{
    public const long MaxBytes = 300L * 1024 * 1024;

    public const int MaxPages = 5_000;

    /// <summary>How many files one upload batch may hold.</summary>
    public const int MaxFilesPerBatch = 10;
}

/// <summary>Outcome of one upload. <see cref="Error"/> is plain user-facing text when <see cref="Accepted"/> is false.</summary>
public sealed record UploadResult(bool Accepted, Guid? DocumentId, string? Error)
{
    public static UploadResult Ok(Guid documentId) => new(true, documentId, null);

    public static UploadResult Rejected(string error) => new(false, null, error);
}

/// <param name="PageCount">Null until the PDF has been opened.</param>
/// <param name="PagesProcessed">Pages extracted and embedded so far, for progress on large books.</param>
/// <param name="FailureReason">Plain user-facing reason when <see cref="Status"/> is Failed.</param>
public sealed record DocumentSummary(
    Guid Id,
    string Name,
    int? PageCount,
    int PagesProcessed,
    DocumentStatus Status,
    string? FailureReason,
    DateTimeOffset CreatedAt);

/// <param name="PagePassages">Every passage on the same page, in position order; exactly one has IsTarget.</param>
public sealed record SourcePassageView(
    long PassageId,
    Guid DocumentId,
    string DocumentName,
    int PageNumber,
    IReadOnlyList<PagePassage> PagePassages);

public sealed record PagePassage(long Id, int Position, string Text, bool IsTarget);
