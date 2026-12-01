using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Accounting.Application.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Accounting.Api.Serialization;

/// <summary>
/// Áp dụng CostSensitiveJsonTypeModifier cho toàn bộ JSON output của MVC Controllers
/// dựa trên quyền hạn thực tế trong HttpContext.User.
/// </summary>
public sealed class CostSensitiveJsonOptionsSetup(IHttpContextAccessor httpContextAccessor)
    : IConfigureOptions<JsonOptions>
{
    public void Configure(JsonOptions options)
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        DefaultJsonTypeInfoResolver resolver = new();
        resolver.Modifiers.Add(CostSensitiveJsonTypeModifier.CreateModifier(CanCurrentHttpUserViewCost));
        options.JsonSerializerOptions.TypeInfoResolver = resolver;
    }

    private bool CanCurrentHttpUserViewCost()
    {
        ClaimsPrincipal? user = httpContextAccessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        bool hasRole = user.IsInRole(RoleNames.Admin) || user.IsInRole(RoleNames.Accountant);
        bool hasClaim = string.Equals(
            user.FindFirstValue(ClaimNames.CanViewCost),
            "true",
            StringComparison.OrdinalIgnoreCase);

        return hasRole && hasClaim;
    }
}
