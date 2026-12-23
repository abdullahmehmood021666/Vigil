using ExamDuty.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamDuty.Infrastructure.Persistence.Configurations;

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications");
        builder.HasKey(notification => notification.Id);
        builder.Property(notification => notification.Message).HasMaxLength(300).IsRequired();
        builder.Property(notification => notification.CreatedAt).HasColumnType("datetime2");
        builder.Property(notification => notification.ReadAt).HasColumnType("datetime2");
        builder.HasIndex(notification => new { notification.StaffId, notification.ReadAt });
        builder.HasOne(notification => notification.Staff).WithMany()
            .HasForeignKey(notification => notification.StaffId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(notification => notification.RosterVersion).WithMany()
            .HasForeignKey(notification => notification.RosterVersionId).OnDelete(DeleteBehavior.Restrict);
    }
}
