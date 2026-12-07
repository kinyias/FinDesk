using System.Globalization;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Partners;
using Accounting.Application.Security;
using Accounting.Domain.Common;
using Accounting.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/partners")]
[Authorize]
public sealed class PartnersController(
    IPartnerService partnerService,
    IProductExcelService excelService) : ControllerBase
{
    private const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<PartnerDto>>> GetList(
        [FromQuery] PartnerType? partnerType = null,
        [FromQuery] string? search = null,
        [FromQuery] bool? hasDebt = null,
        [FromQuery] bool? isActive = null,
        CancellationToken cancellationToken = default)
    {
        return Ok(await partnerService.GetListAsync(
            new PartnerFilterRequest(partnerType, search, hasDebt, isActive),
            cancellationToken));
    }

    [HttpGet("paged")]
    public async Task<ActionResult<PagedPartnerListResponse>> GetPaged(
        [FromQuery] PartnerType? partnerType = null,
        [FromQuery] string? search = null,
        [FromQuery] bool? hasDebt = null,
        [FromQuery] bool? isActive = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        return Ok(await partnerService.SearchPagedAsync(
            new PartnerFilterRequest(partnerType, search, hasDebt, isActive),
            page,
            pageSize,
            cancellationToken));
    }

    [HttpGet("quick-search")]
    public async Task<ActionResult<IReadOnlyList<PartnerQuickSearchDto>>> QuickSearch(
        [FromQuery] string? q = null,
        [FromQuery] PartnerType? partnerType = null,
        [FromQuery] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        return Ok(await partnerService.QuickSearchAsync(q, partnerType, limit, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<PartnerDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        return Ok(await partnerService.GetByIdAsync(id, cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<PartnerDto>> Create(
        [FromBody] CreatePartnerRequest request,
        CancellationToken cancellationToken)
    {
        PartnerDto created = await partnerService.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<PartnerDto>> Update(
        Guid id,
        [FromBody] UpdatePartnerRequest request,
        CancellationToken cancellationToken)
    {
        return Ok(await partnerService.UpdateAsync(id, request, cancellationToken));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<DeletePartnerResult>> Delete(Guid id, CancellationToken cancellationToken)
    {
        return Ok(await partnerService.DeleteAsync(id, cancellationToken));
    }

    [HttpPost("{id:guid}/opening-balance")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<PartnerDto>> SetOpeningDebt(
        Guid id,
        [FromBody] SetOpeningDebtRequest request,
        CancellationToken cancellationToken)
    {
        return Ok(await partnerService.SetOpeningDebtAsync(id, request, cancellationToken));
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export(
        [FromQuery] PartnerType? partnerType = null,
        [FromQuery] string? search = null,
        [FromQuery] bool? hasDebt = null,
        [FromQuery] bool? isActive = null,
        CancellationToken cancellationToken = default)
    {
        byte[] bytes = await excelService.ExportPartnersAsync(
            new PartnerFilterRequest(partnerType, search, hasDebt, isActive),
            cancellationToken);

        return File(
            bytes,
            XlsxContentType,
            $"FinDesk_DoiTac_{VietnamTime.Now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture)}.xlsx");
    }
}
