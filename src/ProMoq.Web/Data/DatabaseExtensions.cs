using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ProMoq.Web.Data;

public static class DatabaseExtensions
{
    /// <summary>Registers <see cref="AppDbContext"/> on PostgreSQL with pgvector, using <c>ConnectionStrings:Default</c>.</summary>
    public static IServiceCollection AddAppDatabase(this IServiceCollection services)
    {
        // Resolved from IConfiguration when the context is first built, so test hosts can override it.
        services.AddDbContext<AppDbContext>((sp, options) =>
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
        await db.Database.MigrateAsync(cancellationToken);

        // The vector type may have been created just now: reload types so Npgsql maps it on this pool.
        if (db.Database.GetDbConnection() is NpgsqlConnection connection)
        {
            await connection.OpenAsync(cancellationToken);
            await connection.ReloadTypesAsync(cancellationToken);
        }
    }
}
