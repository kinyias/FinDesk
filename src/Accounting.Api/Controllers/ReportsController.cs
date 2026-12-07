using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.Reports;
using Accounting.Application.Security;
using Accounting.Domain.Common;
using Accounting.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/reports")]
[Authorize]
public sealed class ReportsController(
    IDebtReportService debtReportService,
    IDebtReportExcelExporter debtExcelExporter,
    IInventoryReportService inventoryReportService,
    IInventoryReportExcelExporter inventoryExcelExporter,
    IProfitReportService profitReportService,
    IProfitReportExcelExporter profitExcelExporter,
    IDashboardOverviewService dashboardOverviewService,
    ICurrentUserService currentUserService) : ControllerBase
{
    private const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    [HttpGet("debt/summary")]
    public async Task<ActionResult<DebtSummaryReportResponse>> GetDebtSummary(
        [FromQuery] DebtType debtType = DebtType.Receivable,
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] bool onlyWithBalance = false,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        EnsureCanViewDebtType(debtType);
        return Ok(await debtReportService.GetDebtSummaryAsync(
            new DebtSummaryFilterRequest(debtType, fromDate, toDate, onlyWithBalance, search),
            cancellationToken));
    }

    [HttpGet("debt/ledger/{partnerId:guid}")]
    public async Task<ActionResult<PartnerDebtLedgerResponse>> GetPartnerDebtLedger(
        Guid partnerId,
        [FromQuery] DebtType debtType = DebtType.Receivable,
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        CancellationToken cancellationToken = default)
    {
        EnsureCanViewDebtType(debtType);
        return Ok(await debtReportService.GetPartnerLedgerAsync(
            partnerId, debtType, fromDate, toDate, cancellationToken));
    }

    [HttpGet("debt/export")]
    public async Task<IActionResult> ExportDebtSummary(
        [FromQuery] DebtType debtType = DebtType.Receivable,
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] bool onlyWithBalance = false,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        EnsureCanViewDebtType(debtType);
        byte[] bytes = await debtExcelExporter.ExportDebtSummaryAsync(
            new DebtSummaryFilterRequest(debtType, fromDate, toDate, onlyWithBalance, search),
            cancellationToken);
        string kind = debtType == DebtType.Receivable ? "PhaiThu" : "PhaiTra";
        return File(bytes, XlsxContentType, $"FinDesk_CongNo_{kind}_{VietnamTime.Now:yyyyMMdd_HHmm}.xlsx");
    }

    [HttpGet("debt/ledger/{partnerId:guid}/export")]
    public async Task<IActionResult> ExportPartnerDebtLedger(
        Guid partnerId,
        [FromQuery] DebtType debtType = DebtType.Receivable,
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        CancellationToken cancellationToken = default)
    {
        EnsureCanViewDebtType(debtType);
        byte[] bytes = await debtExcelExporter.ExportPartnerLedgerAsync(
            partnerId, debtType, fromDate, toDate, cancellationToken);
        return File(bytes, XlsxContentType, $"FinDesk_DoiChieuCongNo_{VietnamTime.Now:yyyyMMdd_HHmm}.xlsx");
    }

    private void EnsureCanViewDebtType(DebtType debtType)
    {
        if (debtType == DebtType.Payable && !currentUserService.CanViewCostAndProfit)
        {
            throw new ForbiddenException("Bạn không có quyền xem báo cáo công nợ phải trả nhà cung cấp.");
        }
    }

    [HttpGet("inventory/summary")]
    public async Task<ActionResult<InventorySummaryReportResponse>> GetInventorySummary(
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] Guid? categoryId = null,
        [FromQuery] Guid? productId = null,
        [FromQuery] string? search = null,
        [FromQuery] bool onlyWithActivity = false,
        CancellationToken cancellationToken = default)
    {
        return Ok(await inventoryReportService.GetInventorySummaryAsync(
            new InventorySummaryFilterRequest(fromDate, toDate, categoryId, productId, search, onlyWithActivity),
            cancellationToken));
    }

    [HttpGet("inventory/stock-card/{productId:guid}")]
    public async Task<ActionResult<ProductStockCardResponse>> GetStockCard(
        Guid productId,
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        CancellationToken cancellationToken = default)
    {
        return Ok(await inventoryReportService.GetStockCardAsync(
            productId, fromDate, toDate, cancellationToken));
    }

    [HttpGet("inventory/export")]
    public async Task<IActionResult> ExportInventorySummary(
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] Guid? categoryId = null,
        [FromQuery] Guid? productId = null,
        [FromQuery] string? search = null,
        [FromQuery] bool onlyWithActivity = false,
        CancellationToken cancellationToken = default)
    {
        byte[] bytes = await inventoryExcelExporter.ExportInventorySummaryAsync(
            new InventorySummaryFilterRequest(fromDate, toDate, categoryId, productId, search, onlyWithActivity),
            currentUserService.CanViewCostAndProfit,
            cancellationToken);
        return File(bytes, XlsxContentType, $"FinDesk_XuatNhapTon_{VietnamTime.Now:yyyyMMdd_HHmm}.xlsx");
    }

    [HttpGet("inventory/stock-card/{productId:guid}/export")]
    public async Task<IActionResult> ExportStockCard(
        Guid productId,
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        CancellationToken cancellationToken = default)
    {
        byte[] bytes = await inventoryExcelExporter.ExportStockCardAsync(
            productId, fromDate, toDate, currentUserService.CanViewCostAndProfit, cancellationToken);
        return File(bytes, XlsxContentType, $"FinDesk_TheKho_{VietnamTime.Now:yyyyMMdd_HHmm}.xlsx");
    }

    [HttpGet("profit")]
    [Authorize(Roles = $"{RoleNames.Admin},{RoleNames.Accountant}")]
    public async Task<ActionResult<ProfitReportResponse>> GetProfitReport(
        [FromQuery] ProfitReportDimension dimension = ProfitReportDimension.Time,
        [FromQuery] ProfitTimeGranularity granularity = ProfitTimeGranularity.Day,
        [FromQuery] bool groupProductsByCategory = false,
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] Guid? categoryId = null,
        [FromQuery] Guid? customerId = null,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        return Ok(await profitReportService.GetProfitReportAsync(
            new ProfitReportFilterRequest(
                dimension,
                granularity,
                groupProductsByCategory,
                fromDate,
                toDate,
                categoryId,
                customerId,
                search),
            cancellationToken));
    }

    [HttpGet("profit/export")]
    [Authorize(Roles = $"{RoleNames.Admin},{RoleNames.Accountant}")]
    public async Task<IActionResult> ExportProfitWorkbook(
        [FromQuery] ProfitTimeGranularity granularity = ProfitTimeGranularity.Day,
        [FromQuery] bool groupProductsByCategory = false,
        [FromQuery] DateTimeOffset? fromDate = null,
        [FromQuery] DateTimeOffset? toDate = null,
        [FromQuery] Guid? categoryId = null,
        [FromQuery] Guid? customerId = null,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        byte[] bytes = await profitExcelExporter.ExportProfitWorkbookAsync(
            new ProfitReportFilterRequest(
                ProfitReportDimension.Time,
                granularity,
                groupProductsByCategory,
                fromDate,
                toDate,
                categoryId,
                customerId,
                search),
            cancellationToken);
        return File(bytes, XlsxContentType, $"FinDesk_BaoCaoLoiNhuan_{VietnamTime.Now:yyyyMMdd_HHmm}.xlsx");
    }

    [HttpGet("overview")]
    public async Task<ActionResult<OverviewDashboardResponse>> GetOverview(
        [FromQuery] int trendDays = 7,
        CancellationToken cancellationToken = default)
    {
        return Ok(await dashboardOverviewService.GetOverviewAsync(trendDays, cancellationToken));
    }
}
