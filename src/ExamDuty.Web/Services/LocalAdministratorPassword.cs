using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Identity;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Persistence.Seeding;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ExamDuty.Web.Services;

internal static class LocalAdministratorPassword
{
    internal static async Task<int> RunAsync(IServiceProvider services, string connectionString)
    {
        var target = new SqlConnectionStringBuilder(connectionString);
        if (Console.IsInputRedirected || !target.IntegratedSecurity ||
            !string.Equals(target.DataSource, "localhost", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(target.InitialCatalog))
        {
            Console.Error.WriteLine("Use an interactive console with Windows authentication and SQL Server on localhost.");
            return 1;
        }

        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<AppDbContext>();
        var users = provider.GetRequiredService<UserManager<ApplicationUser>>();
        if (!await db.Database.CanConnectAsync())
        {
            Console.Error.WriteLine("Start Vigil once to initialize the selected local database, then run this command again.");
            return 1;
        }

        var administrators = await users.GetUsersInRoleAsync(RoleNames.SuperAdministrator);
        Console.WriteLine($"Local database: {target.InitialCatalog}");
        Console.WriteLine(administrators.Count == 0
            ? "Create the first Super Administrator."
            : "Set a new password for an existing Super Administrator.");
        Console.Write("Administrator email (Enter to cancel): ");
        var email = Console.ReadLine()?.Trim();
        if (string.IsNullOrWhiteSpace(email))
        {
            return 0;
        }

        var account = await users.FindByEmailAsync(email);
        if (account is not null && !administrators.Any(item => item.Id == account.Id) ||
            account is null && administrators.Count > 0)
        {
            Console.Error.WriteLine("Choose an existing administrator, or an unused address if no administrator exists.");
            return 1;
        }

        Console.Write("New password (hidden, 12–128 characters): ");
        var password = ReadPassword();
        Console.Write("Confirm new password (hidden): ");
        var confirmation = ReadPassword();
        if (password.Length is < 12 or > 128 || !string.Equals(password, confirmation, StringComparison.Ordinal))
        {
            Console.Error.WriteLine("Enter matching passwords of 12–128 characters.");
            return 1;
        }

        if (account is null)
        {
            var bootstrap = new AdminBootstrap(db, provider.GetRequiredService<RoleManager<IdentityRole>>(), users,
                Options.Create(new AdminBootstrapOptions { Email = email, Password = password }));
            await bootstrap.InitializeAsync(default);
            account = await users.FindByEmailAsync(email);
        }
        else
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var result = await ResetExistingAsync(users, db, account, password);
            if (!result.Succeeded)
            {
                Console.Error.WriteLine(string.Join(" ", result.Errors.Select(error => error.Description)));
                return 1;
            }
            await transaction.CommitAsync();
        }

        if (account is null || !await users.IsInRoleAsync(account, RoleNames.SuperAdministrator) ||
            !await users.CheckPasswordAsync(account, password))
        {
            Console.Error.WriteLine("The administrator credential could not be verified.");
            return 1;
        }

        Console.WriteLine($"Administrator credential verified for {account.Email}.");
        return 0;
    }

    internal static async Task<IdentityResult> ResetExistingAsync(UserManager<ApplicationUser> users, AppDbContext db,
        ApplicationUser account, string password)
    {
        if (!await users.IsInRoleAsync(account, RoleNames.SuperAdministrator))
        {
            return IdentityResult.Failed(new IdentityError { Description = "The selected account is not a Super Administrator." });
        }

        var token = await users.GeneratePasswordResetTokenAsync(account);
        var result = await users.ResetPasswordAsync(account, token, password);
        if (result.Succeeded)
        {
            db.AuditLogs.Add(new AuditLog
            {
                Timestamp = DateTime.UtcNow,
                UserId = account.Id,
                UserName = "Local Windows operator",
                Action = AuditAction.SystemAccountChanged,
                EntityType = "IdentityUser",
                Summary = "Updated the administrator password from the local console."
            });
            await db.SaveChangesAsync();
        }
        return result;
    }

    private static string ReadPassword()
    {
        var characters = new List<char>(128);
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                var password = new string(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(characters));
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(characters).Clear();
                return password;
            }
            if (key.Key == ConsoleKey.Backspace)
            {
                if (characters.Count > 0)
                {
                    characters[^1] = '\0';
                    characters.RemoveAt(characters.Count - 1);
                }
            }
            else if (!char.IsControl(key.KeyChar) && characters.Count < 129)
            {
                characters.Add(key.KeyChar);
            }
        }
    }
}
