using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/audit-logs")]
[Authorize(Policy = PolicyNames.RequireAdmin)]
public sealed class AuditLogsController(
    IAuditLogService auditLogService,
    IAuditLogArchiveService archiveService) : ControllerBase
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

    [HttpGet("archive/status")]
    public async Task<ActionResult<AuditLogArchiveStatusResponse>> GetArchiveStatus(CancellationToken cancellationToken)
    {
        return Ok(await archiveService.GetStatusAsync(cancellationToken));
    }

    [HttpPut("archive/settings")]
    public async Task<ActionResult<AuditArchiveSettingsDto>> UpdateArchiveSettings(
        [FromBody] UpdateAuditArchiveSettingsRequest request,
        CancellationToken cancellationToken)
    {
        return Ok(await archiveService.UpdateSettingsAsync(request, cancellationToken));
    }

    [HttpPost("archive/run")]
    public async Task<ActionResult<AuditArchiveExecutionResultDto>> RunArchive(
        [FromBody] RunAuditArchiveRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (request is not null && request.OverrideRetentionDays.HasValue &&
            (request.OverrideRetentionDays.Value < 90 || request.OverrideRetentionDays.Value > 3650))
        {
            return BadRequest(new { message = "Số ngày giữ lại phải từ 90 đến 3.650 ngày." });
        }

        return Ok(await archiveService.RunArchiveAsync(
            isScheduled: false,
            overrideRetentionDays: request?.OverrideRetentionDays,
            cancellationToken: cancellationToken));
    }

    [HttpGet("archive/{fileName}/download")]
    public async Task<IActionResult> DownloadArchive(string fileName, CancellationToken cancellationToken)
    {
        (string fullPath, string resolvedName) = await archiveService.GetArchiveFileForDownloadAsync(fileName, cancellationToken);
        return PhysicalFile(fullPath, "application/zip", resolvedName, enableRangeProcessing: true);
    }

    [HttpGet("archive/{fileName}/preview")]
    public async Task<ActionResult<AuditArchivePreviewResponse>> PreviewArchive(
        string fileName,
        [FromQuery] string? search = null,
        [FromQuery] int limit = 200,
        CancellationToken cancellationToken = default)
    {
        return Ok(await archiveService.PreviewArchiveAsync(fileName, search, limit, cancellationToken));
    }
}
