using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Identity;
using ExamDuty.Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Persistence;

/// <summary>EF Core context for identity, editable schedules, and published history.</summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<ExamPeriod> ExamPeriods => Set<ExamPeriod>();
    public DbSet<Staff> Staff => Set<Staff>();
    public DbSet<UnavailablePeriod> UnavailablePeriods => Set<UnavailablePeriod>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<ExamSession> ExamSessions => Set<ExamSession>();
    public DbSet<RoomSession> RoomSessions => Set<RoomSession>();
    public DbSet<Roster> Rosters => Set<Roster>();
    public DbSet<DutyAssignment> DutyAssignments => Set<DutyAssignment>();
    public DbSet<RosterVersion> RosterVersions => Set<RosterVersion>();
    public DbSet<PublishedDuty> PublishedDuties => Set<PublishedDuty>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<AcademicSemester> AcademicSemesters => Set<AcademicSemester>();
    public DbSet<AcademicCourse> AcademicCourses => Set<AcademicCourse>();
    public DbSet<ClassSection> ClassSections => Set<ClassSection>();
    public DbSet<CourseOffering> CourseOfferings => Set<CourseOffering>();
    public DbSet<ExaminationOffering> ExaminationOfferings => Set<ExaminationOffering>();
    public DbSet<TimetableImport> TimetableImports => Set<TimetableImport>();
    public DbSet<Building> Buildings => Set<Building>();
    public DbSet<RoomReservation> RoomReservations => Set<RoomReservation>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        AcademicCampusConfiguration.Configure(builder);
        builder.Entity<ApplicationUser>().Property(user => user.FullName).HasMaxLength(100).IsRequired();
    }

    public override int SaveChanges() => SaveChanges(acceptAllChangesOnSuccess: true);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsurePublishedDataIsImmutable();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        SaveChangesAsync(acceptAllChangesOnSuccess: true, cancellationToken);

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        EnsurePublishedDataIsImmutable();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void EnsurePublishedDataIsImmutable()
    {
        var protectedTypes = new[] { typeof(RosterVersion), typeof(PublishedDuty), typeof(AuditLog) };
        var changedEntry = ChangeTracker.Entries()
            .FirstOrDefault(entry =>
                protectedTypes.Contains(entry.Entity.GetType()) &&
                entry.State is EntityState.Modified or EntityState.Deleted);

        if (changedEntry is not null)
        {
            throw new InvalidOperationException(
                $"{changedEntry.Metadata.ClrType.Name} records are immutable and cannot be updated or deleted.");
        }
    }
}
