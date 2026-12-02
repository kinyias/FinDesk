using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/backups")]
[Authorize(Policy = PolicyNames.RequireAdmin)]
public sealed class BackupsController(IPgBackupService backupService) : ControllerBase
{
    [HttpGet("status")]
    public async Task<ActionResult<BackupStatusResponse>> GetStatus(CancellationToken cancellationToken)
    {
        return Ok(await backupService.GetStatusAsync(cancellationToken));
    }

    [HttpPut("settings")]
    public async Task<ActionResult<BackupSettingsDto>> UpdateSettings(
        [FromBody] UpdateBackupSettingsRequest request,
        CancellationToken cancellationToken)
    {
        return Ok(await backupService.UpdateSettingsAsync(request, cancellationToken));
    }

    [HttpPost("run")]
    public async Task<ActionResult<BackupExecutionResultDto>> RunManualBackup(CancellationToken cancellationToken)
    {
        return Ok(await backupService.CreateBackupAsync(isScheduled: false, cancellationToken));
    }

    [HttpPost("restore")]
    public async Task<ActionResult<RestoreExecutionResultDto>> RestoreBackup(
        [FromBody] RestoreBackupRequest request,
        CancellationToken cancellationToken)
    {
        return Ok(await backupService.RestoreFromBackupAsync(request.FileName, cancellationToken));
    }

    [HttpGet("{fileName}/download")]
    public async Task<IActionResult> Download(string fileName, CancellationToken cancellationToken)
    {
        (string fullPath, string resolvedName) = await backupService.GetBackupFileForDownloadAsync(fileName, cancellationToken);
        return PhysicalFile(fullPath, "application/zip", resolvedName, enableRangeProcessing: true);
    }
}
