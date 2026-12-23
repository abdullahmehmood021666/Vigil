using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExamDuty.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AcademicCampus : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Email",
            table: "Staff",
            type: "nvarchar(256)",
            maxLength: 256,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "nvarchar(256)",
            oldMaxLength: 256);

        migrationBuilder.AddColumn<string>(
            name: "AcademicSourceNote",
            table: "Staff",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DepartmentId",
            table: "Staff",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "InvigilationEligible",
            table: "Staff",
            type: "bit",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<int>(
            name: "BuildingId",
            table: "Rooms",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DepartmentId",
            table: "Rooms",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ExamCapacity",
            table: "Rooms",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "Floor",
            table: "Rooms",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsShared",
            table: "Rooms",
            type: "bit",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsSynthetic",
            table: "Rooms",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "NormalCapacity",
            table: "Rooms",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RoomType",
            table: "Rooms",
            type: "nvarchar(40)",
            maxLength: 40,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RequiredRoomType",
            table: "ExamSessions",
            type: "nvarchar(40)",
            maxLength: 40,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "Students",
            table: "ExamSessions",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "ReserveInstructors",
            table: "ExamPeriods",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "RequiresPasswordChange",
            table: "AspNetUsers",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "AcademicSemesters",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AcademicSemesters", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Buildings",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Code = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: false),
                Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                FirstRoomNumber = table.Column<int>(type: "int", nullable: false),
                LastRoomNumber = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Buildings", x => x.Id);
                table.CheckConstraint("CK_Buildings_NumberRange", "[FirstRoomNumber] BETWEEN 101 AND 999 AND [LastRoomNumber] BETWEEN [FirstRoomNumber] AND 999");
            });

        migrationBuilder.CreateTable(
            name: "Departments",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Departments", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "TimetableImports",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ExamPeriodId = table.Column<int>(type: "int", nullable: false),
                Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                SourceFile = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                SourceSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                PrintedHeading = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                FilenameClassification = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                PrintedClassification = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                SessionLabel = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                ImportedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TimetableImports", x => x.Id);
                table.ForeignKey(
                    name: "FK_TimetableImports_ExamPeriods_ExamPeriodId",
                    column: x => x.ExamPeriodId,
                    principalTable: "ExamPeriods",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "AcademicCourses",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                DepartmentId = table.Column<int>(type: "int", nullable: false),
                Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AcademicCourses", x => x.Id);
                table.ForeignKey(
                    name: "FK_AcademicCourses_Departments_DepartmentId",
                    column: x => x.DepartmentId,
                    principalTable: "Departments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ClassSections",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                DepartmentId = table.Column<int>(type: "int", nullable: false),
                SemesterId = table.Column<int>(type: "int", nullable: false),
                Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                Students = table.Column<int>(type: "int", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ClassSections", x => x.Id);
                table.CheckConstraint("CK_Sections_Students", "[Students] IS NULL OR [Students] > 0");
                table.ForeignKey(
                    name: "FK_ClassSections_AcademicSemesters_SemesterId",
                    column: x => x.SemesterId,
                    principalTable: "AcademicSemesters",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ClassSections_Departments_DepartmentId",
                    column: x => x.DepartmentId,
                    principalTable: "Departments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RoomReservations",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                RoomId = table.Column<int>(type: "int", nullable: false),
                DepartmentId = table.Column<int>(type: "int", nullable: true),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                StartTime = table.Column<TimeOnly>(type: "time", nullable: false),
                EndTime = table.Column<TimeOnly>(type: "time", nullable: false),
                Kind = table.Column<int>(type: "int", nullable: false),
                Purpose = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Notes = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                IsSynthetic = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RoomReservations", x => x.Id);
                table.CheckConstraint("CK_RoomReservations_Time", "[StartTime] < [EndTime]");
                table.ForeignKey(
                    name: "FK_RoomReservations_Departments_DepartmentId",
                    column: x => x.DepartmentId,
                    principalTable: "Departments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RoomReservations_Rooms_RoomId",
                    column: x => x.RoomId,
                    principalTable: "Rooms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "CourseOfferings",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CourseId = table.Column<int>(type: "int", nullable: false),
                SectionId = table.Column<int>(type: "int", nullable: false),
                InstructorId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CourseOfferings", x => x.Id);
                table.ForeignKey(
                    name: "FK_CourseOfferings_AcademicCourses_CourseId",
                    column: x => x.CourseId,
                    principalTable: "AcademicCourses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_CourseOfferings_ClassSections_SectionId",
                    column: x => x.SectionId,
                    principalTable: "ClassSections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_CourseOfferings_Staff_InstructorId",
                    column: x => x.InstructorId,
                    principalTable: "Staff",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ExaminationOfferings",
            columns: table => new
            {
                ExamSessionId = table.Column<int>(type: "int", nullable: false),
                CourseOfferingId = table.Column<int>(type: "int", nullable: false),
                SourcePage = table.Column<int>(type: "int", nullable: true),
                SourceCell = table.Column<string>(type: "nvarchar(140)", maxLength: 140, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ExaminationOfferings", x => new { x.ExamSessionId, x.CourseOfferingId });
                table.ForeignKey(
                    name: "FK_ExaminationOfferings_CourseOfferings_CourseOfferingId",
                    column: x => x.CourseOfferingId,
                    principalTable: "CourseOfferings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ExaminationOfferings_ExamSessions_ExamSessionId",
                    column: x => x.ExamSessionId,
                    principalTable: "ExamSessions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Staff_DepartmentId",
            table: "Staff",
            column: "DepartmentId");

        migrationBuilder.CreateIndex(
            name: "IX_Rooms_BuildingId",
            table: "Rooms",
            column: "BuildingId");

        migrationBuilder.CreateIndex(
            name: "IX_Rooms_DepartmentId",
            table: "Rooms",
            column: "DepartmentId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Rooms_Capacity",
            table: "Rooms",
            sql: "([NormalCapacity] IS NULL AND [ExamCapacity] IS NULL) OR ([NormalCapacity] IS NOT NULL AND [ExamCapacity] IS NOT NULL AND [ExamCapacity] BETWEEN 1 AND [NormalCapacity])");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ExamSessions_Students",
            table: "ExamSessions",
            sql: "[Students] IS NULL OR [Students] > 0");

        migrationBuilder.CreateIndex(
            name: "IX_AcademicCourses_DepartmentId_Code",
            table: "AcademicCourses",
            columns: new[] { "DepartmentId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_AcademicCourses_DepartmentId_Title",
            table: "AcademicCourses",
            columns: new[] { "DepartmentId", "Title" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_AcademicSemesters_Name",
            table: "AcademicSemesters",
            column: "Name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Buildings_Code",
            table: "Buildings",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ClassSections_DepartmentId_Code",
            table: "ClassSections",
            columns: new[] { "DepartmentId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ClassSections_SemesterId",
            table: "ClassSections",
            column: "SemesterId");

        migrationBuilder.CreateIndex(
            name: "IX_CourseOfferings_CourseId_SectionId",
            table: "CourseOfferings",
            columns: new[] { "CourseId", "SectionId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CourseOfferings_InstructorId",
            table: "CourseOfferings",
            column: "InstructorId");

        migrationBuilder.CreateIndex(
            name: "IX_CourseOfferings_SectionId",
            table: "CourseOfferings",
            column: "SectionId");

        migrationBuilder.CreateIndex(
            name: "IX_Departments_Code",
            table: "Departments",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ExaminationOfferings_CourseOfferingId",
            table: "ExaminationOfferings",
            column: "CourseOfferingId");

        migrationBuilder.CreateIndex(
            name: "IX_RoomReservations_DepartmentId",
            table: "RoomReservations",
            column: "DepartmentId");

        migrationBuilder.CreateIndex(
            name: "IX_RoomReservations_RoomId_Date_StartTime",
            table: "RoomReservations",
            columns: new[] { "RoomId", "Date", "StartTime" });

        migrationBuilder.CreateIndex(
            name: "IX_TimetableImports_ExamPeriodId",
            table: "TimetableImports",
            column: "ExamPeriodId");

        migrationBuilder.CreateIndex(
            name: "IX_TimetableImports_Fingerprint",
            table: "TimetableImports",
            column: "Fingerprint",
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_Rooms_Buildings_BuildingId",
            table: "Rooms",
            column: "BuildingId",
            principalTable: "Buildings",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Rooms_Departments_DepartmentId",
            table: "Rooms",
            column: "DepartmentId",
            principalTable: "Departments",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Staff_Departments_DepartmentId",
            table: "Staff",
            column: "DepartmentId",
            principalTable: "Departments",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Rooms_Buildings_BuildingId",
            table: "Rooms");

        migrationBuilder.DropForeignKey(
            name: "FK_Rooms_Departments_DepartmentId",
            table: "Rooms");

        migrationBuilder.DropForeignKey(
            name: "FK_Staff_Departments_DepartmentId",
            table: "Staff");

        migrationBuilder.DropTable(
            name: "Buildings");

        migrationBuilder.DropTable(
            name: "ExaminationOfferings");

        migrationBuilder.DropTable(
            name: "RoomReservations");

        migrationBuilder.DropTable(
            name: "TimetableImports");

        migrationBuilder.DropTable(
            name: "CourseOfferings");

        migrationBuilder.DropTable(
            name: "AcademicCourses");

        migrationBuilder.DropTable(
            name: "ClassSections");

        migrationBuilder.DropTable(
            name: "AcademicSemesters");

        migrationBuilder.DropTable(
            name: "Departments");

        migrationBuilder.DropIndex(
            name: "IX_Staff_DepartmentId",
            table: "Staff");

        migrationBuilder.DropIndex(
            name: "IX_Rooms_BuildingId",
            table: "Rooms");

        migrationBuilder.DropIndex(
            name: "IX_Rooms_DepartmentId",
            table: "Rooms");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Rooms_Capacity",
            table: "Rooms");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ExamSessions_Students",
            table: "ExamSessions");

        migrationBuilder.DropColumn(
            name: "AcademicSourceNote",
            table: "Staff");

        migrationBuilder.DropColumn(
            name: "DepartmentId",
            table: "Staff");

        migrationBuilder.DropColumn(
            name: "InvigilationEligible",
            table: "Staff");

        migrationBuilder.DropColumn(
            name: "BuildingId",
            table: "Rooms");

        migrationBuilder.DropColumn(
            name: "DepartmentId",
            table: "Rooms");

        migrationBuilder.DropColumn(
            name: "ExamCapacity",
            table: "Rooms");

        migrationBuilder.DropColumn(
            name: "Floor",
            table: "Rooms");

        migrationBuilder.DropColumn(
            name: "IsShared",
            table: "Rooms");

        migrationBuilder.DropColumn(
            name: "IsSynthetic",
            table: "Rooms");

        migrationBuilder.DropColumn(
            name: "NormalCapacity",
            table: "Rooms");

        migrationBuilder.DropColumn(
            name: "RoomType",
            table: "Rooms");

        migrationBuilder.DropColumn(
            name: "RequiredRoomType",
            table: "ExamSessions");

        migrationBuilder.DropColumn(
            name: "Students",
            table: "ExamSessions");

        migrationBuilder.DropColumn(
            name: "ReserveInstructors",
            table: "ExamPeriods");

        migrationBuilder.DropColumn(
            name: "RequiresPasswordChange",
            table: "AspNetUsers");

        migrationBuilder.AlterColumn<string>(
            name: "Email",
            table: "Staff",
            type: "nvarchar(256)",
            maxLength: 256,
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "nvarchar(256)",
            oldMaxLength: 256,
            oldNullable: true);
    }
}
