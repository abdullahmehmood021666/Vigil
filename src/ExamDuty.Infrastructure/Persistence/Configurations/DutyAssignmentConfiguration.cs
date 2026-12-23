using ExamDuty.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamDuty.Infrastructure.Persistence.Configurations;

internal sealed class DutyAssignmentConfiguration : IEntityTypeConfiguration<DutyAssignment>
{
    public void Configure(EntityTypeBuilder<DutyAssignment> builder)
    {
        builder.ToTable("DutyAssignments");
        builder.HasKey(assignment => assignment.Id);
        builder.Property(assignment => assignment.Source).HasConversion<string>().HasMaxLength(12);
        builder.Property(assignment => assignment.AssignedAt).HasColumnType("datetime2");
        builder.HasIndex(assignment => new { assignment.RosterId, assignment.RoomSessionId, assignment.StaffId }).IsUnique();
        builder.HasIndex(assignment => new { assignment.RosterId, assignment.StaffId });
        builder.HasIndex(assignment => new { assignment.RosterId, assignment.RoomSessionId });
        builder.HasOne(assignment => assignment.Roster).WithMany(roster => roster.DutyAssignments)
            .HasForeignKey(assignment => assignment.RosterId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(assignment => assignment.RoomSession).WithMany(roomSession => roomSession.DutyAssignments)
            .HasForeignKey(assignment => assignment.RoomSessionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(assignment => assignment.Staff).WithMany(staff => staff.DutyAssignments)
            .HasForeignKey(assignment => assignment.StaffId).OnDelete(DeleteBehavior.Restrict);
    }
}
