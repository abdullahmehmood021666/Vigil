# Vigil — Exam Invigilation Duty Management System

![Official Vigil symbol](src/ExamDuty.Web/wwwroot/img/vigil-app.png)

Vigil brings examinations, room assignments and invigilation duties into one workspace. It helps exam offices replace spreadsheet-based coordination with validated scheduling, reviewable assignments and a published record staff can rely on.

Academic project for SEN-311 Software Construction, Bahria University Karachi Campus, Fall 2026.

## Features

- Manage academic records, exam periods, timetable imports, room reservations and examination schedules.
- Allocate examination seating based on capacity, room restrictions and overlapping reservations.
- Generate a deterministic greedy invigilation roster. The allocator prioritizes difficult-to-staff sessions and balances workload while enforcing availability, overlap and duty limits.
- Review vacancies and replace invigilators in a mutable draft. Publishing creates an immutable snapshot, and SignalR notifies affected staff of revisions.
- Use Daylight or Midnight across the three workspaces.

| Role | Access |
| --- | --- |
| Super Administrator | Exam operations, system accounts, academic administration and system-wide audit |
| Exam Coordinator | Periods, schedules, room allocation, invigilation duties, publication and operations history |
| Staff | Personal published duties, revision notices, profile, print and CSV |

## Prerequisites

- .NET 9 SDK matching [global.json](global.json).
- SQL Server for local use and integration tests, or Docker Desktop with Linux containers for Compose.
- A local SQL account with permission to create disposable databases when running the integration tests.

## Run on Windows

Double-click [Start-Vigil.bat](Start-Vigil.bat). It checks for the .NET 9 SDK and local SQL Server, builds the web app, then starts it and waits for its health check before opening the [Vigil sign-in page](http://localhost:5135/account/login). Keep its console open while using local mode. Startup errors stay in that window.

Set `ConnectionStrings__Default` to use an explicit SQL database. For a new local installation with Windows authentication, use a dedicated database name and your own SQL Server instance.

```powershell
$env:ConnectionStrings__Default = 'Server=localhost;Database=VigilDemo;Trusted_Connection=True;TrustServerCertificate=True'
.\Start-Vigil.bat
```

An ordinary installation starts without sample records. It runs migrations and initializes Identity roles. On a new local database, create the first administrator using the password command below. To run the development configuration directly with its original database, use `dotnet run --project src/ExamDuty.Web --launch-profile http`.

### Set your local Super Administrator password

Start Vigil once so the database is initialized, then open PowerShell in the project directory and run `.\Start-Vigil.bat -AdminPassword`. Enter your administrator email and a new private password when prompted. The console hides the password and asks you to confirm it. The command displays the destination database and works with a local SQL Server connection using Windows authentication. When the database has no administrator, use a fresh address such as `admin@vigil.local`. When the account already exists, use its current address. Use `.\Start-Vigil.bat -Original -AdminPassword` to select the original database. Each database maintains its own credentials after import.

### Provision the first Super Administrator on another host

On the host, set `AdminBootstrap:Email` to a fresh account address and `AdminBootstrap:Password` to a private 12–128 character password meeting the Identity rules. Run this from the project folder in PowerShell to save the password without typing it into shell history:

```powershell
$adminEmail = Read-Host 'New administrator email'
$adminPassword = Read-Host 'New administrator password' -AsSecureString
try {
    @{
        'AdminBootstrap:Email' = $adminEmail
        'AdminBootstrap:Password' = [System.Net.NetworkCredential]::new('', $adminPassword).Password
    } | ConvertTo-Json -Compress | dotnet user-secrets set --project src/ExamDuty.Web
} finally {
    $adminPassword.Dispose()
}
```

Close the local launcher window and start it again to provision the account. After signing in, remove the two bootstrap settings with `dotnet user-secrets remove <key> --project src/ExamDuty.Web`, once for each key. Bootstrap creates at most one administrator and leaves existing accounts and passwords intact. In Docker, use `VIGIL_ADMIN_EMAIL`, `VIGIL_ADMIN_PASSWORD`, and optionally `VIGIL_ADMIN_NAME` in the ignored local `.env`. Remove those values and recreate the web container after the first successful sign-in.

## Demonstration data

On a fresh database, sign in as Super Administrator and open **Timetable import**. Upload the [fictional portfolio timetable](docs/demo/timetable.json) or download the in-app sample. Inspect the preview before confirming. Use **Exam periods** to activate the imported period, or create an empty period for manual scheduling. Use **Rooms and reservations** to set up a building and a room or preview the fictional room JSON sample. Create fictional staff and add exam seating before generating and publishing duties. The integration tests also include synthetic schedules, rooms and staff for automated verification.

The institutional evaluation inputs, login sheets and database backups are private. Keep them separate from a demonstration installation.

## Run with Docker Desktop

Run `Start-Vigil.bat -Docker` from a terminal. It locates the Docker CLI, opens Docker Desktop if needed and waits for Compose and the health check. The first run downloads the SQL Server and .NET images. It creates an ignored `.env` with a private SQL Server password when the file is absent. Compose uses an independent database. Provision its first administrator as described above. Private evaluation files and credentials stay outside the container.

To run Compose directly, copy `.env.example` to `.env` and set a private SQL Server password before running `docker compose up --build`. Use [Vigil in Docker](http://localhost:8080/account/login). SQL data is stored in the persistent `sqlserver_data` volume. Run `docker compose down` to stop the containers.

Use the optional `VIGIL_HTTP_PORT` setting with direct Compose commands if port 8080 is in use. The Windows Docker shortcut uses port 8080.

## Build and verify

```powershell
dotnet restore ExamDuty.sln
dotnet build ExamDuty.sln -c Release --no-restore
dotnet test ExamDuty.sln -c Release --no-build --collect "XPlat Code Coverage"
dotnet format ExamDuty.sln --verify-no-changes --no-restore
```

SQL tests create and remove disposable `VigilTests_*` databases. Set `ConnectionStrings__TestDb` for a SQL Server instance where the test account can create databases. With no override, tests use the local default instance and Windows authentication.

The institutional-input tests are optional. They report a skip when their private dataset is unavailable. The remaining tests use synthetic inputs. The [CI workflow](.github/workflows/ci.yml) defines restore, build, formatting, tests and the application image build.

## Configuration

| Setting | Purpose |
|---|---|
| `ConnectionStrings__Default` | Application SQL Server connection |
| `VIGIL_FALL_JSON` | Optional private evaluation input path for tests. Defaults to the supplied file in Downloads. |
| `AdminBootstrap__Email`, `AdminBootstrap__Password` | Optional one-time provisioning of the initial Super Administrator |
| `AdminBootstrap__DisplayName` | Optional initial display name |
| `ConnectionStrings__TestDb` | Base server and credentials for disposable SQL test databases |
| `Vigil__Https` | Enables HTTPS redirection and HSTS in production when HTTPS is configured |

`/health` returns application readiness. Windows and Compose demo URLs bind to loopback. The example SQL password is a placeholder.

## Architecture and repository structure

Vigil uses C# and ASP.NET Core MVC with Razor views, EF Core and SQL Server, ASP.NET Core Identity and SignalR.

| Directory | Responsibility |
| --- | --- |
| `src/ExamDuty.Core` | Domain types, service contracts, scheduling rules and allocation algorithm |
| `src/ExamDuty.Infrastructure` | EF Core mappings and migrations, Identity persistence and service implementations |
| `src/ExamDuty.Web` | MVC controllers, Razor views, static assets and the authenticated SignalR hub |
| `tests/ExamDuty.Tests` | Rule, SQL integration, authorization, publication and WebSocket tests |
| `scripts`, `docs`, `.github/workflows` | Startup and deployment tools, project records and CI configuration |

## Known limitations

- The greedy allocator can leave a vacancy even when a different assignment order could fill it.
- Independent role sessions require separate browser profiles or cookie stores.
- SignalR is configured for a single web instance. A multi-instance deployment requires shared coordination.

See [requirements](docs/SRS.md), [architecture diagrams](docs/diagrams/README.md), [development log](docs/DEVLOG.md) and [credits](docs/design/fonts.md).



## Portfolio Screenshots

### Welcome Page
![Vigil Welcome](docs/screenshots/Welcome.png)

### Role Selection
![Role Selection](docs/screenshots/Login.png)

### Super Administrator Login
![Super Administrator Login](docs/screenshots/SAdminLogin.png)

### System Control Dashboard
![System Control](docs/screenshots/SystemControl.png)

### Campus Room Availability
![Room Availability](docs/screenshots/rooms.png)

### Academic Course Offerings
![Course Offerings](docs/screenshots/offering.png)

### Staff Management
![Staff Directory](docs/screenshots/staff.png)

### Invigilation Duty Roster
![Duty Roster](docs/screenshots/duty.png)


