using System.Security.AccessControl;
using System.Security.Principal;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Persistence.Seeding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Web.Services;

internal static class LocalEvaluation
{
    internal static async Task<int> RunAsync(WebApplication app, string connection, string mode, string path)
    {
        var target = new SqlConnectionStringBuilder(connection);
        if (!OperatingSystem.IsWindows() || !app.Environment.IsDevelopment() || !target.IntegratedSecurity ||
            target.DataSource != "localhost" || target.InitialCatalog != "VigilFall2026" ||
            mode is not ("check" or "apply"))
        {
            Console.Error.WriteLine("Use the Development evaluation script with Windows authentication on localhost.");
            return 1;
        }
        try
        {
            var input = await File.ReadAllBytesAsync(path);
            var data = FallDataset.Read(input);
            Console.WriteLine($"Development localhost/Vigil -> localhost/VigilFall2026. {FallDataset.Key} SHA256 {FallDataset.Digest}");
            await using var scope = app.Services.CreateAsyncScope();
            var provider = scope.ServiceProvider;
            var db = provider.GetRequiredService<AppDbContext>();
            var exists = await db.Database.CanConnectAsync();
            await using var source = new SqlConnection("Server=localhost;Database=Vigil;Trusted_Connection=True;TrustServerCertificate=True");
            await source.OpenAsync();
            await using var inventory = source.CreateCommand();
            inventory.CommandText = """
                SELECT t.name, SUM(p.rows) FROM sys.tables t JOIN sys.partitions p ON p.object_id=t.object_id
                WHERE p.index_id<2 GROUP BY t.name ORDER BY t.name;
                """;
            Console.WriteLine("All original rows retained in Vigil. Only the existing administrator and history carry over.");
            await using (var reader = await inventory.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    Console.WriteLine($"{reader.GetString(0)}: {reader.GetInt64(1)}");
                }
            }
            if (exists && await db.TimetableImports.AnyAsync(x => x.Fingerprint == FallDataset.Digest))
            {
                Console.WriteLine("Already loaded. No changes to accounts, bookings, roster or login sheet.");
                return 0;
            }
            if (exists && (await db.Users.AnyAsync() || await db.ExamPeriods.AnyAsync() || await db.Rooms.AnyAsync()))
            {
                throw new InvalidDataException("Target occupied without the approved fingerprint. Reconciliation required.");
            }
            Console.WriteLine("Proposed clean evaluation totals: " + System.Text.Json.JsonSerializer.Serialize(data.Expected));
            if (mode == "check")
            {
                return 0;
            }

            await using var backup = source.CreateCommand();
            backup.CommandText = """
                DECLARE @file nvarchar(1024) = CONVERT(nvarchar(512), SERVERPROPERTY('InstanceDefaultBackupPath'))
                    + N'\Vigil-before-F26-' + CONVERT(nvarchar(36),NEWID()) + N'.bak';
                BACKUP DATABASE [Vigil] TO DISK=@file WITH COPY_ONLY,CHECKSUM;
                RESTORE VERIFYONLY FROM DISK=@file WITH CHECKSUM;
                SELECT @file;
                """;
            backup.CommandTimeout = 180;
            Console.WriteLine($"Verified copy-only backup: {await backup.ExecuteScalarAsync()}");
            var folder = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Vigil", "Fall2026"));
            var owner = WindowsIdentity.GetCurrent().User!;
            var permissions = new DirectorySecurity();
            permissions.SetAccessRuleProtection(true, false);
            permissions.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl,
                InheritanceFlags.ObjectInherit | InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
            folder.Create(permissions);
            if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException("Use a private local folder for login delivery.");
            }
            folder.SetAccessControl(permissions);
            var sheet = Path.Combine(folder.FullName, "Vigil-logins.csv");
            await db.Database.MigrateAsync();
            var result = await provider.GetRequiredService<FallEvaluation>().LoadAsync(input, sheet, default);
            if (!result.IsSuccess)
            {
                throw new InvalidDataException(result.Error!.Message);
            }
            Console.WriteLine($"Loaded {result.Value} new sittings. Private login sheet: {sheet}");
            return 0;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or SqlException or InvalidOperationException
            or System.Text.Json.JsonException or DbUpdateException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Evaluation stopped: {error.GetBaseException().Message}");
            return 1;
        }
    }
}
