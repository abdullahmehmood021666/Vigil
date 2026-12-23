using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ExamDuty.Tests.Unit.Persistence;

public sealed class ImmutabilityTests
{
    [Fact]
    [Trait("Req", "NFR-08")]
    public async Task SaveChangesAsync_ModifiedPublishedDuty_ThrowsAsync()
    {
        await AssertProtectedEntityCannotBeModifiedAsync(new PublishedDuty { Id = 1, StaffName = "Updated" });
    }

    [Fact]
    [Trait("Req", "NFR-08")]
    public async Task SaveChangesAsync_ModifiedRosterVersion_ThrowsAsync()
    {
        await AssertProtectedEntityCannotBeModifiedAsync(new RosterVersion { Id = 1, PublishedByName = "Updated" });
    }

    [Fact]
    [Trait("Req", "NFR-08")]
    public async Task SaveChangesAsync_ModifiedAuditLog_ThrowsAsync()
    {
        await AssertProtectedEntityCannotBeModifiedAsync(new AuditLog { Id = 1, Summary = "Updated" });
    }

    [Fact]
    [Trait("Req", "NFR-08")]
    public async Task SaveChangesAsync_DeletedAuditLog_ThrowsAsync()
    {
        await using var context = CreateContext();
        var auditLog = new AuditLog { Id = 1, Summary = "Original" };
        context.Attach(auditLog);
        context.Entry(auditLog).State = EntityState.Deleted;

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    private static async Task AssertProtectedEntityCannotBeModifiedAsync<TEntity>(TEntity entity)
        where TEntity : class
    {
        await using var context = CreateContext();
        context.Attach(entity);
        context.Entry(entity).State = EntityState.Modified;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());

        Assert.Contains("immutable", exception.Message);
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=(local);Database=Unused;Integrated Security=true;TrustServerCertificate=true")
            .Options;
        return new AppDbContext(options);
    }
}
