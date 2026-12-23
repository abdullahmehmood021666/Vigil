using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExamDuty.Infrastructure.Persistence.Configurations;

internal sealed class StaffConfiguration : IEntityTypeConfiguration<Staff>
{
    public void Configure(EntityTypeBuilder<Staff> builder)
    {
        builder.ToTable("Staff", table =>
        {
            table.HasCheckConstraint("CK_Staff_MaxTotalDuties", "[MaxTotalDuties] BETWEEN 0 AND 50");
            table.HasCheckConstraint("CK_Staff_MaxDutiesPerDay", "[MaxDutiesPerDay] IS NULL OR [MaxDutiesPerDay] BETWEEN 1 AND 10");
        });
        builder.HasKey(staff => staff.Id);
        builder.Property(staff => staff.FullName).HasMaxLength(100).IsRequired();
        builder.Property(staff => staff.EmployeeNumber).HasMaxLength(20).IsRequired();
        builder.Property(staff => staff.Email).HasMaxLength(256);
        builder.Property(staff => staff.AcademicSourceNote).HasMaxLength(200);
        builder.Property(staff => staff.InvigilationEligible).HasDefaultValue(true);
        builder.Property(staff => staff.Designation).HasMaxLength(60);
        builder.Property(staff => staff.CreatedAt).HasColumnType("datetime2");
        builder.HasIndex(staff => staff.EmployeeNumber).IsUnique();
        builder.HasIndex(staff => staff.IsActive);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(staff => staff.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
