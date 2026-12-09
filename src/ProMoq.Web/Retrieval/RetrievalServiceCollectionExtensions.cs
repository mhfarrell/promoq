namespace ProMoq.Web.Retrieval;

public static class RetrievalServiceCollectionExtensions
{
    /// <summary>Largest allowed <see cref="RetrievalOptions.MaxRelated"/>: keeps each generation prompt bounded.</summary>
    public const int MaxRelatedLimit = 50;

    /// <summary>
    /// Registers <see cref="IPassageRetriever"/> and binds <see cref="RetrievalOptions"/>. Needs
    /// <c>AddAppDatabase</c> (for the context factory) and <c>AddAiProviders</c> (for the active embedding key).
    /// </summary>
    public static IServiceCollection AddRetrieval(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RetrievalOptions>()
            .Bind(configuration.GetSection(RetrievalOptions.SectionName))
            .Validate(
                o => o.MaxRelated is >= 1 and <= MaxRelatedLimit,
                $"Retrieval:MaxRelated must be between 1 and {MaxRelatedLimit}.")
            .ValidateOnStart();

        services.AddScoped<IPassageRetriever, PassageRetriever>();
        return services;
    }
}
