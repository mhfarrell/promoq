using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ProMoq.Web.Data;

namespace ProMoq.Web.Documents;

/// <summary>
/// <see cref="IDocumentLibrary"/> on PostgreSQL. Safe for overlapping calls from one Blazor circuit (the Library page
/// polls while an upload runs): every method uses its own short-lived <see cref="AppDbContext"/>.
/// </summary>
public sealed partial class DocumentLibrary(
    IDbContextFactory<AppDbContext> dbFactory,
    DocumentQueue queue,
    IOptions<DocumentOptions> options,
    TimeProvider timeProvider,
    ILogger<DocumentLibrary> logger) : IDocumentLibrary
{
    private readonly DocumentOptions _options = options.Value;

    public async Task<UploadResult> UploadAsync(string fileName, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);

        var id = Guid.CreateVersion7();
        Directory.CreateDirectory(_options.UploadDirectory);

        // The temp file is named by the server, never by the upload, so the name can't reach the file system.
        var tempPath = Path.Combine(_options.UploadDirectory, id.ToString("N") + DocumentOptions.TempFileExtension);
        var handedOff = false;
        try
        {
            var check = await UploadReceiver.SaveAsync(content, tempPath, _options.MaxUploadBytes, cancellationToken);
            if (check != UploadCheck.Accepted)
            {
                LogRejected(logger, check);
                return UploadResult.Rejected(check switch
                {
                    UploadCheck.NotPdf => DocumentMessages.NotPdf,
                    UploadCheck.TooLarge => DocumentMessages.TooLarge(_options.MaxUploadBytes),
                    _ => DocumentMessages.UploadUnreadable,
                });
            }

            // Not cancellable from here on: the file is fully received, and a row without a queued job would sit in
            // Pending until the next restart.
            await using (var db = await dbFactory.CreateDbContextAsync(CancellationToken.None))
            {
                db.Documents.Add(new Document
                {
                    Id = id,
                    Name = DocumentNames.ToDisplayName(fileName),
                    Status = DocumentStatus.Pending,
                    CreatedAt = timeProvider.GetUtcNow(),
                });
                await db.SaveChangesAsync(CancellationToken.None);
            }

            queue.Enqueue(new DocumentJob(id, tempPath));
            handedOff = true;
            LogAccepted(logger, id);
            return UploadResult.Ok(id);
        }
        finally
        {
            if (!handedOff)
            {
                UploadReceiver.TryDelete(tempPath);
            }
        }
    }

    public async Task<IReadOnlyList<DocumentSummary>> ListAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Documents
            .AsNoTracking()
            .OrderByDescending(d => d.CreatedAt)
            .ThenByDescending(d => d.Id)
            .Select(d => new DocumentSummary(
                d.Id, d.Name, d.PageCount, d.PagesProcessed, d.Status, d.FailureReason, d.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<SourcePassageView?> GetSourceAsync(long passageId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var target = await db.Passages
            .AsNoTracking()
            .Where(p => p.Id == passageId)
            .Select(p => new { p.DocumentId, DocumentName = p.Document!.Name, p.PageNumber })
            .SingleOrDefaultAsync(cancellationToken);
        if (target is null)
        {
            return null;
        }

        var page = await db.Passages
            .AsNoTracking()
            .Where(p => p.DocumentId == target.DocumentId && p.PageNumber == target.PageNumber)
            .OrderBy(p => p.Position)
            .Select(p => new PagePassage(p.Id, p.Position, p.Text, p.Id == passageId))
            .ToListAsync(cancellationToken);

        // Between the two queries the document can only lose passages (a failure removes them all).
        return page.Exists(p => p.IsTarget)
            ? new SourcePassageView(passageId, target.DocumentId, target.DocumentName, target.PageNumber, page)
            : null;
    }

    [LoggerMessage(EventId = 2101, Level = LogLevel.Information, Message = "Upload accepted as document {DocumentId}")]
    private static partial void LogAccepted(ILogger logger, Guid documentId);

    [LoggerMessage(EventId = 2102, Level = LogLevel.Information, Message = "Upload rejected: {Check}")]
    private static partial void LogRejected(ILogger logger, UploadCheck check);
}
