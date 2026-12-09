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
/// PdfPig keeps every object it has parsed for the life of a document (about 100 MB per 1,000 dense textbook
/// pages), so the reader reopens the file every <c>pagesPerReopen</c> pages to drop that cache; a reopen costs
/// 0.3 to 1.5 s on the reference books. PdfPig's own exceptions become <see cref="UnreadablePdfException"/>.
/// </summary>
public sealed class PdfTextReader : IDisposable
{
    /// <summary>
    /// Longest text kept from one page; a page with more is cut. This limits the stored text only, not memory while
    /// the page is parsed: PdfPig has already built the full page text by then.
    /// </summary>
    public const int MaxCharsPerPage = 100_000;

    public const int DefaultPagesPerReopen = 500;

    private static readonly ContentOrderTextExtractor.Options ExtractorOptions = new()
    {
        SeparateParagraphsWithDoubleNewline = true,
        ReplaceWhitespaceWithSpace = true,
    };

    private readonly string _path;
    private readonly int _pagesPerReopen;
    private FileStream _stream;
    private PdfDocument _document;
    private int _pagesSinceOpen;

    private PdfTextReader(string path, int pagesPerReopen)
    {
        _path = path;
        _pagesPerReopen = pagesPerReopen;
        (_stream, _document) = OpenDocument(path);
        PageCount = _document.NumberOfPages;
    }

    public int PageCount { get; }

    /// <summary>How many times the file has been opened; for tests and diagnostics.</summary>
    public int Opens { get; private set; } = 1;

    /// <summary>Opens the file and reads its page count; no page is parsed yet.</summary>
    /// <exception cref="UnreadablePdfException">The file is encrypted or not a readable PDF.</exception>
    public static PdfTextReader Open(string path, int pagesPerReopen = DefaultPagesPerReopen)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentOutOfRangeException.ThrowIfLessThan(pagesPerReopen, 1);
        return new PdfTextReader(path, pagesPerReopen);
    }

    /// <summary>The raw text of one page (1-based), in content order, with blank lines between likely paragraphs.</summary>
    /// <exception cref="UnreadablePdfException">The page can't be parsed.</exception>
    public string ReadPage(int pageNumber)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageNumber, PageCount);

        if (_pagesSinceOpen >= _pagesPerReopen)
        {
            Reopen();
        }

        _pagesSinceOpen++;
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

    private void Reopen()
    {
        Dispose();
        (_stream, _document) = OpenDocument(_path);
        Opens++;
        _pagesSinceOpen = 0;
        if (_document.NumberOfPages != PageCount)
        {
            throw new UnreadablePdfException(DocumentMessages.Damaged); // The file changed under us.
        }
    }

    private static (FileStream Stream, PdfDocument Document) OpenDocument(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 64 * 1024);
        try
        {
            return (stream, PdfDocument.Open(stream, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true }));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            stream.Dispose();
            throw ex is PdfDocumentEncryptedException
                ? new UnreadablePdfException(DocumentMessages.Encrypted, ex)
                : new UnreadablePdfException(DocumentMessages.Damaged, ex);
        }
    }
}

