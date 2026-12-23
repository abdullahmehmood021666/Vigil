using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Common;
using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Services;

public sealed class TimetableService(AppDbContext db, ICurrentUser actor)
{
    public async Task<ServiceResult<TimetablePreview>> PreviewAsync(TimetableDataset data, bool excludeFlagged, CancellationToken ct)
    {
        if (!actor.CanManageExams)
        {
            return ServiceResult<TimetablePreview>.Failure("Forbidden", "Exam operations access is required.");
        }

        if (!Valid(data.Name, 100) || !Valid(data.DepartmentCode, 20) || !Valid(data.DepartmentName, 100)
            || !Valid(data.SourceFile, 160) || data.SourceFile.IndexOfAny(['/', '\\']) >= 0
            || !Valid(data.SourceSha256, 64) || data.SourceSha256.Length != 64 || !data.SourceSha256.All(Uri.IsHexDigit)
            || !Valid(data.PrintedHeading, 160) || !Valid(data.FilenameClassification, 40) || !Valid(data.PrintedClassification, 40)
            || !Valid(data.SessionLabel, 40) || data.Entries is not { Length: > 0 and <= 600 } || data.Start >= data.End
            || data.Entries.Any(item => item is null || !Valid(item.Section, 30) || Semester(item.Section) == 0
                || !Valid(item.Course, 120) || !Valid(item.Instructor, 100) || !Valid(item.Cell, 140) || item.Page < 1 || item.Date.Year < 2000))
        {
            return ServiceResult<TimetablePreview>.Failure("InvalidDataset", "Check the dataset metadata, source references, times and entries.");
        }

        var all = data.Entries;
        if (all.GroupBy(item => (item.Page, Key(item.Cell))).Any(group => group.Count() > 1)
            || all.GroupBy(item => (Key(item.Section), Key(item.Course))).Any(group => group.Count() > 1))
        {
            return ServiceResult<TimetablePreview>.Failure("DuplicateEntry", "The dataset repeats an offering or source cell.");
        }
        var selected = all.Where(item => !excludeFlagged || !item.ReviewRequired).ToArray();
        var warnings = all.GroupBy(item => (item.Date, Key(item.Section))).Where(group => group.Count() > 1)
            .Select(group => $"{group.Key.Date:dd MMM yyyy}: {group.Key.Item2} has simultaneous entries at {data.Start:HH:mm}–{data.End:HH:mm} PKT ({string.Join(", ", group.Select(item => $"{item.Course} [page {item.Page}, {item.Cell}]"))}).").ToList();
        if (!string.Equals(data.FilenameClassification, data.PrintedClassification, StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add($"Filename classification: {data.FilenameClassification}. Printed classification: {data.PrintedClassification}.");
        }
        warnings.Add("Room assignments and student counts are absent from the source.");
        if (excludeFlagged && selected.Length != all.Length)
        {
            warnings.Add($"{all.Length - selected.Length} flagged entries will stay in the source dataset only.");
        }

        var digest = Fingerprint(data);
        var exists = await db.TimetableImports.AnyAsync(item => item.Fingerprint == digest || item.SourceSha256 == digest, ct);
        return ServiceResult<TimetablePreview>.Success(new(data, all.Select(item => NameKey(item.Instructor)).Distinct().Count(),
            all.Select(item => Key(item.Course)).Distinct().Count(), all.Select(item => Key(item.Section)).Distinct().Count(), warnings, selected, exists));
    }

    public async Task<ServiceResult<int>> ImportAsync(TimetableDataset data, bool excludeFlagged, bool acknowledge, bool demo, CancellationToken ct)
    {
        var preview = await PreviewAsync(data, excludeFlagged, ct);
        if (preview.Value is not { } reviewed)
        {
            return ServiceResult<int>.Failure(preview.Error!.Code, preview.Error.Message);
        }
        if (!acknowledge || reviewed.Selected.Count == 0 || reviewed.Selected.GroupBy(item => (item.Date, Key(item.Section))).Any(group => group.Count() > 1))
        {
            return ServiceResult<int>.Failure("UnresolvedTimetable", "Acknowledge the preview and resolve simultaneous section entries before importing.");
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockImportAsync(db, ct);
        var digest = Fingerprint(data);
        if (await db.TimetableImports.AnyAsync(item => item.Fingerprint == digest || item.SourceSha256 == digest, ct)
            || await db.ExamPeriods.AnyAsync(item => item.Name == data.Name, ct))
        {
            return ServiceResult<int>.Failure("DuplicateImport", "This source or examination period is already present.");
        }

        var department = await db.Departments.SingleOrDefaultAsync(item => item.Code == data.DepartmentCode, ct)
            ?? new Department { Code = data.DepartmentCode.Trim().ToUpperInvariant(), Name = data.DepartmentName.Trim() };
        var semesters = (await db.AcademicSemesters.ToListAsync(ct)).ToDictionary(item => Key(item.Name));
        var courses = (await db.AcademicCourses.Where(item => item.DepartmentId == department.Id).ToListAsync(ct)).ToDictionary(item => Key(item.Title));
        var sections = (await db.ClassSections.Where(item => item.DepartmentId == department.Id).ToListAsync(ct)).ToDictionary(item => Key(item.Code));
        var faculty = (await db.Staff.Where(item => item.DepartmentId == department.Id).OrderBy(item => item.Id).ToListAsync(ct))
            .GroupBy(item => NameKey(item.FullName)).ToDictionary(item => item.Key, item => item.First());
        var offerings = (await db.CourseOfferings.Where(item => item.Course.DepartmentId == department.Id)
            .Include(item => item.Course).Include(item => item.Section).ToListAsync(ct))
            .ToDictionary(item => (Key(item.Course.Title), Key(item.Section.Code)));
        var period = new ExamPeriod
        {
            Name = data.Name.Trim(),
            StartDate = reviewed.Selected.Min(item => item.Date),
            EndDate = reviewed.Selected.Max(item => item.Date),
            IsActive = !await db.ExamPeriods.AnyAsync(item => item.IsActive, ct),
            ReserveInstructors = demo
        };
        db.ExamPeriods.Add(period);
        db.TimetableImports.Add(new TimetableImport
        {
            ExamPeriod = period,
            Fingerprint = digest,
            SourceFile = data.SourceFile,
            SourceSha256 = data.SourceSha256,
            PrintedHeading = data.PrintedHeading,
            FilenameClassification = data.FilenameClassification,
            PrintedClassification = data.PrintedClassification,
            SessionLabel = data.SessionLabel,
            ImportedAt = DateTime.UtcNow
        });

        foreach (var row in data.Entries)
        {
            if (!faculty.ContainsKey(NameKey(row.Instructor)))
            {
                var staff = new Staff
                {
                    Department = department,
                    FullName = row.Instructor.Trim(),
                    EmployeeNumber = InternalCode("FAC", department.Code, NameKey(row.Instructor)),
                    MaxTotalDuties = demo ? 8 : 0,
                    MaxDutiesPerDay = demo ? 1 : null,
                    CreatedAt = DateTime.UtcNow,
                    AcademicSourceNote = !string.IsNullOrWhiteSpace(data.DepartmentHead) && NameKey(data.DepartmentHead) == NameKey(row.Instructor)
                        ? "Identified as HoD Software Engineering in the source timetable." : null
                };
                faculty.Add(NameKey(row.Instructor), staff);
                db.Staff.Add(staff);
            }
            if (!courses.ContainsKey(Key(row.Course)))
            {
                var course = new AcademicCourse { Department = department, Code = InternalCode("CRS", department.Code, Key(row.Course)), Title = row.Course.Trim() };
                courses.Add(Key(row.Course), course);
                db.AcademicCourses.Add(course);
            }
            if (!sections.ContainsKey(Key(row.Section)))
            {
                var semesterName = "Semester " + Semester(row.Section).ToString(CultureInfo.InvariantCulture);
                if (!semesters.TryGetValue(Key(semesterName), out var semester))
                {
                    semester = new AcademicSemester { Name = semesterName };
                    semesters.Add(Key(semesterName), semester);
                    db.AcademicSemesters.Add(semester);
                }
                var section = new ClassSection { Department = department, Semester = semester, Code = Key(row.Section), Students = demo ? 32 : null };
                sections.Add(Key(row.Section), section);
                db.ClassSections.Add(section);
            }
            var key = (Key(row.Course), Key(row.Section));
            if (!offerings.TryGetValue(key, out var offering))
            {
                offering = new CourseOffering { Course = courses[key.Item1], Section = sections[key.Item2], Instructor = faculty[NameKey(row.Instructor)] };
                offerings.Add(key, offering);
                db.CourseOfferings.Add(offering);
            }
            else if (offering.InstructorId != faculty[NameKey(row.Instructor)].Id)
            {
                db.ChangeTracker.Clear();
                return ServiceResult<int>.Failure("InstructorConflict", "An existing course offering has a different instructor. Review academic records before importing.");
            }
        }

        foreach (var grouping in reviewed.Selected.GroupBy(row => (row.Date, Course: Key(row.Course), Section: demo ? "" : Key(row.Section))))
        {
            var course = courses[grouping.Key.Course];
            var exam = new ExamSession
            {
                ExamPeriod = period,
                CourseCode = course.Code,
                CourseTitle = course.Title,
                Date = grouping.Key.Date,
                StartTime = data.Start,
                EndTime = data.End,
                Students = demo ? grouping.Sum(row => sections[Key(row.Section)].Students ?? 32) : null
            };
            foreach (var row in grouping)
            {
                exam.Offerings.Add(new ExaminationOffering { CourseOffering = offerings[(Key(row.Course), Key(row.Section))], SourcePage = row.Page, SourceCell = row.Cell });
            }
            db.ExamSessions.Add(exam);
        }
        db.AuditLogs.Add(AuditEntries.Create(actor, AuditAction.TimetableImported, nameof(ExamPeriod), 0,
            $"Imported {reviewed.Selected.Count} timetable entries.", after: new { data.SourceFile, data.Name, Demo = demo, Excluded = data.Entries.Length - reviewed.Selected.Count }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<int>.Success(period.Id);
    }

    private static bool Valid(string? value, int max) => !string.IsNullOrWhiteSpace(value) && value.Length <= max;
    private static string Key(string value) => value.Trim().ToUpperInvariant();
    private static string NameKey(string value) => Key(value).Replace(".", "", StringComparison.Ordinal);
    private static string Fingerprint(TimetableDataset data) => data.SourceSha256.ToUpperInvariant();
    private static int Semester(string value)
    {
        var dash = value.IndexOf('-', StringComparison.Ordinal);
        return dash >= 0 && dash + 1 < value.Length && char.IsAsciiDigit(value[dash + 1]) ? value[dash + 1] - '0' : 0;
    }
    private static string InternalCode(string prefix, string department, string value) =>
        prefix + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Key(department) + ":" + value)))[..12];

    internal static async Task LockImportAsync(AppDbContext db, CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync("DECLARE @result int; EXEC @result = sp_getapplock @Resource = 'Vigil.AcademicImport', @LockMode = 'Exclusive', @LockOwner = 'Transaction'; IF @result < 0 THROW 50001, 'Import lock unavailable', 1;", ct);
        await CampusService.LockAsync(db, ct);
    }
}
