using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/health")]
[AllowAnonymous]
public sealed class HealthController : ControllerBase
{
    [HttpGet]
    public IActionResult GetHealth() =>
        Ok(new
        {
            status = "Healthy",
            service = "FinDesk.Api",
            timestampUtc = DateTimeOffset.UtcNow,
            machineName = Environment.MachineName
        });
}
