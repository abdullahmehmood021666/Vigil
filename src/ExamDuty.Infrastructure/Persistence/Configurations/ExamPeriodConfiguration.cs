using ExamDuty.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamDuty.Infrastructure.Persistence.Configurations;

internal sealed class ExamPeriodConfiguration : IEntityTypeConfiguration<ExamPeriod>
{
    public void Configure(EntityTypeBuilder<ExamPeriod> builder)
    {
        builder.ToTable("ExamPeriods", table => table.HasCheckConstraint("CK_ExamPeriods_DateRange", "[EndDate] >= [StartDate]"));
        builder.HasKey(period => period.Id);
        builder.Property(period => period.Name).HasMaxLength(100).IsRequired();
        builder.Property(period => period.StartDate).HasColumnType("date");
        builder.Property(period => period.EndDate).HasColumnType("date");
        builder.HasIndex(period => period.IsActive).IsUnique().HasFilter("[IsActive] = 1");
        builder.HasOne(period => period.Roster).WithOne(roster => roster.ExamPeriod)
            .HasForeignKey<Roster>(roster => roster.ExamPeriodId).OnDelete(DeleteBehavior.Restrict);
    }
}
