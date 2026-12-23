using ExamDuty.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamDuty.Infrastructure.Persistence.Configurations;

internal sealed class RosterVersionConfiguration : IEntityTypeConfiguration<RosterVersion>
{
    public void Configure(EntityTypeBuilder<RosterVersion> builder)
    {
        builder.ToTable("RosterVersions");
        builder.HasKey(version => version.Id);
        builder.Property(version => version.PublishedByUserId).HasMaxLength(450).IsRequired();
        builder.Property(version => version.PublishedByName).HasMaxLength(100).IsRequired();
        builder.Property(version => version.PublishedAt).HasColumnType("datetime2");
        builder.Property(version => version.Note).HasMaxLength(200);
        builder.HasIndex(version => new { version.RosterId, version.VersionNumber }).IsUnique();
        builder.HasOne(version => version.Roster).WithMany(roster => roster.Versions)
            .HasForeignKey(version => version.RosterId).OnDelete(DeleteBehavior.Restrict);
    }
}
