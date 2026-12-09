namespace ProMoq.Web.Ai;

public static class AiServiceCollectionExtensions
{
    /// <summary>Binds <see cref="LlmOptions"/> and <see cref="EmbeddingOptions"/>.</summary>
    public static IServiceCollection AddAiProviders(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<LlmOptions>().Bind(configuration.GetSection(LlmOptions.SectionName));
        services.AddOptions<EmbeddingOptions>().Bind(configuration.GetSection(EmbeddingOptions.SectionName));

        // S1.2.1 registers IQuestionGenerator and IEmbeddingProvider (Fake / Anthropic / Voyage) here.
        return services;
    }

    /// <summary>Runs before migrations, so a bad configuration stops the app before it touches the database.</summary>
    public static WebApplication ValidateAiConfiguration(this WebApplication app)
    {
        // S1.2.1 fills this in: missing keys, Embedding:Dimensions vs PassageModel.EmbeddingDimensions, log active providers.
        return app;
    }
}
