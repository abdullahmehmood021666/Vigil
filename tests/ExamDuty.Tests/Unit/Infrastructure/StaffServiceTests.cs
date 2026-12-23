using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Identity;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Services;
using ExamDuty.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ExamDuty.Tests.Unit.Infrastructure;

public sealed class StaffServiceTests
{
    [Fact]
    public async Task CreateAsync_WhenNotCoordinator_ReturnsForbiddenAndWritesNothingAsync()
    {
        var service = new StaffService(null!, new FakeCurrentUser(false));

        var result = await service.CreateAsync(new StaffInput("Test Person", "T-1", "test@example.test", null, 5, 2));

        Assert.False(result.IsSuccess);
        Assert.Equal("Forbidden", result.Error?.Code);
    }

    [Fact]
    public async Task CreateAsync_WithInvalidDutyLimit_ReturnsValidationErrorAsync()
    {
        var service = new StaffService(null!, new FakeCurrentUser(true));

        var result = await service.CreateAsync(new StaffInput("Test Person", "T-1", "test@example.test", null, -1, 2));

        Assert.False(result.IsSuccess);
        Assert.Equal("InvalidDutyLimit", result.Error?.Code);
    }

    [Fact]
    public async Task CreateAsync_WithDuplicateEmployeeNumber_ReturnsExpectedErrorAsync()
    {
        using var factory = new TestApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = new StaffService(db, new FakeCurrentUser(true));
        var existing = await db.Staff.AsNoTracking().FirstAsync();

        var result = await service.CreateAsync(new StaffInput(
            "Another Person", existing.EmployeeNumber, "another-person@example.test", null, 5, 2));

        Assert.False(result.IsSuccess);
        Assert.Equal("DuplicateEmployeeNumber", result.Error?.Code);
    }

    [Fact]
    public async Task DeactivateAsync_WhenNotCoordinator_ReturnsForbiddenAsync()
    {
        var service = new StaffService(null!, new FakeCurrentUser(false));

        var result = await service.DeactivateAsync(1);

        Assert.False(result.IsSuccess);
        Assert.Equal("Forbidden", result.Error?.Code);
    }

    [Fact]
    public async Task AddUnavailabilityAsync_WhenNotCoordinator_ReturnsForbiddenAsync()
    {
        var service = new StaffService(null!, new FakeCurrentUser(false));

        var result = await service.AddUnavailabilityAsync(
            1, new UnavailabilityInput(new DateOnly(2026, 12, 2), new TimeOnly(9, 0), new TimeOnly(10, 0), null));

        Assert.False(result.IsSuccess);
        Assert.Equal("Forbidden", result.Error?.Code);
    }

    [Fact]
    public async Task AddUnavailabilityAsync_WhenEndIsNotAfterStart_ReturnsValidationErrorAsync()
    {
        var service = new StaffService(null!, new FakeCurrentUser(true));

        var result = await service.AddUnavailabilityAsync(
            1, new UnavailabilityInput(new DateOnly(2026, 12, 2), new TimeOnly(10, 0), new TimeOnly(9, 0), null));

        Assert.False(result.IsSuccess);
        Assert.Equal("InvalidUnavailabilityTime", result.Error?.Code);
    }

    private sealed class FakeCurrentUser(bool isCoordinator) : ICurrentUser
    {
        public string Id => "unit-test";
        public string Name => "Unit Test";
        public bool IsCoordinator => isCoordinator;
    }
}
