using Accounting.Application.Features.SystemSettings;
using Accounting.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/system-settings")]
[Authorize]
public sealed class SystemSettingsController(ISystemSettingService settingService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SystemSettingDto>>> GetAll(CancellationToken cancellationToken)
    {
        IReadOnlyList<SystemSettingDto> settings = await settingService.GetAllAsync(cancellationToken);
        return Ok(settings);
    }

    [HttpGet("{key}")]
    public async Task<ActionResult<SystemSettingDto>> GetByKey(string key, CancellationToken cancellationToken)
    {
        SystemSettingDto setting = await settingService.GetByKeyAsync(key, cancellationToken);
        return Ok(setting);
    }

    [HttpPut("{key}")]
    [Authorize(Policy = PolicyNames.RequireAdmin)]
    public async Task<ActionResult<SystemSettingDto>> Upsert(
        string key,
        [FromBody] UpsertSystemSettingRequest request,
        CancellationToken cancellationToken)
    {
        SystemSettingDto updated = await settingService.UpsertAsync(key, request, cancellationToken);
        return Ok(updated);
    }
}
