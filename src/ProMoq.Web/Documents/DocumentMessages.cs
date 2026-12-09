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

    public const string Interrupted = "Processing was interrupted (the app restarted). Please upload it again.";

    public const string Unexpected = "Something went wrong while processing this PDF. Please upload it again.";

    public static string TooLarge(long maxBytes) =>
        string.Create(CultureInfo.InvariantCulture, $"Over the {maxBytes / (1024 * 1024):N0} MB size limit.");

    public static string TooManyPages(int pageCount, int maxPages) =>
        string.Create(CultureInfo.InvariantCulture, $"Over the {maxPages:N0}-page limit (this PDF has {pageCount:N0} pages).");

    public static string DamagedPage(int pageNumber) =>
        string.Create(CultureInfo.InvariantCulture, $"Page {pageNumber:N0} of this PDF couldn't be read. The file may be damaged.");
}
