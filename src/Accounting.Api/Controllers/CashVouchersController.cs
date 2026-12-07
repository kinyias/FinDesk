using Accounting.Application.Features.Cashbook;
using Accounting.Application.Security;
using Accounting.Domain.Common;
using Accounting.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/cash-vouchers")]
[Authorize]
public sealed class CashVouchersController(
    ICashVoucherService cashVoucherService,
    ICashbookExcelService cashbookExcelService) : ControllerBase
{
    private const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    [HttpGet]
    public async Task<ActionResult<CashVoucherListResponse>> GetList(
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] VoucherType? voucherType = null,
        [FromQuery] VoucherCategory? category = null,
        [FromQuery] PaymentMethod? paymentMethod = null,
        [FromQuery] InvoiceStatus? status = null,
        [FromQuery] string? search = null,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        CashVoucherFilterRequest filter = new(
            fromDate,
            toDate,
            voucherType,
            category,
            paymentMethod,
            status,
            search,
            page,
            pageSize);

        return Ok(await cashVoucherService.GetListAsync(filter, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CashVoucherDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        return Ok(await cashVoucherService.GetByIdAsync(id, cancellationToken));
    }

    [HttpGet("open-invoices/{partnerId:guid}")]
    public async Task<ActionResult<PartnerOpenDebtResponse>> GetOpenInvoices(
        Guid partnerId,
        [FromQuery] DebtType debtType = DebtType.Receivable,
        CancellationToken cancellationToken = default)
    {
        return Ok(await cashVoucherService.GetOpenInvoicesAsync(partnerId, debtType, cancellationToken));
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export(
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

        byte[] bytes = await cashbookExcelService.ExportCashbookAsync(filter, cancellationToken);
        string filename = $"FinDesk_SoQuy_{VietnamTime.Now:yyyyMMdd_HHmm}.xlsx";
        return File(bytes, XlsxContentType, filename);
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

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireAdminOrAccountant)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await cashVoucherService.DeleteAsync(id, cancellationToken);
        return NoContent();
    }
}
