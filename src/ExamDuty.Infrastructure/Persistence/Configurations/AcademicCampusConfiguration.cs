using ExamDuty.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Persistence.Configurations;

internal static class AcademicCampusConfiguration
{
    internal static void Configure(ModelBuilder model)
    {
        var departments = model.Entity<Department>();
        departments.Property(item => item.Code).HasMaxLength(20);
        departments.Property(item => item.Name).HasMaxLength(100);
        departments.HasIndex(item => item.Code).IsUnique();

        var semesters = model.Entity<AcademicSemester>();
        semesters.Property(item => item.Name).HasMaxLength(60);
        semesters.HasIndex(item => item.Name).IsUnique();

        var courses = model.Entity<AcademicCourse>();
        courses.Property(item => item.Code).HasMaxLength(20);
        courses.Property(item => item.Title).HasMaxLength(120);
        courses.HasIndex(item => new { item.DepartmentId, item.Code }).IsUnique();
        courses.HasIndex(item => new { item.DepartmentId, item.Title }).IsUnique();
        courses.HasOne(item => item.Department).WithMany().OnDelete(DeleteBehavior.Restrict);

        var sections = model.Entity<ClassSection>();
        sections.Property(item => item.Code).HasMaxLength(30);
        sections.HasIndex(item => new { item.DepartmentId, item.Code }).IsUnique();
        sections.HasOne(item => item.Department).WithMany().OnDelete(DeleteBehavior.Restrict);
        sections.HasOne(item => item.Semester).WithMany().OnDelete(DeleteBehavior.Restrict);
        sections.ToTable(table => table.HasCheckConstraint("CK_Sections_Students", "[Students] IS NULL OR [Students] > 0"));

        var offerings = model.Entity<CourseOffering>();
        offerings.HasIndex(item => new { item.CourseId, item.SectionId }).IsUnique();
        offerings.HasOne(item => item.Course).WithMany().OnDelete(DeleteBehavior.Restrict);
        offerings.HasOne(item => item.Section).WithMany().OnDelete(DeleteBehavior.Restrict);
        offerings.HasOne(item => item.Instructor).WithMany().OnDelete(DeleteBehavior.Restrict);

        var examinations = model.Entity<ExaminationOffering>();
        examinations.HasKey(item => new { item.ExamSessionId, item.CourseOfferingId });
        examinations.Property(item => item.SourceCell).HasMaxLength(140);
        examinations.HasOne(item => item.CourseOffering).WithMany().OnDelete(DeleteBehavior.Restrict);
        examinations.HasOne(item => item.ExamSession).WithMany(item => item.Offerings).OnDelete(DeleteBehavior.Cascade);

        var imports = model.Entity<TimetableImport>();
        imports.Property(item => item.Fingerprint).HasMaxLength(64);
        imports.Property(item => item.SourceSha256).HasMaxLength(64);
        imports.Property(item => item.SourceFile).HasMaxLength(160);
        imports.Property(item => item.PrintedHeading).HasMaxLength(160);
        imports.Property(item => item.FilenameClassification).HasMaxLength(40);
        imports.Property(item => item.PrintedClassification).HasMaxLength(40);
        imports.Property(item => item.SessionLabel).HasMaxLength(40);
        imports.HasIndex(item => item.Fingerprint).IsUnique();
        imports.HasOne(item => item.ExamPeriod).WithMany().OnDelete(DeleteBehavior.Restrict);

        var buildings = model.Entity<Building>();
        buildings.Property(item => item.Code).HasMaxLength(4);
        buildings.Property(item => item.Name).HasMaxLength(80);
        buildings.HasIndex(item => item.Code).IsUnique();
        buildings.ToTable(table => table.HasCheckConstraint("CK_Buildings_NumberRange", "[FirstRoomNumber] BETWEEN 101 AND 999 AND [LastRoomNumber] BETWEEN [FirstRoomNumber] AND 999"));

        var rooms = model.Entity<Room>();
        rooms.Property(item => item.RoomType).HasMaxLength(40);
        rooms.Property(item => item.IsShared).HasDefaultValue(true);
        rooms.HasOne(item => item.Building).WithMany().OnDelete(DeleteBehavior.Restrict);
        rooms.HasOne(item => item.Department).WithMany().OnDelete(DeleteBehavior.Restrict);
        rooms.ToTable(table => table.HasCheckConstraint("CK_Rooms_Capacity", "([NormalCapacity] IS NULL AND [ExamCapacity] IS NULL) OR ([NormalCapacity] IS NOT NULL AND [ExamCapacity] IS NOT NULL AND [ExamCapacity] BETWEEN 1 AND [NormalCapacity])"));

        var reservations = model.Entity<RoomReservation>();
        reservations.Property(item => item.Purpose).HasMaxLength(100);
        reservations.Property(item => item.Notes).HasMaxLength(250);
        reservations.HasIndex(item => new { item.RoomId, item.Date, item.StartTime });
        reservations.HasOne(item => item.Room).WithMany().OnDelete(DeleteBehavior.Restrict);
        reservations.HasOne(item => item.Department).WithMany().OnDelete(DeleteBehavior.Restrict);
        reservations.ToTable(table => table.HasCheckConstraint("CK_RoomReservations_Time", "[StartTime] < [EndTime]"));

        model.Entity<Staff>().HasOne(item => item.Department).WithMany().OnDelete(DeleteBehavior.Restrict);
        model.Entity<ExamSession>().Property(item => item.RequiredRoomType).HasMaxLength(40);
        model.Entity<ExamSession>().ToTable(table => table.HasCheckConstraint("CK_ExamSessions_Students", "[Students] IS NULL OR [Students] > 0"));
    }
}
