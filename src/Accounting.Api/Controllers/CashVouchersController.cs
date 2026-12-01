using Accounting.Application.Features.Cashbook;
using Accounting.Application.Security;
using Accounting.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/cash-vouchers")]
[Authorize]
public sealed class CashVouchersController(ICashVoucherService cashVoucherService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<CashVoucherListResponse>> GetList(
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] VoucherType? voucherType = null,
        [FromQuery] VoucherCategory? category = null,
        [FromQuery] PaymentMethod? paymentMethod = null,
        [FromQuery] InvoiceStatus? status = null,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        CashVoucherFilterRequest filter = new(
            fromDate,
            toDate,
            voucherType,
            category,
            paymentMethod,
            status,
            search);

        return Ok(await cashVoucherService.GetListAsync(filter, cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<CashVoucherDto>> Create(
        [FromBody] CreateCashVoucherRequest request,
        CancellationToken cancellationToken)
    {
        CashVoucherDto created = await cashVoucherService.CreateAsync(request, cancellationToken);
        return Created($"/api/cash-vouchers/{created.Id}", created);
    }

    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<ActionResult<CashVoucherDto>> Cancel(
        Guid id,
        [FromBody] CancelCashVoucherRequest request,
        CancellationToken cancellationToken)
    {
        return Ok(await cashVoucherService.CancelAsync(id, request, cancellationToken));
    }
}
