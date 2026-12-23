using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ExamDuty.Tests.Support;

public sealed class TestApplicationFactory : WebApplicationFactory<Program>
{
    public const string CoordinatorPassword = "VigilTest!2026Access";

    private readonly string _connectionString = CreateConnectionString();
    public string CoordinatorEmail { get; } = $"coordinator-{Guid.NewGuid():N}@test.vigil.local";
    public bool SeedDemoData { get; set; } = true;
    public string? AdministratorEmail { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = _connectionString,
                ["AdminBootstrap:Email"] = AdministratorEmail,
                ["AdminBootstrap:Password"] = AdministratorEmail is null ? null : CoordinatorPassword
            };
            configuration.AddInMemoryCollection(settings);
        });
        builder.ConfigureTestServices(services =>
        {
            if (SeedDemoData)
            {
                services.AddSingleton(this);
                services.AddScoped<LegacyScheduleFixture>();
                services.AddHostedService<FixtureStartup>();
            }
            services.RemoveAll<AppDbContext>();
            services.AddScoped(_ => new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlServer(_connectionString)
                    .Options));
        });
    }

    private sealed class FixtureStartup(IServiceScopeFactory scopes) : Microsoft.Extensions.Hosting.IHostedService
    {
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<LegacyScheduleFixture>().SeedAsync();
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlServer(_connectionString)
                .Options;
            using var context = new AppDbContext(options);
            context.Database.EnsureDeleted();
        }
    }

    private static string CreateConnectionString()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__TestDb")
            ?? "Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True";
        var builder = new SqlConnectionStringBuilder(baseConnectionString)
        {
            InitialCatalog = $"VigilTests_{Guid.NewGuid():N}"
        };
        return builder.ConnectionString;
    }
}

public sealed class IntegrationCurrentUser : ICurrentUser
{
    public string Id => "integration-test";

    public string Name => "Integration Coordinator";

    public bool IsCoordinator => true;
}
