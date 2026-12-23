# Academic and campus architecture

The .NET 9 MVC web app handles authorization and request validation. Core contains the entities, allocation rules, and deterministic invigilation allocator. Infrastructure maps tables to SQL Server and owns import, campus booking, allocation, staff linking, and publication. The existing roster snapshot and SignalR notice workflow consumes the resulting room staffing requirements.

```mermaid
erDiagram
    Department ||--o{ Staff : groups
    Department ||--o{ AcademicCourse : owns
    Department ||--o{ ClassSection : groups
    Department o|--o{ Room : owns
    Department o|--o{ RoomReservation : books
    AcademicSemester ||--o{ ClassSection : contains
    AcademicCourse ||--o{ CourseOffering : offers
    ClassSection ||--o{ CourseOffering : attends
    Staff ||--o{ CourseOffering : teaches
    CourseOffering ||--o{ ExaminationOffering : maps
    ExamPeriod ||--o{ ExamSession : schedules
    ExamPeriod ||--o{ TimetableImport : records
    ExamSession ||--o{ ExaminationOffering : includes
    ExamSession ||--o{ RoomSession : requires
    Building o|--o{ Room : contains
    Room ||--o{ RoomReservation : blocks
    Room ||--o{ RoomSession : hosts
    RoomSession ||--o{ DutyAssignment : needs
    Staff ||--o{ DutyAssignment : fills
    IdentityUser o|--o| Staff : signs_in_as
    ExamPeriod ||--o| Roster : has
    Roster ||--o{ RosterVersion : publishes
    RosterVersion ||--o{ PublishedDuty : snapshots
```

## Data dictionary

| Record | Operational fields and integrity |
|---|---|
| Department | Unique internal code and name. |
| AcademicSemester | Unique name. Source section numbers map to semester labels. |
| AcademicCourse | Department, department-scoped code and title. |
| ClassSection | Department, semester, department-scoped section code, optional positive student count. |
| CourseOffering | Unique course/section pair and instructor. |
| ExaminationOffering | Exam session and course offering composite key, source page and cell. |
| TimetableImport | Source file and hash, distinct printed and filename classifications, session label, timestamp and exam period. |
| Building | Unique block code, display name and inclusive room numbering bounds. |
| Room | Existing room name and location plus optional building, floor, type, owner, normal and exam seating, shared/active and synthetic indicators. |
| RoomReservation | Room, optional department, date, increasing start/end, category, purpose and notes. |
| ExamSession | Existing schedule plus exam student count, required room type and links to academic offerings. |
| ExamPeriod | Existing scheduling interval and active marker plus instructor reservation policy. |
| Staff | Existing availability and workload fields plus eligible flag, optional department and source note, and nullable email. |
| IdentityUser | Existing credentials and roles plus first-login password-change flag. |

The initial migration remains in place. `AcademicCampus` creates nine related tables, adds lookup indexes and constraints, and makes Staff email nullable. Existing staff are eligible and existing accounts keep their password state. Published snapshots store the display values recorded at publication.

## Permissions

| Capability | Super Administrator | Coordinator | Staff |
|---|---|---|---|
| System account status, Coordinator provisioning, role assignment and password reset | Yes | | |
| System audit | Yes | | |
| Academic catalog edits | Yes | | |
| Academic catalog review | Yes | Yes | |
| Staff records, availability, and Staff account creation and linking | Yes | Yes | |
| Rooms, reservations, timetable import, exam scheduling, allocation, replacement, publication and operational audit | Yes | Yes | |
| Own published duties, teaching responsibilities and notices | | | Yes |
| Own profile and password | Yes | Yes | Yes |

Coordinator authority is global. Department ownership governs restricted rooms. Existing administrator accounts are protected from workspace role, activation, and reset operations. The local administrator password console remains available. The application stores audit events append-only, renders individual field values in audit detail, and excludes credential-like keys.

## Allocation

The timetable importer validates source metadata and links sections to faculty, courses and exams in one SQL transaction. The campus allocator first filters rooms by activation, ownership, room type, reservations, and existing overlapping bookings. It chooses the smallest room covering remaining seats, or the largest available room when several are needed. Staff slot counts follow from seated students during automatic seating. Manual room requirements are editable. SQL application locking serializes campus bookings, allocation, and schedule changes that compete for those rooms.

The separate duty allocator assigns eligible, available staff using the existing deterministic workload scoring and maximum limits. When enabled, an instructor's scheduled teaching examinations extend unavailability across the full overlapping window. Replacement, vacancy analysis, and publication use the same availability rules. Publication verifies seating and assignments again and stores immutable snapshots. The algorithm uses a deterministic heuristic.
