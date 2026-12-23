using ExamDuty.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamDuty.Infrastructure.Persistence.Configurations;

internal sealed class PublishedDutyConfiguration : IEntityTypeConfiguration<PublishedDuty>
{
    public void Configure(EntityTypeBuilder<PublishedDuty> builder)
    {
        builder.ToTable("PublishedDuties");
        builder.HasKey(duty => duty.Id);
        builder.Property(duty => duty.StaffName).HasMaxLength(100).IsRequired();
        builder.Property(duty => duty.EmployeeNumber).HasMaxLength(20).IsRequired();
        builder.Property(duty => duty.CourseCode).HasMaxLength(20).IsRequired();
        builder.Property(duty => duty.CourseTitle).HasMaxLength(120).IsRequired();
        builder.Property(duty => duty.RoomName).HasMaxLength(50).IsRequired();
        builder.Property(duty => duty.Date).HasColumnType("date");
        builder.Property(duty => duty.StartTime).HasColumnType("time");
        builder.Property(duty => duty.EndTime).HasColumnType("time");
        builder.Property(duty => duty.Hours).HasPrecision(4, 2);
        builder.HasIndex(duty => new { duty.RosterVersionId, duty.StaffId });
        builder.HasOne(duty => duty.RosterVersion).WithMany(version => version.Duties)
            .HasForeignKey(duty => duty.RosterVersionId).OnDelete(DeleteBehavior.Restrict);
    }
}
