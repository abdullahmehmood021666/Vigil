using System.Security.Claims;
using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Identity;

namespace ExamDuty.Web.Services;

/// <summary>Reads the identity and role of the current HTTP request.</summary>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public string Id => Principal?.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    public string Name => Principal?.FindFirstValue(ClaimTypes.Name) ?? "";

    public bool IsCoordinator => Principal?.IsInRole(RoleNames.Coordinator) ?? false;
    public bool IsSuperAdministrator => Principal?.IsInRole(RoleNames.SuperAdministrator) ?? false;
}
