using ExamDuty.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamDuty.Infrastructure.Persistence.Configurations;

internal sealed class RosterConfiguration : IEntityTypeConfiguration<Roster>
{
    public void Configure(EntityTypeBuilder<Roster> builder)
    {
        builder.ToTable("Rosters");
        builder.HasKey(roster => roster.Id);
        builder.Property(roster => roster.Name).HasMaxLength(100).IsRequired();
        builder.Property(roster => roster.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(roster => roster.CreatedAt).HasColumnType("datetime2");
        builder.Property(roster => roster.RowVersion).IsRowVersion();
        builder.HasIndex(roster => roster.ExamPeriodId).IsUnique();
    }
}
