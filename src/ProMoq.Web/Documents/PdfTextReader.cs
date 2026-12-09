using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace ProMoq.Web.Documents;

/// <summary>The PDF can't be processed. <see cref="Reason"/> is plain user-facing text.</summary>
public sealed class UnreadablePdfException(string reason, Exception? innerException = null)
    : Exception(reason, innerException)
{
    public string Reason { get; } = reason;
}

/// <summary>
/// Reads text one page at a time with PdfPig, from a seekable file stream so a whole book is never loaded at once.
/// PdfPig's own exceptions become <see cref="UnreadablePdfException"/> with a plain reason.
/// </summary>
public sealed class PdfTextReader : IDisposable
{
    /// <summary>Longest text kept from one page; a page with more is cut (bounds memory on a hostile PDF).</summary>
    public const int MaxCharsPerPage = 100_000;

    private static readonly ContentOrderTextExtractor.Options ExtractorOptions = new()
    {
        SeparateParagraphsWithDoubleNewline = true,
        ReplaceWhitespaceWithSpace = true,
    };

    private readonly FileStream _stream;
    private readonly PdfDocument _document;

    private PdfTextReader(FileStream stream, PdfDocument document)
    {
        _stream = stream;
        _document = document;
        PageCount = document.NumberOfPages;
    }

    public int PageCount { get; }

    /// <summary>Opens the file and reads its page count; no page is parsed yet.</summary>
    /// <exception cref="UnreadablePdfException">The file is encrypted or not a readable PDF.</exception>
    public static PdfTextReader Open(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 64 * 1024);
        try
        {
            var document = PdfDocument.Open(stream, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
            try
            {
                return new PdfTextReader(stream, document);
            }
            catch
            {
                document.Dispose();
                throw;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            stream.Dispose();
            throw ex is PdfDocumentEncryptedException
                ? new UnreadablePdfException(DocumentMessages.Encrypted, ex)
                : new UnreadablePdfException(DocumentMessages.Damaged, ex);
        }
    }

    /// <summary>The raw text of one page (1-based), in content order, with blank lines between likely paragraphs.</summary>
    /// <exception cref="UnreadablePdfException">The page can't be parsed.</exception>
    public string ReadPage(int pageNumber)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageNumber, PageCount);

        string text;
        try
        {
            text = ContentOrderTextExtractor.GetText(_document.GetPage(pageNumber), ExtractorOptions);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw ex is PdfDocumentEncryptedException
                ? new UnreadablePdfException(DocumentMessages.Encrypted, ex)
                : new UnreadablePdfException(DocumentMessages.DamagedPage(pageNumber), ex);
        }

        return text.Length > MaxCharsPerPage ? text[..MaxCharsPerPage] : text;
    }

    public void Dispose()
    {
        _document.Dispose();
        _stream.Dispose();
    }
}
