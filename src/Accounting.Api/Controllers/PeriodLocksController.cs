using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/period-locks")]
[Authorize]
public sealed class PeriodLocksController(IPeriodLockService periodLockService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PeriodLockStatusDto>> GetStatus(CancellationToken cancellationToken)
    {
        return Ok(await periodLockService.GetStatusAsync(cancellationToken));
    }

    [HttpPost("lock")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<PeriodLockDto>> LockPeriod(
        [FromBody] CreatePeriodLockRequest request,
        CancellationToken cancellationToken)
    {
        return Ok(await periodLockService.LockPeriodAsync(request, cancellationToken));
    }

    [HttpPost("unlock")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<PeriodLockDto>> UnlockCurrent(
        [FromBody] UnlockPeriodRequest request,
        CancellationToken cancellationToken)
    {
        return Ok(await periodLockService.UnlockCurrentAsync(request, cancellationToken));
    }
}
