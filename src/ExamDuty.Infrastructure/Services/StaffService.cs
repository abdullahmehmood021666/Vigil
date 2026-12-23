using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Common;
using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Services;

/// <summary>Performs coordinator-only staff management using the application database.</summary>
public sealed class StaffService(AppDbContext db, ICurrentUser currentUser) : IStaffService
{
    private const int _pageSize = 20;

    public async Task<PagedResult<StaffListItem>> ListAsync(
        string? search,
        int page,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return new PagedResult<StaffListItem>([], 1, _pageSize, 0);
        }

        page = Math.Max(1, page);
        var query = db.Staff.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(staff =>
                staff.FullName.Contains(term) ||
                staff.EmployeeNumber.Contains(term) ||
                (staff.Email != null && staff.Email.Contains(term)));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        page = Math.Min(page, Math.Max(1, (totalCount + _pageSize - 1) / _pageSize));
        var items = await query
            .OrderBy(staff => staff.FullName)
            .ThenBy(staff => staff.Id)
            .Skip((page - 1) * _pageSize)
            .Take(_pageSize)
            .Select(staff => new StaffListItem(
                staff.Id,
                staff.FullName,
                staff.EmployeeNumber,
                staff.Email ?? string.Empty,
                staff.Designation,
                staff.MaxTotalDuties,
                staff.MaxDutiesPerDay,
                staff.IsActive,
                staff.UserId != null,
                staff.UnavailablePeriods.Count, staff.DepartmentId, staff.InvigilationEligible))
            .ToListAsync(cancellationToken);

        return new PagedResult<StaffListItem>(items, page, _pageSize, totalCount);
    }

    public async Task<ServiceResult<StaffListItem>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden<StaffListItem>();
        }

        var staff = await db.Staff.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        return staff is null
            ? ServiceResult<StaffListItem>.Failure("NotFound", "The staff member was not found.")
            : ServiceResult<StaffListItem>.Success(Map(staff));
    }

    public async Task<ServiceResult<StaffListItem>> CreateAsync(
        StaffInput input,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden<StaffListItem>();
        }

        var validation = Validate(input);
        if (validation is not null)
        {
            return validation;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        if (input.DepartmentId is > 0 and int department && !await db.Departments.AnyAsync(x => x.Id == department, cancellationToken))
        {
            return ServiceResult<StaffListItem>.Failure("InvalidDepartment", "Choose an existing department.");
        }
        var employeeNumber = input.EmployeeNumber.Trim();
        var email = input.Email.Trim();
        if (await db.Staff.AnyAsync(item => item.EmployeeNumber == employeeNumber, cancellationToken))
        {
            return ServiceResult<StaffListItem>.Failure("DuplicateEmployeeNumber", "That employee number is already in use.");
        }

        if (await db.Staff.AnyAsync(item => item.Email == email, cancellationToken))
        {
            return ServiceResult<StaffListItem>.Failure("DuplicateEmail", "That email address is already in use.");
        }

        var staff = new Staff
        {
            FullName = input.FullName.Trim(),
            EmployeeNumber = employeeNumber,
            Email = email,
            Designation = NormalizeOptional(input.Designation),
            MaxTotalDuties = input.MaxTotalDuties,
            MaxDutiesPerDay = input.MaxDutiesPerDay,
            IsActive = input.IsActive ?? true,
            InvigilationEligible = input.InvigilationEligible ?? true,
            DepartmentId = input.DepartmentId == 0 ? null : input.DepartmentId,
            CreatedAt = DateTime.UtcNow
        };

        db.Staff.Add(staff);
        await db.SaveChangesAsync(cancellationToken);
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.StaffCreated, nameof(Staff), staff.Id, "Added a staff member.", after: Map(staff)));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<StaffListItem>.Success(Map(staff));
    }

    public async Task<ServiceResult<StaffListItem>> UpdateAsync(
        int id,
        StaffInput input,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden<StaffListItem>();
        }

        var validation = Validate(input);
        if (validation is not null)
        {
            return validation;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        var staff = await db.Staff.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (staff is null)
        {
            return ServiceResult<StaffListItem>.Failure("NotFound", "The staff member was not found.");
        }

        if (input.DepartmentId is > 0 and int department && !await db.Departments.AnyAsync(x => x.Id == department, cancellationToken))
        {
            return ServiceResult<StaffListItem>.Failure("InvalidDepartment", "Choose an existing department.");
        }
        var employeeNumber = input.EmployeeNumber.Trim();
        var email = input.Email.Trim();
        if (await db.Staff.AnyAsync(item => item.Id != id && item.EmployeeNumber == employeeNumber, cancellationToken))
        {
            return ServiceResult<StaffListItem>.Failure("DuplicateEmployeeNumber", "That employee number is already in use.");
        }

        if (await db.Staff.AnyAsync(item => item.Id != id && item.Email == email, cancellationToken))
        {
            return ServiceResult<StaffListItem>.Failure("DuplicateEmail", "That email address is already in use.");
        }

        if (staff.UserId is not null && !string.Equals(staff.Email, email, StringComparison.OrdinalIgnoreCase))
        {
            return ServiceResult<StaffListItem>.Failure("LinkedEmail", "Keep the email that belongs to this linked login.");
        }

        var before = Map(staff);
        staff.FullName = input.FullName.Trim();
        staff.EmployeeNumber = employeeNumber;
        staff.Email = email;
        staff.Designation = NormalizeOptional(input.Designation);
        staff.MaxTotalDuties = input.MaxTotalDuties;
        staff.MaxDutiesPerDay = input.MaxDutiesPerDay;
        if (input.DepartmentId.HasValue)
        {
            staff.DepartmentId = input.DepartmentId == 0 ? null : input.DepartmentId;
        }
        staff.InvigilationEligible = input.InvigilationEligible ?? staff.InvigilationEligible;
        staff.IsActive = input.IsActive ?? staff.IsActive;
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.StaffUpdated, nameof(Staff), staff.Id, "Updated staff details or limits.", before, Map(staff)));
        await db.SaveChangesAsync(cancellationToken);
        if (!await AcademicDutyRules.DraftStillValidAsync(db, cancellationToken))
        {
            return ServiceResult<StaffListItem>.Failure("InvalidDuties", "This change conflicts with assigned duties. In an editable draft, resolve or reset affected duties before retrying.");
        }
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<StaffListItem>.Success(Map(staff));
    }

    public async Task<ServiceResult<bool>> DeactivateAsync(int id, CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden<bool>();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        var staff = await db.Staff.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (staff is null)
        {
            return ServiceResult<bool>.Failure("NotFound", "The staff member was not found.");
        }

        if (!staff.IsActive)
        {
            return ServiceResult<bool>.Success(true);
        }
        staff.IsActive = false;
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.StaffDeactivated, nameof(Staff), staff.Id, "Deactivated a staff member.",
            new { IsActive = true }, new { IsActive = false }));
        await db.SaveChangesAsync(cancellationToken);
        if (!await AcademicDutyRules.DraftStillValidAsync(db, cancellationToken))
        {
            return ServiceResult<bool>.Failure("InvalidDuties", "This change conflicts with assigned duties. In an editable draft, resolve or reset affected duties before retrying.");
        }
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<bool>.Success(true);
    }

    public async Task<ServiceResult<IReadOnlyList<UnavailabilityItem>>> ListUnavailabilityAsync(
        int staffId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden<IReadOnlyList<UnavailabilityItem>>();
        }

        if (!await db.Staff.AnyAsync(staff => staff.Id == staffId, cancellationToken))
        {
            return ServiceResult<IReadOnlyList<UnavailabilityItem>>.Failure("NotFound", "The staff member was not found.");
        }

        var items = await db.UnavailablePeriods.AsNoTracking()
            .Where(item => item.StaffId == staffId)
            .OrderBy(item => item.Date).ThenBy(item => item.StartTime)
            .Select(item => new UnavailabilityItem(item.Id, item.Date, item.StartTime, item.EndTime, item.Reason))
            .ToListAsync(cancellationToken);
        return ServiceResult<IReadOnlyList<UnavailabilityItem>>.Success(items);
    }

    public async Task<ServiceResult<UnavailabilityItem>> AddUnavailabilityAsync(
        int staffId,
        UnavailabilityInput input,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden<UnavailabilityItem>();
        }

        if (input.Date.Year < 2000 || input.EndTime <= input.StartTime)
        {
            return ServiceResult<UnavailabilityItem>.Failure("InvalidUnavailabilityTime", "Enter a valid date and an end time later than the start time (PKT).");
        }

        var reason = NormalizeOptional(input.Reason);
        if (reason?.Length > 200)
        {
            return ServiceResult<UnavailabilityItem>.Failure("InvalidUnavailabilityReason", "The reason must be 200 characters or fewer.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        if (!await db.Staff.AnyAsync(staff => staff.Id == staffId, cancellationToken))
        {
            return ServiceResult<UnavailabilityItem>.Failure("NotFound", "The staff member was not found.");
        }

        if (await db.UnavailablePeriods.AnyAsync(item => item.StaffId == staffId && item.Date == input.Date &&
                item.StartTime == input.StartTime && item.EndTime == input.EndTime, cancellationToken))
        {
            return ServiceResult<UnavailabilityItem>.Failure("DuplicateUnavailability", "That unavailable interval is already recorded.");
        }

        var period = new UnavailablePeriod
        {
            StaffId = staffId,
            Date = input.Date,
            StartTime = input.StartTime,
            EndTime = input.EndTime,
            Reason = reason
        };
        db.UnavailablePeriods.Add(period);
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.StaffUpdated, nameof(Staff), staffId, "Added staff unavailability.", after: input));
        await db.SaveChangesAsync(cancellationToken);
        if (!await AcademicDutyRules.DraftStillValidAsync(db, cancellationToken))
        {
            return ServiceResult<UnavailabilityItem>.Failure("InvalidDuties", "This change conflicts with assigned duties. In an editable draft, resolve or reset affected duties before retrying.");
        }
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<UnavailabilityItem>.Success(new UnavailabilityItem(
            period.Id, period.Date, period.StartTime, period.EndTime, period.Reason));
    }

    public async Task<ServiceResult<bool>> RemoveUnavailabilityAsync(
        int staffId,
        int unavailabilityId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden<bool>();
        }

        var period = await db.UnavailablePeriods.SingleOrDefaultAsync(
            item => item.Id == unavailabilityId && item.StaffId == staffId,
            cancellationToken);
        if (period is null)
        {
            return ServiceResult<bool>.Failure("NotFound", "The unavailable period was not found for this staff member.");
        }

        db.UnavailablePeriods.Remove(period);
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.StaffUpdated, nameof(Staff), staffId, "Removed staff unavailability.",
            new { period.Date, period.StartTime, period.EndTime }));
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<bool>.Success(true);
    }

    private static ServiceResult<StaffListItem>? Validate(StaffInput input)
    {
        if (string.IsNullOrWhiteSpace(input.FullName) || input.FullName.Trim().Length > 100)
        {
            return ServiceResult<StaffListItem>.Failure("InvalidName", "Enter a name up to 100 characters long.");
        }

        if (string.IsNullOrWhiteSpace(input.EmployeeNumber) || input.EmployeeNumber.Trim().Length > 20)
        {
            return ServiceResult<StaffListItem>.Failure("InvalidEmployeeNumber", "Enter an employee number up to 20 characters long.");
        }

        if (string.IsNullOrWhiteSpace(input.Email) || input.Email.Trim().Length > 256 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(input.Email.Trim()))
        {
            return ServiceResult<StaffListItem>.Failure("InvalidEmail", "Enter a valid email address up to 256 characters long.");
        }

        if (input.Designation?.Trim().Length > 60)
        {
            return ServiceResult<StaffListItem>.Failure("InvalidDesignation", "Designation must be 60 characters or fewer.");
        }

        if (input.MaxTotalDuties is < 0 or > 50)
        {
            return ServiceResult<StaffListItem>.Failure("InvalidDutyLimit", "Maximum total duties must be between 0 and 50.");
        }

        if (input.MaxDutiesPerDay is < 1 or > 10)
        {
            return ServiceResult<StaffListItem>.Failure("InvalidDailyLimit", "Maximum daily duties must be between 1 and 10.");
        }

        return null;
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static StaffListItem Map(Staff staff) => new(
        staff.Id,
        staff.FullName,
        staff.EmployeeNumber,
        staff.Email ?? string.Empty,
        staff.Designation,
        staff.MaxTotalDuties,
        staff.MaxDutiesPerDay,
        staff.IsActive,
        staff.UserId is not null, DepartmentId: staff.DepartmentId, InvigilationEligible: staff.InvigilationEligible);

    private static ServiceResult<T> Forbidden<T>() =>
        ServiceResult<T>.Failure("Forbidden", "Coordinator access is required for staff management.");
}
