using Microsoft.EntityFrameworkCore;

namespace ProMoq.Web.Data;

public static class DatabaseExtensions
{
    /// <summary>
    /// Registers <see cref="AppDbContext"/> on PostgreSQL with pgvector, using <c>ConnectionStrings:Default</c>: an
    /// <see cref="IDbContextFactory{TContext}"/> for long-lived callers (Blazor circuits, background work), and the
    /// context itself as a scoped service.
    /// </summary>
    public static IServiceCollection AddAppDatabase(this IServiceCollection services)
    {
        // Resolved from IConfiguration when the context is first built, so test hosts can override it.
        services.AddDbContextFactory<AppDbContext>((sp, options) =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")
                ?? throw new InvalidOperationException("Missing connection string: set ConnectionStrings__Default.");
            options.UseNpgsql(connectionString, npgsql => npgsql.UseVector());
        });
        return services;
    }

    /// <summary>Applies pending EF Core migrations (the first one enables the <c>vector</c> extension).</summary>
    public static async Task MigrateDatabaseAsync(this WebApplication app, CancellationToken cancellationToken = default)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // The Npgsql migrator reloads types after migrating, so a vector type created just now is mapped.
        await db.Database.MigrateAsync(cancellationToken);
    }
}
