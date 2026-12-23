using ExamDuty.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamDuty.Infrastructure.Persistence.Configurations;

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs");
        builder.HasKey(log => log.Id);
        builder.Property(log => log.Timestamp).HasColumnType("datetime2");
        builder.Property(log => log.UserId).HasMaxLength(450).IsRequired();
        builder.Property(log => log.UserName).HasMaxLength(100).IsRequired();
        builder.Property(log => log.Action).HasConversion<string>().HasMaxLength(32);
        builder.Property(log => log.EntityType).HasMaxLength(100).IsRequired();
        builder.Property(log => log.Summary).HasMaxLength(300).IsRequired();
        builder.Property(log => log.OldValue).HasColumnType("nvarchar(max)");
        builder.Property(log => log.NewValue).HasColumnType("nvarchar(max)");
        builder.HasIndex(log => log.Timestamp);
    }
}
