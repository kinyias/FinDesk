using Accounting.Application.Security;
using Accounting.Domain.Enums;

namespace Accounting.Application.Features.Reports;

public sealed record InventorySummaryFilterRequest(
    DateTimeOffset? FromDate = null,
    DateTimeOffset? ToDate = null,
    Guid? CategoryId = null,
    Guid? ProductId = null,
    string? Search = null,
    bool OnlyWithActivity = false);

public sealed record InventorySummaryRowDto(
    Guid ProductId,
    string Sku,
    string ProductName,
    string? CategoryName,
    string UnitName,
    decimal OpeningQty,
    [property: CostSensitive] decimal? OpeningValue,
    decimal InQty,
    [property: CostSensitive] decimal? InValue,
    decimal OutQty,
    [property: CostSensitive] decimal? OutValue,
    decimal ClosingQty,
    [property: CostSensitive] decimal? ClosingValue,
    [property: CostSensitive] decimal? CurrentAvgCost);

public sealed record InventorySummaryReportResponse(
    DateTimeOffset FromDate,
    DateTimeOffset ToDate,
    decimal TotalOpeningQty,
    [property: CostSensitive] decimal? TotalOpeningValue,
    decimal TotalInQty,
    [property: CostSensitive] decimal? TotalInValue,
    decimal TotalOutQty,
    [property: CostSensitive] decimal? TotalOutValue,
    decimal TotalClosingQty,
    [property: CostSensitive] decimal? TotalClosingValue,
    bool IsReconciled,
    IReadOnlyList<InventorySummaryRowDto> Items);

public sealed record StockCardEntryDto(
    Guid Id,
    DateTimeOffset TransactionDate,
    InventoryRefType RefType,
    string RefTypeLabel,
    Guid RefId,
    string RefCode,
    decimal InQty,
    decimal OutQty,
    decimal QtyChange,
    [property: CostSensitive] decimal? UnitCost,
    [property: CostSensitive] decimal? TotalCostChange,
    decimal BalanceQtyAfter,
    [property: CostSensitive] decimal? AvgCostAfter,
    string? Notes,
    string CreatedBy);

public sealed record ProductStockCardResponse(
    Guid ProductId,
    string Sku,
    string ProductName,
    string? CategoryName,
    string UnitName,
    DateTimeOffset FromDate,
    DateTimeOffset ToDate,
    decimal OpeningQty,
    [property: CostSensitive] decimal? OpeningValue,
    decimal InQty,
    [property: CostSensitive] decimal? InValue,
    decimal OutQty,
    [property: CostSensitive] decimal? OutValue,
    decimal ClosingQty,
    [property: CostSensitive] decimal? ClosingValue,
    bool IsReconciled,
    IReadOnlyList<StockCardEntryDto> Entries);

public interface IInventoryReportService
{
    Task<InventorySummaryReportResponse> GetInventorySummaryAsync(
        InventorySummaryFilterRequest filter,
        CancellationToken cancellationToken = default);

    Task<ProductStockCardResponse> GetStockCardAsync(
        Guid productId,
        DateTimeOffset? fromDate,
        DateTimeOffset? toDate,
        CancellationToken cancellationToken = default);
}

public interface IInventoryReportExcelExporter
{
    Task<byte[]> ExportInventorySummaryAsync(
        InventorySummaryFilterRequest filter,
        bool includeCost,
        CancellationToken cancellationToken = default);

    Task<byte[]> ExportStockCardAsync(
        Guid productId,
        DateTimeOffset? fromDate,
        DateTimeOffset? toDate,
        bool includeCost,
        CancellationToken cancellationToken = default);
}
