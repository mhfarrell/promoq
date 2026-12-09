using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ProMoq.Web.Data;

namespace ProMoq.Web.Documents;

public static partial class DocumentServiceCollectionExtensions
{
    /// <summary>Log category of the startup recovery line.</summary>
    public const string RecoveryLogCategory = "ProMoq.Web.Documents.Recovery";

    /// <summary>
    /// Registers <see cref="IDocumentLibrary"/>, the processing queue and its background worker. Needs
    /// <see cref="DatabaseExtensions.AddAppDatabase"/> and an <c>IEmbeddingProvider</c> (<c>AddAiProviders</c>).
    /// </summary>
    public static IServiceCollection AddDocumentLibrary(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DocumentOptions>()
            .Bind(configuration.GetSection(DocumentOptions.SectionName))
            .Validate(o => o.MaxUploadBytes >= 5, "Documents:MaxUploadBytes must be at least 5.")
            .Validate(o => o.MaxPages >= 1, "Documents:MaxPages must be at least 1.")
            .Validate(o => o.PagesPerBatch >= 1, "Documents:PagesPerBatch must be at least 1.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.UploadDirectory), "Documents:UploadDirectory must be set.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<DocumentQueue>();
        services.AddScoped<DocumentProcessor>();
        services.AddScoped<IDocumentLibrary, DocumentLibrary>();

        // One instance, both the hosted worker and what DocumentLibrary calls to cancel a deleted document's run.
        services.AddSingleton<DocumentProcessingService>();
        services.AddHostedService(sp => sp.GetRequiredService<DocumentProcessingService>());
        return services;
    }

    /// <summary>
    /// Runs after migrations and before the app serves requests. The queue lives in memory, so a document that was
    /// Pending or Processing when the app stopped will never finish: it's marked Failed ("interrupted"), its passages
    /// are removed, and every leftover temp upload is deleted (the original file is never kept).
    /// </summary>
    public static async Task RecoverInterruptedDocumentsAsync(this WebApplication app, CancellationToken cancellationToken = default)
    {
        var options = app.Services.GetRequiredService<IOptions<DocumentOptions>>().Value;
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(RecoveryLogCategory);

        Directory.CreateDirectory(options.UploadDirectory);
        foreach (var file in Directory.EnumerateFiles(options.UploadDirectory, "*" + DocumentOptions.TempFileExtension))
        {
            UploadReceiver.TryDelete(file);
        }

        var dbFactory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        await db.Passages
            .Where(p => p.Document!.Status == DocumentStatus.Pending || p.Document.Status == DocumentStatus.Processing)
            .ExecuteDeleteAsync(cancellationToken);
        var interrupted = await db.Documents
            .Where(d => d.Status == DocumentStatus.Pending || d.Status == DocumentStatus.Processing)
            .ExecuteUpdateAsync(
                s => s.SetProperty(d => d.Status, DocumentStatus.Failed)
                    .SetProperty(d => d.FailureReason, DocumentMessages.Interrupted),
                cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        if (interrupted > 0)
        {
            LogRecovered(logger, interrupted);
        }
    }

    [LoggerMessage(EventId = 2301, Level = LogLevel.Warning, Message = "{Count} document(s) were interrupted by a restart and marked Failed")]
    private static partial void LogRecovered(ILogger logger, int count);
}
