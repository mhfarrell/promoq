using Microsoft.Extensions.DependencyInjection.Extensions;
using ProMoq.Web.Retrieval;

namespace ProMoq.Web.Mocks;

public static partial class MockServiceCollectionExtensions
{
    /// <summary>Log category of the startup recovery line.</summary>
    public const string RecoveryLogCategory = "ProMoq.Web.Mocks.Recovery";

    /// <summary>
    /// Registers <see cref="IMockGenerator"/>, the generation queue and its background worker, and binds
    /// <see cref="GenerationOptions"/>. Needs <c>AddAppDatabase</c>, <c>AddAiProviders</c> (for
    /// <c>IQuestionGenerator</c>) and an <c>IPassageRetriever</c> registration.
    /// </summary>
    public static IServiceCollection AddMockGeneration(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GenerationOptions>()
            .Bind(configuration.GetSection(GenerationOptions.SectionName))
            .Validate(
                o => o.MaxParallel is >= 1 and <= GenerationOptions.MaxParallelLimit,
                $"Generation:MaxParallel must be between 1 and {GenerationOptions.MaxParallelLimit}.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IRandomSource, SystemRandomSource>();
        services.AddSingleton<MockQueue>();
        services.AddSingleton<IMockStore, MockStore>();
        services.AddScoped<MockBuilder>();
        services.AddScoped<IMockGenerator, MockGenerator>();
        services.AddHostedService<MockGenerationService>();

        // TEMPORARY until the retrieval branch (AddRetrieval) is merged: development hosts validate the container on
        // build, so a missing IPassageRetriever stops startup. AddRetrieval's AddScoped wins in either call order.
        // Delete this registration once AddRetrieval is in Program.cs.
        services.TryAddScoped<IPassageRetriever>(_ => throw new InvalidOperationException(
            "No IPassageRetriever is registered: call AddRetrieval before resolving the mock generator."));
        return services;
    }

    /// <summary>
    /// Runs after migrations and before the app serves requests, so it can't touch a mock this run creates. The queue
    /// lives in memory, so a mock still Generating when the app stopped will never finish: it becomes Ready if any
    /// question passed (those are stored whole), otherwise Failed ("interrupted").
    /// </summary>
    public static async Task RecoverInterruptedMocksAsync(this WebApplication app, CancellationToken cancellationToken = default)
    {
        var store = app.Services.GetRequiredService<IMockStore>();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(RecoveryLogCategory);

        var recovered = await store.RecoverInterruptedAsync(cancellationToken);
        if (recovered.Ready + recovered.Failed > 0)
        {
            LogRecovered(logger, recovered.Ready, recovered.Failed);
        }
    }

    [LoggerMessage(EventId = 3301, Level = LogLevel.Warning, Message = "Mocks interrupted by a restart: {Ready} kept as Ready, {Failed} marked Failed")]
    private static partial void LogRecovered(ILogger logger, int ready, int failed);
}
