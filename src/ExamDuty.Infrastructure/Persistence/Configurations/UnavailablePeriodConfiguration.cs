using ExamDuty.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamDuty.Infrastructure.Persistence.Configurations;

internal sealed class UnavailablePeriodConfiguration : IEntityTypeConfiguration<UnavailablePeriod>
{
    public void Configure(EntityTypeBuilder<UnavailablePeriod> builder)
    {
        builder.ToTable("UnavailablePeriods", table => table.HasCheckConstraint("CK_UnavailablePeriods_TimeRange", "[EndTime] > [StartTime]"));
        builder.HasKey(period => period.Id);
        builder.Property(period => period.Date).HasColumnType("date");
        builder.Property(period => period.StartTime).HasColumnType("time");
        builder.Property(period => period.EndTime).HasColumnType("time");
        builder.Property(period => period.Reason).HasMaxLength(200);
        builder.HasIndex(period => new { period.StaffId, period.Date });
        builder.HasOne(period => period.Staff).WithMany(staff => staff.UnavailablePeriods)
            .HasForeignKey(period => period.StaffId).OnDelete(DeleteBehavior.Restrict);
    }
}
