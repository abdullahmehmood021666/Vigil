using System.ComponentModel.DataAnnotations;
using System.Data;
using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Web.Controllers;

[Route("academic"), Authorize(Policy = "ExamOperations"), AutoValidateAntiforgeryToken]
public sealed class AcademicController(AppDbContext db, ICurrentUser user) : Controller
{
    private static readonly string[] _tabs = ["departments", "semesters", "faculty", "courses", "sections", "offerings"];
    private const int _pageSize = 25;

    [HttpGet("{tab=departments}")]
    public async Task<IActionResult> IndexAsync(string tab, string? q, int? department, int page = 1, int? edit = null, string? term = null, CancellationToken ct = default)
    {
        if (!_tabs.Contains(tab))
        {
            return NotFound();
        }

        q = q?.Trim() ?? "";
        var rows = Rows(tab);
        term = term is "spring" or "summer" ? term : "fall";
        if (tab == "semesters")
        {
            var names = SemesterNames(term);
            rows = rows.Where(x => names.Contains(x.Name));
        }
        var selected = edit.HasValue ? await rows.SingleOrDefaultAsync(item => item.Id == edit, ct) : null;
        if (edit.HasValue && selected is null)
        {
            return NotFound();
        }

        if (q.Length > 0)
        {
            rows = tab switch
            {
                "semesters" => rows.Where(item => item.Name.Contains(q)),
                "departments" => rows.Where(item => item.Name.Contains(q) || item.Code.Contains(q)),
                "offerings" => rows.Where(item => item.Name.Contains(q) || item.Code.Contains(q) || item.Detail.Contains(q) ||
                    item.SectionCode.Contains(q) || item.Instructor.Contains(q)),
                _ => rows.Where(item => item.Name.Contains(q) || item.Code.Contains(q) || item.Detail.Contains(q))
            };
        }
        if (department.HasValue && tab is not ("departments" or "semesters"))
        {
            rows = rows.Where(item => item.DepartmentId == department);
        }
        var count = await rows.CountAsync(ct);
        var pages = Math.Max(1, (count + _pageSize - 1) / _pageSize);
        page = Math.Clamp(page, 1, pages);
        ViewData["Tabs"] = _tabs;
        ViewData["Term"] = term;
        ViewData["Count"] = count;
        ViewData["Tab"] = tab;
        ViewData["Query"] = q;
        ViewData["Department"] = department;
        ViewData["Page"] = page;
        ViewData["Pages"] = pages;
        ViewData["Selected"] = selected;
        ViewData["Departments"] = await db.Departments.AsNoTracking().OrderBy(item => item.Name).ToListAsync(ct);
        if (user.IsSuperAdministrator && tab == "sections")
        {
            ViewData["Choices"] = await Rows("semesters").OrderBy(item => item.Name).ToListAsync(ct);
        }
        if (user.IsSuperAdministrator && tab == "offerings")
        {
            ViewData["Choices"] = await Rows("courses").OrderBy(item => item.Name).ToListAsync(ct);
            ViewData["Sections"] = await Rows("sections").OrderBy(item => item.Code).ToListAsync(ct);
            ViewData["Faculty"] = await Rows("faculty").Where(item => item.Active).OrderBy(item => item.Name).ToListAsync(ct);
        }
        var pageRows = await rows.OrderBy(item => item.Name).ThenBy(item => item.Id)
            .Skip((page - 1) * _pageSize).Take(_pageSize).ToListAsync(ct);
        if (tab is "sections" or "offerings")
        {
            var ids = tab == "sections" ? pageRows.Select(x => x.Id).ToArray() : pageRows.Select(x => x.SectionId ?? 0).ToArray();
            ViewData["SectionLabels"] = await db.ClassSections.Where(x => ids.Contains(x.Id)).Select(x => new
            {
                x.Id,
                Label = x.Code.EndsWith("A") && db.ClassSections.Count(other =>
                    other.DepartmentId == x.DepartmentId && other.SemesterId == x.SemesterId) == 1
                        ? x.Code.Substring(0, x.Code.Length - 1) : x.Code
            }).ToDictionaryAsync(x => x.Id, x => x.Label, ct);
        }
        return View("Index", pageRows);
    }

    [HttpPost("{tab}"), Authorize(Policy = "SystemAdministration")]
    public async Task<IActionResult> SaveAsync(string tab, CatalogInput input, string? q, int? department, int page, string? term, CancellationToken ct)
    {
        if (!_tabs.Contains(tab))
        {
            return NotFound();
        }
        var destination = "/academic/" + tab + QueryString.Create("q", q ?? "")
            .Add("department", department?.ToString() ?? "").Add("page", Math.Max(1, page).ToString()).Add("term", term ?? "");
        var origin = input.Id is int id ? $"#catalog-{id}" : "#catalog-edit";
        async Task<IActionResult> InvalidAsync(string error)
        {
            ViewData["CatalogError"] = error;
            ViewData["CatalogInput"] = input;
            return await IndexAsync(tab, q, department, page, input.Id, term, ct);
        }
        if (!ModelState.IsValid)
        {
            return await InvalidAsync(string.Join(" ", ModelState.Values.SelectMany(item => item.Errors).Select(item => item.ErrorMessage)));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await CampusService.LockAsync(db, ct);
        var error = await ApplyAsync(tab, input, ct);
        if (error is not null)
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return await InvalidAsync(error);
        }
        try
        {
            await db.SaveChangesAsync(ct);
            db.AuditLogs.Add(new AuditLog
            {
                Action = AuditAction.AcademicChanged,
                UserId = user.Id,
                UserName = user.Name,
                Timestamp = DateTime.UtcNow,
                EntityType = tab,
                EntityId = input.Id ?? 0,
                Summary = $"{(input.Id.HasValue ? "Updated" : "Created")} {tab} record: {input.Name ?? input.Code ?? "course offering"}."
            });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return await InvalidAsync("The record conflicts with an existing code, name, link, or concurrent change.");
        }
        TempData["StatusMessage"] = "Academic record saved.";
        return LocalRedirect(destination + origin);
    }

    [HttpPost("semesters/ensure"), Authorize(Policy = "SystemAdministration")]
    public async Task<IActionResult> EnsureSemestersAsync(string? term, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CampusService.LockAsync(db, ct);
        var existing = (await db.AcademicSemesters.Select(x => x.Name).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = SemesterNames("summer").Where(name => !existing.Contains(name)).ToArray();
        if (missing.Length > 0)
        {
            db.AcademicSemesters.AddRange(missing.Select(name => new AcademicSemester { Name = name }));
            RecordCatalogChange("Added missing semester master rows.", new { Names = missing });
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        TempData["StatusMessage"] = $"{missing.Length} missing semester master rows added.";
        return LocalRedirect("/academic/semesters?term=" + (term is "spring" or "summer" ? term : "fall"));
    }

    [HttpGet("offerings/reset"), Authorize(Policy = "SystemAdministration")]
    public async Task<IActionResult> PreviewOfferingResetAsync(int department, string? scope, CancellationToken ct)
    {
        var query = OfferingScope(department, scope);
        var name = await db.Departments.Where(x => x.Id == department).Select(x => x.Name).SingleOrDefaultAsync(ct);
        if (query is null || name is null)
        {
            return BadRequest("Choose an existing department and term or semester.");
        }

        var total = await query.CountAsync(ct);
        var blocked = await ProtectedOfferings(query).CountAsync(ct);
        return View("OfferingReset", (department, name, scope!, total - blocked, blocked));
    }

    [HttpPost("offerings/reset"), Authorize(Policy = "SystemAdministration")]
    public async Task<IActionResult> ResetOfferingsAsync(int department, string? scope, string? confirmation, int? eligible, CancellationToken ct)
    {
        var query = OfferingScope(department, scope);
        if (!ModelState.IsValid || query is null || confirmation != "RESET" || eligible is null or <= 0)
        {
            return BadRequest("Preview the scope and enter RESET.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CampusService.LockAsync(db, ct);
        var ids = await query.Select(x => x.Id).Order().ToArrayAsync(ct);
        if (ids.Length != eligible || await ProtectedOfferings(query).AnyAsync(ct))
        {
            TempData["ErrorMessage"] = "The scope changed or contains scheduled offerings. No relationships were removed.";
            return LocalRedirect("/academic/offerings");
        }
        await query.ExecuteDeleteAsync(ct);
        RecordCatalogChange("Reset unlinked course offerings in the selected department and semester group.", new { department, scope, Count = ids.Length, ids });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        TempData["StatusMessage"] = $"Removed {ids.Length} unlinked offerings.";
        return LocalRedirect("/academic/offerings");
    }

    private IQueryable<CourseOffering>? OfferingScope(int department, string? scope)
    {
        var names = scope switch
        {
            "fall" or "spring" or "summer" => SemesterNames(scope),
            _ when int.TryParse(scope, out var ordinal) && ordinal is >= 1 and <= 8 => [$"Semester {ordinal}"],
            _ => null
        };
        return names is null ? null : db.CourseOfferings.Where(x => x.Section.DepartmentId == department &&
            x.Course.DepartmentId == department && names.Contains(x.Section.Semester.Name));
    }

    private IQueryable<CourseOffering> ProtectedOfferings(IQueryable<CourseOffering> query) =>
        query.Where(x => db.ExaminationOfferings.Any(link => link.CourseOfferingId == x.Id));

    private static string[] SemesterNames(string term) => Enumerable.Range(1, 8)
        .Where(x => term == "summer" || x % 2 == (term == "spring" ? 0 : 1)).Select(x => $"Semester {x}").ToArray();

    private void RecordCatalogChange(string summary, object values) =>
        db.AuditLogs.Add(new AuditLog
        {
            Action = AuditAction.AcademicChanged,
            UserId = user.Id,
            UserName = user.Name,
            Timestamp = DateTime.UtcNow,
            EntityType = "Academic Catalog",
            Summary = summary,
            NewValue = System.Text.Json.JsonSerializer.Serialize(values)
        });

    private IQueryable<AcademicRow> Rows(string tab) => tab switch
    {
        "departments" => db.Departments.AsNoTracking().Select(item => new AcademicRow { Id = item.Id, Code = item.Code, Name = item.Name }),
        "semesters" => db.AcademicSemesters.AsNoTracking().Select(item => new AcademicRow { Id = item.Id, Name = item.Name }),
        "faculty" => db.Staff.AsNoTracking().Select(item => new AcademicRow
        {
            Id = item.Id,
            Code = item.EmployeeNumber,
            Name = item.FullName,
            DepartmentId = item.DepartmentId,
            Detail = item.Department == null ? "" : item.Department.Name,
            Notes = item.AcademicSourceNote,
            Designation = item.Designation,
            Email = item.Email,
            Active = item.IsActive,
            Eligible = item.InvigilationEligible,
            Total = item.MaxTotalDuties,
            Daily = item.MaxDutiesPerDay,
            Linked = item.UserId != null
        }),
        "courses" => db.AcademicCourses.AsNoTracking().Select(item => new AcademicRow
        {
            Id = item.Id,
            Code = item.Code,
            Name = item.Title,
            DepartmentId = item.DepartmentId,
            Detail = item.Department.Name
        }),
        "sections" => db.ClassSections.AsNoTracking().Select(item => new AcademicRow
        {
            Id = item.Id,
            Code = item.Code,
            Name = item.Code,
            DepartmentId = item.DepartmentId,
            Detail = item.Department.Name,
            SemesterName = item.Semester.Name,
            ReferenceId = item.SemesterId,
            Students = item.Students
        }),
        _ => db.CourseOfferings.AsNoTracking().Select(item => new AcademicRow
        {
            Id = item.Id,
            Code = item.Course.Code,
            Name = item.Course.Title,
            DepartmentId = item.Section.DepartmentId,
            Detail = item.Section.Department.Name,
            SectionCode = item.Section.Code,
            Instructor = item.Instructor.FullName,
            ReferenceId = item.CourseId,
            SectionId = item.SectionId,
            InstructorId = item.InstructorId
        })
    };

    private async Task<string?> ApplyAsync(string tab, CatalogInput input, CancellationToken ct)
    {
        var code = input.Code?.Trim().ToUpperInvariant();
        var name = input.Name?.Trim();
        if (tab is "departments" or "courses" or "faculty" or "semesters" && string.IsNullOrWhiteSpace(name))
        {
            return "Enter a name or title.";
        }
        if (tab is "departments" or "courses" or "faculty" or "sections" && string.IsNullOrWhiteSpace(code))
        {
            return "Enter a code.";
        }
        if (tab is "courses" or "sections" || tab == "faculty" && input.DepartmentId.HasValue)
        {
            if (!await db.Departments.AnyAsync(item => item.Id == input.DepartmentId, ct))
            {
                return "Choose an existing department.";
            }
        }
        if ((tab is "departments" or "courses" && code?.Length > 20) || (tab == "departments" && name?.Length > 100))
        {
            return "Check the maximum code and name lengths.";
        }
        switch (tab)
        {
            case "departments":
                return await SaveRowAsync(db.Departments, input.Id, item => { item.Code = code!; item.Name = name!; }, ct);
            case "semesters":
                if (name!.Length > 60) { return "Enter a semester name up to 60 characters."; }
                return await SaveRowAsync(db.AcademicSemesters, input.Id, item => item.Name = name, ct);
            case "courses":
                return await SaveRowAsync(db.AcademicCourses, input.Id, item =>
                {
                    item.Title = name!;
                    item.Code = code!;
                    item.DepartmentId = input.DepartmentId!.Value;
                }, ct);
            case "sections":
                if (!await db.AcademicSemesters.AnyAsync(item => item.Id == input.ReferenceId, ct))
                {
                    return "Choose an existing semester.";
                }
                return await SaveRowAsync(db.ClassSections, input.Id, item =>
                {
                    item.Code = code!;
                    item.DepartmentId = input.DepartmentId!.Value;
                    item.SemesterId = input.ReferenceId!.Value;
                    item.Students = input.Students;
                }, ct);
            case "faculty":
                if (code!.Length > 20 || name!.Length > 100 || input.Daily > input.Total)
                {
                    return "Use an employee code up to 20 characters, a name up to 100 characters, and daily limits within total limits.";
                }
                var email = string.IsNullOrWhiteSpace(input.Email) ? null : input.Email.Trim();
                if (await db.Staff.AnyAsync(x => x.Id != input.Id && x.EmployeeNumber == code, ct))
                {
                    return "That employee number is already in use.";
                }
                if (email is not null && await db.Staff.AnyAsync(x => x.Id != input.Id && x.Email == email, ct))
                {
                    return "That email address is already in use.";
                }
                if (input.Id is int facultyId && await db.Staff.AnyAsync(item => item.Id == facultyId && item.UserId != null && item.Email != email, ct))
                {
                    return "A linked login must retain its account email.";
                }
                return await SaveRowAsync(db.Staff, input.Id, item =>
                {
                    item.EmployeeNumber = code;
                    item.FullName = name;
                    item.DepartmentId = input.DepartmentId;
                    item.Designation = input.Designation?.Trim();
                    item.Email = email;
                    if (input.Id is null)
                    {
                        item.MaxTotalDuties = 6;
                        item.CreatedAt = DateTime.UtcNow;
                    }
                }, ct);
            default:
                var course = await db.AcademicCourses.FindAsync([input.ReferenceId ?? 0], ct);
                var section = await db.ClassSections.FindAsync([input.SectionId ?? 0], ct);
                if (course is null || section is null || course.DepartmentId != section.DepartmentId ||
                    !await db.Staff.AnyAsync(item => item.Id == input.InstructorId && item.IsActive, ct))
                {
                    return "Choose a course and section in the same department and an active instructor.";
                }
                if (input.Id.HasValue && await db.ExaminationOfferings.AnyAsync(item => item.CourseOfferingId == input.Id, ct))
                {
                    return "This offering already belongs to an examination. Its source link is retained.";
                }
                var existing = await db.CourseOfferings.Where(x => x.Id != input.Id && x.CourseId == course.Id && x.SectionId == section.Id)
                    .Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
                if (existing is int offeringId)
                {
                    ViewData["DuplicateOfferingId"] = offeringId;
                    return "This course and section already have an offering.";
                }
                return await SaveRowAsync(db.CourseOfferings, input.Id, item =>
                {
                    item.CourseId = course.Id;
                    item.SectionId = section.Id;
                    item.InstructorId = input.InstructorId!.Value;
                }, ct);
        }
    }

    private static async Task<string?> SaveRowAsync<TEntity>(DbSet<TEntity> rows, int? id, Action<TEntity> update, CancellationToken ct)
        where TEntity : class, new()
    {
        var item = id.HasValue ? await rows.FindAsync([id.Value], ct) : new TEntity();
        if (item is null)
        {
            return "This record no longer exists.";
        }
        update(item);
        if (!id.HasValue) { rows.Add(item); }
        return null;
    }

    public sealed class AcademicRow
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";
        public string Code { get; init; } = "";
        public string Detail { get; init; } = "";
        public string SemesterName { get; init; } = "";
        public string SectionCode { get; init; } = "";
        public string Instructor { get; init; } = "";
        public string? Notes { get; init; }
        public string? Designation { get; init; }
        public string? Email { get; init; }
        public int? DepartmentId { get; init; }
        public int? ReferenceId { get; init; }
        public int? SectionId { get; init; }
        public int? InstructorId { get; init; }
        public int? Students { get; init; }
        public int Total { get; init; }
        public int? Daily { get; init; }
        public bool Active { get; init; }
        public bool Eligible { get; init; }
        public bool Linked { get; init; }
    }

    public sealed class CatalogInput
    {
        public int? Id { get; set; }
        [StringLength(120)] public string? Name { get; set; }
        [StringLength(30)] public string? Code { get; set; }
        [StringLength(60)] public string? Designation { get; set; }
        [StringLength(256), EmailAddress] public string? Email { get; set; }
        public int? DepartmentId { get; set; }
        public int? ReferenceId { get; set; }
        public int? SectionId { get; set; }
        public int? InstructorId { get; set; }
        [Range(1, 100000)] public int? Students { get; set; }
        [Range(0, 1000)] public int Total { get; set; }
        [Range(1, 100)] public int? Daily { get; set; }
        public bool Active { get; set; }
        public bool Eligible { get; set; }
    }
}
