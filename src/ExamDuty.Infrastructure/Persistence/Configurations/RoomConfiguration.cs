using ExamDuty.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamDuty.Infrastructure.Persistence.Configurations;

internal sealed class RoomConfiguration : IEntityTypeConfiguration<Room>
{
    public void Configure(EntityTypeBuilder<Room> builder)
    {
        builder.ToTable("Rooms");
        builder.HasKey(room => room.Id);
        builder.Property(room => room.Name).HasMaxLength(50).IsRequired();
        builder.Property(room => room.Location).HasMaxLength(80);
        builder.HasIndex(room => room.Name).IsUnique();
    }
}
