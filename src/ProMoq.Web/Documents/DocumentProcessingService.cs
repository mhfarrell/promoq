namespace ProMoq.Web.Documents;

/// <summary>
/// Takes jobs off the <see cref="DocumentQueue"/> one at a time and runs each in its own DI scope. One document's
/// failure never stops the loop, and nothing escapes <see cref="ExecuteAsync"/> (that would stop the host).
/// </summary>
public sealed partial class DocumentProcessingService(
    DocumentQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<DocumentProcessingService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var job in queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var processor = scope.ServiceProvider.GetRequiredService<DocumentProcessor>();
                    await processor.ProcessAsync(job, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // The processor handles document failures itself; this is the last line (e.g. the database is down).
                    LogJobFailed(logger, ex, job.DocumentId);
                    UploadReceiver.TryDelete(job.FilePath);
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

    [LoggerMessage(EventId = 2201, Level = LogLevel.Error, Message = "Processing document {DocumentId} failed and its status may not be up to date")]
    private static partial void LogJobFailed(ILogger logger, Exception exception, Guid documentId);
}
