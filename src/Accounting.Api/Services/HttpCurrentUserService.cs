using System.Security.Claims;
using Accounting.Application.Abstractions;
using Accounting.Application.Security;
using Accounting.Domain.Enums;

namespace Accounting.Api.Services;

public sealed class HttpCurrentUserService(IHttpContextAccessor httpContextAccessor) : ICurrentUserService
{
    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId
    {
        get
        {
            string? raw = Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(raw, out Guid id) ? id : null;
        }
    }

    public string Username =>
        Principal?.FindFirstValue(ClaimTypes.Name)
        ?? (IsAuthenticated ? "unknown" : "anonymous");

    public UserRole? Role
    {
        get
        {
            string? roleName = Principal?.FindFirstValue(ClaimTypes.Role);
            return Enum.TryParse<UserRole>(roleName, ignoreCase: true, out UserRole role)
                ? role
                : null;
        }
    }

    public bool CanViewCostAndProfit =>
        IsAuthenticated &&
        (Role is UserRole.Admin or UserRole.Accountant) &&
        string.Equals(Principal?.FindFirstValue(ClaimNames.CanViewCost), "true", StringComparison.OrdinalIgnoreCase);

    public string MachineName
    {
        get
        {
            HttpContext? context = httpContextAccessor.HttpContext;
            if (context is null)
            {
                return Environment.MachineName;
            }

            if (context.Request.Headers.TryGetValue("X-Machine-Name", out var headerVal) &&
                !string.IsNullOrWhiteSpace(headerVal.ToString()))
            {
                return headerVal.ToString().Trim();
            }

            return context.Connection.RemoteIpAddress?.ToString() ?? Environment.MachineName;
        }
    }

    public string? ClientIp => httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
}
