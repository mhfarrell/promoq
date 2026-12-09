using Microsoft.Extensions.Options;
using ProMoq.Web.Data;

namespace ProMoq.Web.Ai;

public static partial class AiServiceCollectionExtensions
{
    /// <summary>Log category of the startup lines, so tests can find them.</summary>
    public const string LogCategory = "ProMoq.Web.Ai.AiProviders";

    /// <summary>
    /// Binds <see cref="LlmOptions"/> and <see cref="EmbeddingOptions"/>, and registers <see cref="IQuestionGenerator"/>
    /// and <see cref="IEmbeddingProvider"/> for the configured providers. The choice is made when a service is first
    /// resolved, so test hosts can override settings; <see cref="ValidateAiConfiguration"/> checks them at startup.
    /// </summary>
    public static IServiceCollection AddAiProviders(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<LlmOptions>().Bind(configuration.GetSection(LlmOptions.SectionName));
        services.AddOptions<EmbeddingOptions>().Bind(configuration.GetSection(EmbeddingOptions.SectionName));

        // Real clients arrive in E2 (Voyage) and E3 (Claude). Until then anything but Fake throws: never a silent fallback.
        services.AddSingleton<IQuestionGenerator>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<LlmOptions>>().Value;
            return AiProviderNames.Is(options.Provider, AiProviderNames.Fake)
                ? new FakeQuestionGenerator()
                : throw NotAvailable("LLM_PROVIDER");
        });

        services.AddSingleton<IEmbeddingProvider>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<EmbeddingOptions>>();
            return AiProviderNames.Is(options.Value.Provider, AiProviderNames.Fake)
                ? new FakeEmbeddingProvider(options)
                : throw NotAvailable("EMBEDDING_PROVIDER");
        });

        return services;
    }

    /// <summary>
    /// Runs before migrations, so a bad configuration stops the app before it touches the database. Throws
    /// <see cref="AiConfigurationException"/> naming the variables to fix, otherwise logs the active providers (never keys).
    /// </summary>
    public static WebApplication ValidateAiConfiguration(this WebApplication app)
    {
        var llm = app.Services.GetRequiredService<IOptions<LlmOptions>>().Value;
        var embedding = app.Services.GetRequiredService<IOptions<EmbeddingOptions>>().Value;
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory);

        var errors = AiConfigurationValidator.FindErrors(llm, embedding, PassageModel.EmbeddingDimensions);
        if (errors.Count > 0)
        {
            var exception = AiConfigurationException.FromErrors(errors);
            LogInvalidConfiguration(logger, exception.Message);
            throw exception;
        }

        LogActiveProviders(logger, llm, embedding);
        return app;
    }

    /// <summary>The one startup line naming the active providers and models. Reads no key.</summary>
    public static void LogActiveProviders(ILogger logger, LlmOptions llm, EmbeddingOptions embedding)
    {
        ArgumentNullException.ThrowIfNull(llm);
        ArgumentNullException.ThrowIfNull(embedding);
        LogActiveProviders(logger, llm.Provider, llm.Model, embedding.Provider, embedding.Model, embedding.Dimensions);
    }

    [LoggerMessage(EventId = 1000, Level = LogLevel.Information,
        Message = "AI providers: generation {LlmProvider} (model {LlmModel}), embeddings {EmbeddingProvider} (model {EmbeddingModel}, {EmbeddingDimensions} dimensions)")]
    private static partial void LogActiveProviders(
        ILogger logger, string llmProvider, string llmModel, string embeddingProvider, string embeddingModel, int embeddingDimensions);

    [LoggerMessage(EventId = 1001, Level = LogLevel.Critical, Message = "{Errors}")]
    private static partial void LogInvalidConfiguration(ILogger logger, string errors);

    // The configured value is never echoed: it may hold a key pasted into the wrong variable.
    private static AiConfigurationException NotAvailable(string variable) =>
        new($"{variable} names a provider that has no implementation yet; only {AiProviderNames.Fake} is available. " +
            "Startup validation should have stopped the app before this point.");
}
