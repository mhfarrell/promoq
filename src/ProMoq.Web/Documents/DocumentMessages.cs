using System.Globalization;

namespace ProMoq.Web.Documents;

/// <summary>
/// Plain user-facing text for rejected uploads (<see cref="UploadResult.Error"/>) and failed documents
/// (<see cref="Data.Document.FailureReason"/>). Fixed wording: never an exception message, a file name or file content.
/// </summary>
public static class DocumentMessages
{
    public const string NotPdf = "PDF files only: this file isn't a PDF.";

    public const string UploadUnreadable = "The upload couldn't be read. Please try again.";

    public const string Encrypted =
        "This PDF is encrypted or password-protected. Remove the protection and upload it again.";

    public const string Damaged = "This PDF couldn't be read. The file may be damaged.";

    public const string NoText =
        "No text found. This looks like a scanned PDF, and scanned pages need OCR, which isn't supported.";

    public const string EmbeddingFailed =
        "Embedding failed, so no passages were kept. Please upload it again later.";

    /// <summary>S2.2.4: 429s went on for the whole rate-limit window with no batch succeeding.</summary>
    public const string RateLimited =
        "The embedding service kept rate-limiting this account, so no passages were kept. Please upload it again later.";

    /// <summary>
    /// S2.2.4: Voyage's 429 said the account has no payment method (reduced limits), and the configured pacing is
    /// above them, so it failed at once.
    /// </summary>
    public const string NoPaymentMethod =
        "The embedding service is limiting this account because it has no payment method, so no passages were kept. Add one at dashboard.voyageai.com, or lower the Voyage pacing as the README describes, then upload it again.";

    /// <summary>
    /// S2.2.4: the pacing was already within the reduced limits, but 429s still went on for the whole window and at
    /// least one said the account has no payment method. No advice to lower the pacing: it's already low.
    /// </summary>
    public const string NoPaymentMethodSlow =
        "The embedding service kept limiting this account because it has no payment method, so no passages were kept. Add one at dashboard.voyageai.com, then upload it again.";

    /// <summary>S2.3.1: confirm prompt; the name is shown separately, as plain text.</summary>
    public const string DeleteConfirm =
        "Delete this document and all its passages? Mocks that used it keep their questions, but their sources will show as removed.";

    /// <summary>S2.3.1: confirm prompt for a Pending or Processing document.</summary>
    public const string DeleteConfirmProcessing =
        "This document is still being processed. Delete it and stop processing?";

    /// <summary>S2.3.1: the document was already gone (another tab, or deleted twice).</summary>
    public const string AlreadyDeleted = "This document was already deleted.";

    /// <summary>S2.3.1: the delete itself failed (for example the database was unavailable).</summary>
    public const string DeleteFailed = "The document couldn't be deleted. Please try again.";

    public const string Interrupted = "Processing was interrupted (the app restarted). Please upload it again.";

    public const string Unexpected = "Something went wrong while processing this PDF. Please upload it again.";

    public static string TooLarge(long maxBytes) =>
        string.Create(CultureInfo.InvariantCulture, $"Over the {maxBytes / (1024 * 1024):N0} MB size limit.");

    public static string TooManyPages(int pageCount, int maxPages) =>
        string.Create(CultureInfo.InvariantCulture, $"Over the {maxPages:N0}-page limit (this PDF has {pageCount:N0} pages).");

    public static string DamagedPage(int pageNumber) =>
        string.Create(CultureInfo.InvariantCulture, $"Page {pageNumber:N0} of this PDF couldn't be read. The file may be damaged.");
}
