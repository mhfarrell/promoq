using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ProMoq.Web.Exams;

public static class ExamServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IExamSitting"/> (E4) and <see cref="IAttemptReview"/> (E5). Needs <c>AddAppDatabase</c>. Must not depend on the AI providers.
    /// </summary>
    public static IServiceCollection AddExamSitting(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IExamSitting, ExamSitting>();
        services.AddSingleton<IAttemptReview, AttemptReviewService>();
        return services;
    }
}
