namespace ProMoq.Web.Mocks;

/// <summary>
/// Takes mocks off the <see cref="MockQueue"/> one at a time and builds each in its own DI scope. One mock's failure
/// never stops the loop, and nothing escapes <see cref="ExecuteAsync"/> (that would stop the host). Mocks still queued
/// at shutdown stay Generating; startup recovery settles them.
/// </summary>
public sealed partial class MockGenerationService(
    MockQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<MockGenerationService> logger) : BackgroundService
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
                    var builder = scope.ServiceProvider.GetRequiredService<MockBuilder>();
                    await builder.BuildAsync(job.MockId, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // The builder settles failed mocks itself; this is the last line (e.g. the database is down).
                    LogJobFailed(logger, ex, job.MockId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    [LoggerMessage(EventId = 3101, Level = LogLevel.Error, Message = "Generating mock {MockId} failed and its status may not be up to date")]
    private static partial void LogJobFailed(ILogger logger, Exception exception, Guid mockId);
}
