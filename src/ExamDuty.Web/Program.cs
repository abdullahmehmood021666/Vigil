using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Identity;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Persistence.Seeding;
using ExamDuty.Infrastructure.Services;
using ExamDuty.Web.Realtime;
using ExamDuty.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var administratorPasswordMode = args is ["--local-admin-password"];
var evaluation = args is ["--evaluation", _, _];
var builder = WebApplication.CreateBuilder(administratorPasswordMode || evaluation ? [] : args);
if (builder.Configuration.GetValue<bool>("Vigil:Lan"))
{
    // The Windows launcher runs the built project without the development exception page.
    builder.WebHost.UseStaticWebAssets();
}
if (administratorPasswordMode || evaluation)
{
    builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);
}

// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSignalR();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddScoped<IStaffService, StaffService>();
builder.Services.AddScoped<IStaffAccountService, StaffAccountService>();
builder.Services.AddScoped<ISystemAccounts, SystemAccounts>();
builder.Services.AddScoped<IRosterAllocationService, RosterAllocationService>();
builder.Services.AddScoped<IReplacementService, ReplacementService>();
builder.Services.AddScoped<IVacancyAnalysis, VacancyAnalysis>();
builder.Services.AddScoped<IPublishService, PublishService>();
builder.Services.AddScoped<IRealtimeNotifier, SignalRNotifier>();
builder.Services.AddScoped<IScheduleSetupService, ScheduleSetupService>();
builder.Services.AddScoped<TimetableService>();
builder.Services.AddScoped<CampusService>();
builder.Services.AddScoped<CampusAvailability>();
builder.Services.AddScoped<CampusAllocation>();
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("ConnectionStrings:Default must be configured.");
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.Configure<AdminBootstrapOptions>(builder.Configuration.GetSection("AdminBootstrap"));
builder.Services.AddScoped<AdminBootstrap>();
builder.Services.AddScoped<FallEvaluation>();
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.User.RequireUniqueEmail = true;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddClaimsPrincipalFactory<VigilPrincipalFactory>()
    .AddDefaultTokenProviders();
builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("SystemAdministration", policy => policy.RequireRole(RoleNames.SuperAdministrator));
    options.AddPolicy("ExamOperations", policy => policy.RequireRole(RoleNames.Coordinator, RoleNames.SuperAdministrator));
});
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/account/login";
    options.AccessDeniedPath = "/account/access-denied";
    options.SlidingExpiration = true;
});

var app = builder.Build();

if (administratorPasswordMode)
{
    await using (app)
    {
        Environment.ExitCode = await LocalAdministratorPassword.RunAsync(app.Services, connectionString);
    }
    return;
}

if (evaluation)
{
    await using (app)
    {
        Environment.ExitCode = await LocalEvaluation.RunAsync(app, connectionString, args[1], args[2]);
    }
    return;
}

await DatabaseInitializer.InitializeAsync(app.Services, app.Logger);

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    if (app.Configuration.GetValue<bool>("Vigil:Https"))
    {
        app.UseHsts();
        app.UseHttpsRedirection();
    }
}
app.Use(async (context, next) =>
{
    context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; base-uri 'self'; object-src 'none'; frame-ancestors 'none'; form-action 'self'; connect-src 'self'";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    if (context.Request.Path.StartsWithSegments("/media/images") ||
        context.Request.Path.StartsWithSegments("/media/videos"))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next(context);
});
app.UseRouting();

app.UseAuthentication();
app.Use(async (context, next) =>
{
    if (context.User.HasClaim(claim => claim.Type == VigilPrincipalFactory.PasswordChangeClaim)
        && context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>() is not null
        && !context.Request.Path.StartsWithSegments("/account/change-password")
        && !context.Request.Path.StartsWithSegments("/account/logout"))
    {
        context.Response.Redirect("/account/change-password");
        return;
    }
    await next(context);
});
app.UseAuthorization();
app.UseStatusCodePagesWithReExecute("/status/{0}");

app.MapStaticAssets();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
    .AllowAnonymous();

app.MapGet("/", () => Results.Redirect("/account/login"))
    .AllowAnonymous();
app.MapHub<DutyHub>("/hubs/duties");

app.MapControllerRoute(
    name: "account",
    pattern: "account/{action=Login}/{id?}",
    defaults: new { controller = "Account" });

app.MapControllerRoute(
    name: "staff",
    pattern: "staff/{action=Index}/{id?}",
    defaults: new { controller = "Staff" });

app.MapControllerRoute(
    name: "schedule",
    pattern: "schedule/{action=Index}/{id?}",
    defaults: new { controller = "Schedule" });

app.MapControllerRoute(
    name: "roster",
    pattern: "roster/{action=Index}/{id?}",
    defaults: new { controller = "Roster" });

app.MapControllerRoute(
    name: "dashboard",
    pattern: "dashboard/{action=Index}/{id?}",
    defaults: new { controller = "Dashboard" });

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Account}/{action=Login}/{id?}")
    .WithStaticAssets();


app.Run();

public partial class Program { }
