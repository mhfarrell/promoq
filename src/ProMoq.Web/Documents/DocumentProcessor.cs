using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Pgvector;
using ProMoq.Web.Ai;
using ProMoq.Web.Data;

namespace ProMoq.Web.Documents;

/// <summary>The embedding provider failed twice on the same batch (S2.2.2).</summary>
public sealed class EmbeddingFailedException(Exception innerException)
    : Exception("Embedding failed after one retry.", innerException);

/// <summary>
/// Processes one uploaded PDF (S2.2.1, S2.2.2): open it, check the page limit, then work through it in page batches:
/// extract, clean, chunk, embed, and save each batch's passages together with their vectors, so no passage is ever
/// stored without one. Never holds more than one batch in memory. Any failure leaves the document Failed with a
/// plain reason and none of its passages. The temp file is always deleted.
/// <para>
/// The document can be deleted at any point (S2.3.1). Its run is then cancelled, and every write checks that the row
/// is still there, so a run that sees it gone stops quietly: no Failed status, and nothing left behind.
/// </para>
/// </summary>
public sealed partial class DocumentProcessor(
    IDbContextFactory<AppDbContext> dbFactory,
    IEmbeddingProvider embedder,
    IOptions<DocumentOptions> options,
    IOptions<EmbeddingOptions> embeddingOptions,
    ILogger<DocumentProcessor> logger)
{
    private readonly DocumentOptions _options = options.Value;

    /// <summary>Stamped on every saved passage, so retrieval can tell which vector space it belongs to (S3.1.1 AC4).</summary>
    private readonly string _embeddingModel = embeddingOptions.Value.ModelKey;

    public async Task ProcessAsync(DocumentJob job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var id = job.DocumentId;
        try
        {
            // A queued job whose document was deleted while it waited is skipped (S2.3.1).
            if (!await UpdateAsync(id, DocumentStatus.Processing, cancellationToken))
            {
                LogDeleted(logger, id);
                return;
            }

            await ExtractAndEmbedAsync(job, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutting down: the document stays Processing, and startup recovery marks it Failed and removes its
            // passages. Or the document was deleted (S2.3.1), and its passages went with it.
            LogInterrupted(logger, id);
            throw;
        }
        catch (UnreadablePdfException ex)
        {
            LogUnreadable(logger, ex.InnerException, id);
            await FailAsync(id, ex.Reason);
        }
        catch (EmbeddingFailedException ex)
        {
            LogEmbeddingFailed(logger, ex.InnerException, id);
            await FailAsync(id, DocumentMessages.EmbeddingFailed);
        }
        catch (EmbeddingRateLimitedException ex)
        {
            // S2.2.4: 429s outlasted the window, or Voyage said the account has no payment method (fail fast).
            // Voyage's text is in the logged exception only.
            LogRateLimited(logger, ex, id);
            await FailAsync(id, ReasonFor(ex));
        }
        catch (Exception ex)
        {
            LogUnexpected(logger, ex, id);
            await FailAsync(id, DocumentMessages.Unexpected);
        }
        finally
        {
            if (!UploadReceiver.TryDelete(job.FilePath))
            {
                LogTempFileNotDeleted(logger, id);
            }
        }
    }

    private async Task ExtractAndEmbedAsync(DocumentJob job, CancellationToken cancellationToken)
    {
        var id = job.DocumentId;
        using var pdf = PdfTextReader.Open(job.FilePath);

        // Checked on open, before any page is extracted.
        if (pdf.PageCount > _options.MaxPages)
        {
            await FailAsync(id, DocumentMessages.TooManyPages(pdf.PageCount, _options.MaxPages), pdf.PageCount);
            return;
        }

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            var found = await db.Documents.Where(d => d.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.PageCount, pdf.PageCount), cancellationToken);
            if (found == 0)
            {
                LogDeleted(logger, id);
                return;
            }
        }

        var passageCount = 0;
        for (var first = 1; first <= pdf.PageCount; first += _options.PagesPerBatch)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var last = Math.Min(first + _options.PagesPerBatch - 1, pdf.PageCount);

            var batch = new List<PassageDraft>();
            for (var page = first; page <= last; page++)
            {
                var passages = PassageChunker.Split(TextCleaner.Clean(pdf.ReadPage(page)));
                for (var position = 0; position < passages.Count; position++)
                {
                    batch.Add(new PassageDraft(page, position, passages[position]));
                }
            }

            var vectors = batch.Count == 0
                ? []
                : await EmbedWithRetryAsync(id, batch.ConvertAll(p => p.Text), cancellationToken);
            if (!await SaveBatchAsync(id, batch, vectors, pagesProcessed: last, cancellationToken))
            {
                LogDeleted(logger, id);
                return;
            }

            passageCount += batch.Count;
        }

        if (passageCount == 0)
        {
            await FailAsync(id, DocumentMessages.NoText);
            return;
        }

        if (!await UpdateAsync(id, DocumentStatus.Ready, cancellationToken))
        {
            LogDeleted(logger, id);
            return;
        }

        LogReady(logger, id, pdf.PageCount, passageCount);
    }

    /// <summary>One call, and one retry if it fails (S2.2.2); the vectors are checked, since provider output is untrusted.</summary>
    private async Task<IReadOnlyList<float[]>> EmbedWithRetryAsync(
        Guid id, IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var vectors = await embedder.EmbedAsync(texts, EmbeddingInputType.Document, cancellationToken);
                EmbeddingChecks.EnsureValid(vectors, texts.Count, PassageModel.EmbeddingDimensions);
                return vectors;
            }
            catch (Exception ex) when (ex is not EmbeddingRateLimitedException && !cancellationToken.IsCancellationRequested)
            {
                // A rate limit that outlasted its window isn't retried (S2.2.4): the provider already waited it out.
                // An HttpClient timeout is an OperationCanceledException too; it's a failure, not a shutdown.
                if (attempt >= 2)
                {
                    throw new EmbeddingFailedException(ex);
                }

                LogEmbeddingRetry(logger, ex, id);
            }
        }
    }

    /// <summary>The batch's passages, their vectors and the progress counter, in one transaction.</summary>
    /// <returns>False, with nothing saved, if the document has been deleted (S2.3.1).</returns>
    private async Task<bool> SaveBatchAsync(
        Guid id, List<PassageDraft> batch, IReadOnlyList<float[]> vectors, int pagesProcessed, CancellationToken cancellationToken)
    {
        // A fresh context per batch, so the change tracker never holds more than one batch of vectors.
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Updating the row locks it until commit, so a delete either waits for this batch and then removes it with the
        // rest (cascade), or has already happened and nothing matches here.
        var found = await db.Documents.Where(d => d.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.PagesProcessed, pagesProcessed), cancellationToken);
        if (found == 0)
        {
            return false;
        }

        for (var i = 0; i < batch.Count; i++)
        {
            db.Passages.Add(new Passage
            {
                DocumentId = id,
                PageNumber = batch[i].PageNumber,
                Position = batch[i].Position,
                Text = batch[i].Text,
                Embedding = new Vector(vectors[i]),
                EmbeddingModel = _embeddingModel,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <returns>False if the document has been deleted (S2.3.1).</returns>
    private async Task<bool> UpdateAsync(Guid id, DocumentStatus status, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Documents.Where(d => d.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, status), cancellationToken) > 0;
    }

    /// <summary>
    /// Marks the document Failed and deletes every passage it has, in one transaction, so a failed document is never
    /// half-embedded. Not cancellable: it runs after the work has already stopped.
    /// </summary>
    private async Task FailAsync(Guid id, string reason, int? pageCount = null)
    {
        await using var db = await dbFactory.CreateDbContextAsync(CancellationToken.None);
        await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);

        // The document row first, then its passages: the same lock order as a delete (S2.3.1), which locks the row
        // and then cascades to the passages, so the two can't deadlock. A deleted document matches nothing here.
        var found = await db.Documents.Where(d => d.Id == id).ExecuteUpdateAsync(
            s => s.SetProperty(d => d.Status, DocumentStatus.Failed)
                .SetProperty(d => d.FailureReason, reason)
                .SetProperty(d => d.PageCount, d => pageCount ?? d.PageCount),
            CancellationToken.None);
        if (found == 0)
        {
            LogDeleted(logger, id);
            return;
        }

        await db.Passages.Where(p => p.DocumentId == id).ExecuteDeleteAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
    }

    /// <summary>
    /// S2.2.4: <see cref="DocumentMessages.NoPaymentMethod"/> when it failed fast (pacing above Voyage's reduced
    /// limits), <see cref="DocumentMessages.NoPaymentMethodSlow"/> when the window ran out and a 429 in the streak
    /// mentioned a payment method (the pacing is already low), otherwise <see cref="DocumentMessages.RateLimited"/>.
    /// </summary>
    private static string ReasonFor(EmbeddingRateLimitedException ex) => ex switch
    {
        { NoPaymentMethod: true, FailedFast: true } => DocumentMessages.NoPaymentMethod,
        { NoPaymentMethod: true } => DocumentMessages.NoPaymentMethodSlow,
        _ => DocumentMessages.RateLimited,
    };

    private sealed record PassageDraft(int PageNumber, int Position, string Text);

    // Log document IDs only: never names or text, which are user content.
    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = "Document {DocumentId} is ready: {PageCount} pages, {PassageCount} passages")]
    private static partial void LogReady(ILogger logger, Guid documentId, int pageCount, int passageCount);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Information, Message = "Document {DocumentId} can't be read as a PDF")]
    private static partial void LogUnreadable(ILogger logger, Exception? exception, Guid documentId);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Warning, Message = "Embedding a batch of document {DocumentId} failed; retrying once")]
    private static partial void LogEmbeddingRetry(ILogger logger, Exception exception, Guid documentId);

    [LoggerMessage(EventId = 2004, Level = LogLevel.Error, Message = "Embedding document {DocumentId} failed after one retry; its passages were removed")]
    private static partial void LogEmbeddingFailed(ILogger logger, Exception? exception, Guid documentId);

    [LoggerMessage(EventId = 2005, Level = LogLevel.Error, Message = "Processing document {DocumentId} failed unexpectedly")]
    private static partial void LogUnexpected(ILogger logger, Exception exception, Guid documentId);

    [LoggerMessage(EventId = 2006, Level = LogLevel.Warning, Message = "Processing document {DocumentId} was cancelled by shutdown or by deleting it")]
    private static partial void LogInterrupted(ILogger logger, Guid documentId);

    [LoggerMessage(EventId = 2007, Level = LogLevel.Warning, Message = "The temp file of document {DocumentId} couldn't be deleted; startup will remove it")]
    private static partial void LogTempFileNotDeleted(ILogger logger, Guid documentId);

    [LoggerMessage(EventId = 2008, Level = LogLevel.Information, Message = "Document {DocumentId} was deleted; processing stopped without saving more")]
    private static partial void LogDeleted(ILogger logger, Guid documentId);

    // 2020, not the next free ID, so a concurrent change to this file can take 2008 onwards without a clash.
    [LoggerMessage(EventId = 2020, Level = LogLevel.Error, Message = "Embedding document {DocumentId} hit a Voyage rate limit it couldn't wait out; its passages were removed")]
    private static partial void LogRateLimited(ILogger logger, Exception exception, Guid documentId);
}
