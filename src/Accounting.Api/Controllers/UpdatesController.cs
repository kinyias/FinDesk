using Accounting.Api.Services;
using Accounting.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

public sealed record DownloadUpdateRequest(bool IncludeClient = true);

public sealed record ApplyServerUpdateRequest(bool SkipBackup = false);

[ApiController]
[Route("api/updates")]
public sealed class UpdatesController(IAppUpdateService updateService) : ControllerBase
{
    [HttpGet("version")]
    [AllowAnonymous]
    public ActionResult<AppVersionInfoDto> GetVersion()
    {
        return Ok(updateService.GetCurrentVersionInfo());
    }

    [HttpGet("progress")]
    [Authorize(Policy = PolicyNames.RequireAdmin)]
    public ActionResult<UpdateProgressDto> GetProgress()
    {
        return Ok(updateService.GetProgress());
    }

    [HttpGet("check")]
    [Authorize(Policy = PolicyNames.RequireAdmin)]
    public async Task<ActionResult<UpdateCheckResultDto>> Check(CancellationToken cancellationToken)
    {
        return Ok(await updateService.CheckForUpdatesAsync(cancellationToken));
    }

    [HttpPost("download")]
    [Authorize(Policy = PolicyNames.RequireAdmin)]
    public async Task<ActionResult<UpdateDownloadResultDto>> Download(
        [FromBody] DownloadUpdateRequest? request,
        CancellationToken cancellationToken)
    {
        bool includeClient = request?.IncludeClient ?? true;
        return Ok(await updateService.DownloadUpdateAsync(includeClient, cancellationToken));
    }

    [HttpPost("apply-server")]
    [Authorize(Policy = PolicyNames.RequireAdmin)]
    public async Task<ActionResult<UpdateApplyResultDto>> ApplyServer(
        [FromBody] ApplyServerUpdateRequest? request,
        CancellationToken cancellationToken)
    {
        bool skipBackup = request?.SkipBackup ?? false;
        return Ok(await updateService.ApplyServerUpdateAsync(skipBackup, cancellationToken));
    }

    [HttpGet("client-installer")]
    [AllowAnonymous]
    public IActionResult DownloadClientInstaller()
    {
        try
        {
            (string fullPath, string fileName) = updateService.GetCachedClientInstaller();
            return PhysicalFile(fullPath, "application/octet-stream", fileName, enableRangeProcessing: true);
        }
        catch (FileNotFoundException ex)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Chưa có bộ cài máy trạm trên máy chủ",
                Detail = ex.Message
            });
        }
    }
}
