namespace ProMoq.Web.Documents;

/// <summary>
/// Takes jobs off the <see cref="DocumentQueue"/> one at a time and runs each in its own DI scope. One document's
/// failure never stops the loop, and nothing escapes <see cref="ExecuteAsync"/> (that would stop the host).
/// Each run gets its own cancellation, linked to shutdown, so deleting the document being processed stops just that
/// run (S2.3.1) and the loop moves on to the next job.
/// </summary>
public sealed partial class DocumentProcessingService(
    DocumentQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<DocumentProcessingService> logger) : BackgroundService
{
    private readonly Lock _runLock = new();
    private CurrentRun? _current;

    /// <summary>
    /// Stops the run of <paramref name="documentId"/> if it's the document being processed now (S2.3.1). A document
    /// still queued isn't affected here: once its row is gone, its job is skipped when it comes up.
    /// </summary>
    /// <returns>True if the document was being processed; its run then removes its own temp file.</returns>
    public async Task<bool> CancelRunAsync(Guid documentId)
    {
        CancellationTokenSource? cancel;
        lock (_runLock)
        {
            cancel = _current is { } run && run.DocumentId == documentId ? run.Cancel : null;
        }

        if (cancel is null)
        {
            return false;
        }

        try
        {
            // Callbacks run on the thread pool, never inline on the caller's thread (a Blazor circuit), so the
            // processor's code never picks up the caller's synchronization context.
            await cancel.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            // The run ended in the meantime, and removed its temp file as it did.
        }

        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var job in queue.Reader.ReadAllAsync(stoppingToken))
            {
                using var run = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                lock (_runLock)
                {
                    _current = new CurrentRun(job.DocumentId, run);
                }

                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var processor = scope.ServiceProvider.GetRequiredService<DocumentProcessor>();
                    await processor.ProcessAsync(job, run.Token);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (OperationCanceledException) when (run.IsCancellationRequested)
                {
                    // Deleted while processing: the processor stopped without writing and removed its temp file.
                    LogDeletedWhileProcessing(logger, job.DocumentId);
                }
                catch (Exception ex)
                {
                    // The processor handles document failures itself; this is the last line (e.g. the database is down).
                    LogJobFailed(logger, ex, job.DocumentId);
                    UploadReceiver.TryDelete(job.FilePath);
                }
                finally
                {
                    lock (_runLock)
                    {
                        _current = null;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }

        // Jobs still queued at shutdown: drop their temp files now. Startup recovery marks their documents Failed.
        while (queue.Reader.TryRead(out var pending))
        {
            UploadReceiver.TryDelete(pending.FilePath);
        }
    }

    private sealed record CurrentRun(Guid DocumentId, CancellationTokenSource Cancel);

    [LoggerMessage(EventId = 2201, Level = LogLevel.Error, Message = "Processing document {DocumentId} failed and its status may not be up to date")]
    private static partial void LogJobFailed(ILogger logger, Exception exception, Guid documentId);

    [LoggerMessage(EventId = 2202, Level = LogLevel.Information, Message = "Document {DocumentId} was deleted while processing; its run was stopped")]
    private static partial void LogDeletedWhileProcessing(ILogger logger, Guid documentId);
}
