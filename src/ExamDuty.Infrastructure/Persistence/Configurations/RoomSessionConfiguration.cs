using ExamDuty.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamDuty.Infrastructure.Persistence.Configurations;

internal sealed class RoomSessionConfiguration : IEntityTypeConfiguration<RoomSession>
{
    public void Configure(EntityTypeBuilder<RoomSession> builder)
    {
        builder.ToTable("RoomSessions", table => table.HasCheckConstraint("CK_RoomSessions_RequiredInvigilators", "[RequiredInvigilators] BETWEEN 1 AND 10"));
        builder.HasKey(roomSession => roomSession.Id);
        builder.HasIndex(roomSession => new { roomSession.ExamSessionId, roomSession.RoomId }).IsUnique();
        builder.HasOne(roomSession => roomSession.ExamSession).WithMany(session => session.RoomSessions)
            .HasForeignKey(roomSession => roomSession.ExamSessionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(roomSession => roomSession.Room).WithMany(room => room.RoomSessions)
            .HasForeignKey(roomSession => roomSession.RoomId).OnDelete(DeleteBehavior.Restrict);
    }
}
