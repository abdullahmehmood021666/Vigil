using ExamDuty.Infrastructure.Persistence.Seeding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ExamDuty.Infrastructure.Persistence;

/// <summary>Applies migrations and bootstraps Identity while SQL Server starts.</summary>
public static class DatabaseInitializer
{
    public static async Task InitializeAsync(
        IServiceProvider services,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var startedAt = DateTime.UtcNow;

        while (true)
        {
            try
            {
                await context.Database.MigrateAsync(cancellationToken);
                logger.LogInformation("Database migrations are up to date");
                await scope.ServiceProvider.GetRequiredService<AdminBootstrap>().InitializeAsync(cancellationToken);
                return;
            }
            catch (SqlException exception) when (DateTime.UtcNow - startedAt < TimeSpan.FromSeconds(30))
            {
                logger.LogWarning(exception, "SQL Server is not ready yet; retrying database initialization");
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }
    }
}
