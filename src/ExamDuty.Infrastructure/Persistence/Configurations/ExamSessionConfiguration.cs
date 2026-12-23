using ExamDuty.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamDuty.Infrastructure.Persistence.Configurations;

internal sealed class ExamSessionConfiguration : IEntityTypeConfiguration<ExamSession>
{
    public void Configure(EntityTypeBuilder<ExamSession> builder)
    {
        builder.ToTable("ExamSessions", table => table.HasCheckConstraint("CK_ExamSessions_TimeRange", "[EndTime] > [StartTime]"));
        builder.HasKey(session => session.Id);
        builder.Property(session => session.CourseCode).HasMaxLength(20).IsRequired();
        builder.Property(session => session.CourseTitle).HasMaxLength(120).IsRequired();
        builder.Property(session => session.Date).HasColumnType("date");
        builder.Property(session => session.StartTime).HasColumnType("time");
        builder.Property(session => session.EndTime).HasColumnType("time");
        builder.Ignore(session => session.Hours);
        builder.HasIndex(session => new { session.ExamPeriodId, session.Date, session.StartTime });
        builder.HasOne(session => session.ExamPeriod).WithMany(period => period.Sessions)
            .HasForeignKey(session => session.ExamPeriodId).OnDelete(DeleteBehavior.Restrict);
    }
}
