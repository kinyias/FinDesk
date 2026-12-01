using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/audit-logs")]
[Authorize(Policy = PolicyNames.RequireAdmin)]
public sealed class AuditLogsController(IAuditLogService auditLogService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AuditLogListResponse>> GetLogs(
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] string? userName = null,
        [FromQuery] string? machineName = null,
        [FromQuery] string? entityName = null,
        [FromQuery] string? action = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        return Ok(await auditLogService.GetLogsAsync(
            new AuditLogFilterRequest(fromDate, toDate, userName, machineName, entityName, action, search, page, pageSize),
            cancellationToken));
    }
}
