using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExamDuty.Core.Common;
using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Identity;
using ExamDuty.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Persistence.Seeding;

/// <summary>Explicit operation for an isolated local database. Never called during web startup.</summary>
public sealed class FallEvaluation(AppDbContext db, UserManager<ApplicationUser> users)
{
    public async Task<ServiceResult<int>> LoadAsync(byte[] input, string loginSheet, CancellationToken ct)
    {
        var data = FallDataset.Read(input);
        // A concurrent loader waits for generation of all 78 Identity credentials.
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(3));
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        await TimetableService.LockImportAsync(db, ct);
        if (await db.TimetableImports.AnyAsync(x => x.Fingerprint == FallDataset.Digest, ct))
        {
            return ServiceResult<int>.Success(0);
        }
        if (await db.ExamPeriods.AnyAsync(ct) || await db.TimetableImports.AnyAsync(ct) || await db.Buildings.AnyAsync(ct) ||
            await db.Rooms.AnyAsync(ct) || await db.Staff.AnyAsync(ct) || await db.Departments.AnyAsync(ct) ||
            await db.AcademicSemesters.AnyAsync(ct) || await db.RosterVersions.AnyAsync(ct))
        {
            return ServiceResult<int>.Failure("Occupied", "Existing data detected. Preserve this database and use a clean evaluation database.");
        }
        if (!await db.Users.AnyAsync(ct) && db.Database.GetDbConnection().Database == "VigilFall2026")
        {
            if (!await db.Roles.AnyAsync(ct))
            {
                foreach (var name in new[] { RoleNames.SuperAdministrator, RoleNames.Coordinator, RoleNames.Staff })
                {
                    db.Roles.Add(new IdentityRole(name) { NormalizedName = name.ToUpperInvariant() });
                }
                await db.SaveChangesAsync(ct);
            }
            await CopyOwnerAsync(ct);
        }
        var owners = await users.GetUsersInRoleAsync(RoleNames.SuperAdministrator);
        if (owners.Count != 1 || await db.Users.CountAsync(ct) != 1 || await users.IsLockedOutAsync(owners[0]) ||
            !await users.HasPasswordAsync(owners[0]))
        {
            return ServiceResult<int>.Failure("Owner", "A single active, existing Super Administrator is required.");
        }
        var sheet = new StringBuilder("Role,Block,Employee,Name,Local alias,Temporary password\r\n");
        var passwords = new HashSet<string>();
        async Task<string> CreateAsync(string email, string name, string role, string block, string employee = "")
        {
            var user = new ApplicationUser
            {
                Email = email,
                UserName = email,
                FullName = name,
                EmailConfirmed = true,
                RequiresPasswordChange = true
            };
            string password;
            do
            {
                password = "V!a9" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            } while (!passwords.Add(password));
            if (!(await users.CreateAsync(user, password)).Succeeded || !(await users.AddToRoleAsync(user, role)).Succeeded)
            {
                throw new InvalidOperationException($"Identity rejected {role} {employee} in block {block}.");
            }
            sheet.AppendLine($"{role},{block},{employee},\"{name}\",{email},{password}");
            return user.Id;
        }

        foreach (var person in data.Coordinators)
        {
            await CreateAsync(person.Email, person.Name, RoleNames.Coordinator, person.PrimaryBlock);
        }
        var degrees = data.Departments.ToDictionary(x => x.Code);
        var departments = data.Departments.ToDictionary(x => x.Code, x => new Department { Code = x.Code, Name = x.Name });
        var staff = new Dictionary<string, Staff>();
        foreach (var person in data.Staff)
        {
            ct.ThrowIfCancellationRequested();
            var userId = await CreateAsync(person.Email, person.FullName, RoleNames.Staff,
                degrees[person.Department].Building, person.EmployeeNumber);
            staff.Add(person.EmployeeNumber, new Staff
            {
                UserId = userId,
                FullName = person.FullName,
                Email = person.Email,
                EmployeeNumber = person.EmployeeNumber,
                Department = departments[person.Department],
                Designation = person.Designation,
                AcademicSourceNote = person.Source,
                MaxTotalDuties = person.MaxTotalDuties,
                MaxDutiesPerDay = person.MaxDutiesPerDay,
                IsActive = person.IsActive,
                InvigilationEligible = person.InvigilationEligible,
                CreatedAt = DateTime.UtcNow
            });
        }
        db.Staff.AddRange(staff.Values);
        foreach (var item in data.Unavailable)
        {
            db.UnavailablePeriods.Add(new UnavailablePeriod
            {
                Staff = staff[item.EmployeeNumber],
                Date = item.Date,
                StartTime = item.Start,
                EndTime = item.End,
                Reason = item.Reason
            });
        }
        var rooms = AddCampus(data, departments);
        var period = AddSchedule(data, departments, staff, rooms);
        await db.SaveChangesAsync(ct);
        var counts = await VerifyAsync(ct);
        db.AuditLogs.Add(new AuditLog
        {
            Timestamp = DateTime.UtcNow,
            UserId = owners[0].Id,
            UserName = "Local evaluation import",
            EntityType = nameof(ExamPeriod),
            EntityId = period.Id,
            Action = AuditAction.TimetableImported,
            Summary = $"Loaded {FallDataset.Key}. Moved 12 sittings to 27 Dec and resolved the two BSE-7C source cells.",
            NewValue = JsonSerializer.Serialize(new
            {
                FallDataset.Key,
                FallDataset.Digest,
                counts,
                Adjustments = data.Scheduled.Where(x => x.Resolution != null).Select(x => new { x.Id, x.Source, x.Date, x.Resolution })
            })
        });
        await db.SaveChangesAsync(ct);
        var created = false;
        try
        {
            await using (var file = new FileStream(loginSheet, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                await file.WriteAsync(Encoding.UTF8.GetBytes(sheet.ToString()), ct);
                file.Flush(true);
            }
            await transaction.CommitAsync(ct);
        }
        catch
        {
            if (created)
            {
                File.Delete(loginSheet);
            }
            throw;
        }
        return ServiceResult<int>.Success(data.Scheduled.Length);
    }

    // Transfer Identity and its history inside SQL Server. No credentials enter the export or console.
    private Task CopyOwnerAsync(CancellationToken ct) => db.Database.ExecuteSqlRawAsync("""
        IF DB_NAME() <> 'VigilFall2026' OR EXISTS (SELECT 1 FROM dbo.AspNetUsers)
            THROW 50001, 'Owner transfer requires an empty evaluation database.', 1;
        DECLARE @owner nvarchar(450) = (
            SELECT ur.UserId FROM Vigil.dbo.AspNetUserRoles ur
            JOIN Vigil.dbo.AspNetRoles r ON r.Id=ur.RoleId WHERE r.Name='SuperAdministrator');
        IF @owner IS NULL OR EXISTS (SELECT 1 FROM Vigil.dbo.AspNetUserRoles WHERE UserId=@owner GROUP BY UserId HAVING COUNT(*)<>1)
            THROW 50001, 'Review owner roles before copying.', 1;
        INSERT dbo.AspNetUsers (Id,UserName,NormalizedUserName,Email,NormalizedEmail,EmailConfirmed,PasswordHash,
            SecurityStamp,ConcurrencyStamp,PhoneNumber,PhoneNumberConfirmed,TwoFactorEnabled,LockoutEnd,LockoutEnabled,
            AccessFailedCount,FullName,RequiresPasswordChange)
        SELECT Id,UserName,NormalizedUserName,Email,NormalizedEmail,EmailConfirmed,PasswordHash,
            SecurityStamp,ConcurrencyStamp,PhoneNumber,PhoneNumberConfirmed,TwoFactorEnabled,LockoutEnd,LockoutEnabled,
            AccessFailedCount,FullName,RequiresPasswordChange FROM Vigil.dbo.AspNetUsers WHERE Id=@owner;
        INSERT dbo.AspNetUserRoles (UserId,RoleId) SELECT @owner,Id FROM dbo.AspNetRoles WHERE Name='SuperAdministrator';
        INSERT dbo.AspNetUserClaims (UserId,ClaimType,ClaimValue)
            SELECT UserId,ClaimType,ClaimValue FROM Vigil.dbo.AspNetUserClaims WHERE UserId=@owner;
        INSERT dbo.AspNetUserLogins (LoginProvider,ProviderKey,ProviderDisplayName,UserId)
            SELECT LoginProvider,ProviderKey,ProviderDisplayName,UserId FROM Vigil.dbo.AspNetUserLogins WHERE UserId=@owner;
        INSERT dbo.AspNetUserTokens (UserId,LoginProvider,Name,Value)
            SELECT UserId,LoginProvider,Name,Value FROM Vigil.dbo.AspNetUserTokens WHERE UserId=@owner;
        INSERT dbo.AuditLogs (Timestamp,UserId,UserName,Action,EntityType,EntityId,Summary,OldValue,NewValue)
            SELECT Timestamp,UserId,UserName,Action,EntityType,EntityId,Summary,OldValue,NewValue
            FROM Vigil.dbo.AuditLogs WHERE UserId=@owner;
        """, ct);

    private Dictionary<string, Room> AddCampus(FallDataset data, Dictionary<string, Department> departments)
    {
        var buildings = data.Buildings.ToDictionary(x => x.Code, x => new Building
        {
            Code = x.Code,
            Name = x.Name,
            FirstRoomNumber = x.FirstRoomNumber,
            LastRoomNumber = x.LastRoomNumber
        });
        var rooms = data.Rooms.ToDictionary(x => x.Code, x => new Room
        {
            Name = x.Code,
            Building = buildings[x.Building],
            Location = buildings[x.Building].Name,
            Floor = x.Floor,
            NormalCapacity = x.NormalCapacity,
            ExamCapacity = x.ExamCapacity,
            RoomType = x.RoomType,
            IsActive = x.IsActive,
            IsShared = x.IsShared,
            IsSynthetic = x.IsSynthetic
        });
        db.Rooms.AddRange(rooms.Values);
        foreach (var x in data.Reservations)
        {
            db.RoomReservations.Add(new RoomReservation
            {
                Room = rooms[x.Room],
                Date = x.Date,
                StartTime = x.Start,
                EndTime = x.End,
                Department = x.Department is null ? null : departments[x.Department],
                Kind = Enum.Parse<RoomReservationKind>(x.Kind),
                Purpose = x.Purpose,
                IsSynthetic = x.IsSynthetic
            });
        }
        return rooms;
    }

    private ExamPeriod AddSchedule(FallDataset data, Dictionary<string, Department> departments,
        Dictionary<string, Staff> staff, Dictionary<string, Room> rooms)
    {
        var period = new ExamPeriod
        {
            Name = data.Period.Name,
            StartDate = data.Period.StartDate,
            EndDate = data.Period.EndDate,
            IsActive = true,
            ReserveInstructors = true
        };
        db.Rosters.Add(new Roster
        {
            ExamPeriod = period,
            Name = period.Name + " duty roster",
            Status = RosterStatus.Draft,
            CreatedAt = DateTime.UtcNow
        });
        var semesters = data.Sections.Select(x => x.Semester).Distinct().ToDictionary(x => x,
            x => new AcademicSemester { Name = $"Semester {x}" });
        var sections = data.Sections.ToDictionary(x => (x.Department, x.Code), x => new ClassSection
        {
            Department = departments[x.Department],
            Code = x.Code,
            Students = x.Students,
            Semester = semesters[x.Semester]
        });
        var courses = data.Courses.ToDictionary(x => (x.Department, x.Code), x => new AcademicCourse
        {
            Department = departments[x.Department],
            Code = x.Code,
            Title = x.Title
        });
        foreach (var group in data.Scheduled.GroupBy(x => (x.Department, x.ExamKey)))
        {
            var first = group.First();
            var exam = new ExamSession
            {
                ExamPeriod = period,
                CourseCode = first.CourseCode,
                CourseTitle = first.Title,
                Date = first.Date,
                StartTime = first.Start,
                EndTime = first.End,
                Students = group.Sum(x => x.Students)
            };
            foreach (var row in group.OrderBy(x => x.RoomOrder))
            {
                exam.Offerings.Add(new ExaminationOffering
                {
                    SourcePage = row.Source?.Page,
                    SourceCell = row.Source?.Cell,
                    CourseOffering = new CourseOffering
                    {
                        Section = sections[(row.Department, row.Section)],
                        Course = courses[(row.Department, row.CourseCode)],
                        Instructor = staff[row.Instructor]
                    }
                });
                exam.RoomSessions.Add(new RoomSession { Room = rooms[row.Room], RequiredInvigilators = row.RequiredInvigilators });
            }
            db.ExamSessions.Add(exam);
        }
        var source = data.SourceMetadata;
        db.TimetableImports.Add(new TimetableImport
        {
            ExamPeriod = period,
            Fingerprint = FallDataset.Digest,
            SourceFile = source.SourceFile,
            SourceSha256 = source.SourceSha256,
            PrintedHeading = source.PrintedHeading,
            FilenameClassification = source.FilenameClassification,
            PrintedClassification = source.PrintedClassification,
            SessionLabel = source.SessionLabel,
            ImportedAt = DateTime.UtcNow
        });
        return period;
    }

    private async Task<object> VerifyAsync(CancellationToken ct)
    {
        var counts = new
        {
            Departments = await db.Departments.CountAsync(ct),
            Semesters = await db.AcademicSemesters.CountAsync(ct),
            Sections = await db.ClassSections.CountAsync(ct),
            Students = await db.ClassSections.SumAsync(x => x.Students, ct),
            Courses = await db.AcademicCourses.CountAsync(ct),
            Offerings = await db.CourseOfferings.CountAsync(ct),
            Links = await db.ExaminationOfferings.CountAsync(ct),
            Exams = await db.ExamSessions.CountAsync(ct),
            Sittings = await db.ExamSessions.SumAsync(x => x.Students, ct),
            Rooms = await db.Rooms.CountAsync(ct),
            Bookings = await db.RoomReservations.CountAsync(ct),
            Sessions = await db.RoomSessions.CountAsync(ct),
            Required = await db.RoomSessions.SumAsync(x => x.RequiredInvigilators, ct),
            Accounts = await db.Users.CountAsync(ct),
            Linked = await db.Staff.CountAsync(x => x.UserId != null, ct)
        };
        if (counts is not
            {
                Departments: 9, Semesters: 4, Sections: 44, Students: 1404, Courses: 187, Offerings: 232,
                Links: 232, Exams: 188, Sittings: 7404, Rooms: 242, Bookings: 31, Sessions: 232, Required: 384, Accounts: 79, Linked: 75
            }
            || await db.Buildings.CountAsync(ct) != 3 || await db.UnavailablePeriods.CountAsync(ct) != 3 ||
            await db.DutyAssignments.AnyAsync(ct) || await db.RosterVersions.AnyAsync(ct) ||
            await db.Rosters.CountAsync(x => x.Status == RosterStatus.Draft && x.CurrentVersion == 0 &&
                x.ExamPeriod.IsActive && x.ExamPeriod.ReserveInstructors, ct) != 1 ||
            (await users.GetUsersInRoleAsync(RoleNames.Coordinator)).Count != 3 ||
            (await users.GetUsersInRoleAsync(RoleNames.Staff)).Count != 75 ||
            await db.Users.CountAsync(x => x.RequiresPasswordChange, ct) < 78)
        {
            throw new InvalidDataException("Evaluation verification failed: " + JsonSerializer.Serialize(counts));
        }
        return counts;
    }
}
