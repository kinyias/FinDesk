using Accounting.Application.Security;

namespace Accounting.Application.Features.Reports;

public sealed record OverviewDailyPointDto(
    string DateKey,
    string Label,
    int OrderCount,
    decimal Revenue,
    [property: CostSensitive] decimal? GrossProfit);

public sealed record LowStockAlertDto(
    Guid ProductId,
    string Sku,
    string ProductName,
    string UnitName,
    decimal CurrentStock,
    decimal MinStock,
    decimal ShortageQty);

public sealed record TopDebtCustomerDto(
    Guid PartnerId,
    string Code,
    string Name,
    string? Phone,
    decimal CurrentReceivable);

public sealed record TopSellingProductDto(
    Guid ProductId,
    string Sku,
    string ProductName,
    string UnitName,
    decimal QuantitySold,
    decimal Revenue);

public sealed record OverviewDashboardResponse(
    DateTimeOffset GeneratedAt,
    int TrendDays,
    int TodayOrderCount,
    decimal TodayRevenue,
    [property: CostSensitive] decimal? TodayGrossProfit,
    decimal TotalReceivables,
    [property: CostSensitive] decimal? TotalPayables,
    int LowStockCount,
    IReadOnlyList<OverviewDailyPointDto> DailyTrend,
    IReadOnlyList<LowStockAlertDto> LowStockProducts,
    IReadOnlyList<TopDebtCustomerDto> TopDebtCustomers,
    IReadOnlyList<TopSellingProductDto> TopSellingProducts);

public interface IDashboardOverviewService
{
    Task<OverviewDashboardResponse> GetOverviewAsync(
        int trendDays = 7,
        CancellationToken cancellationToken = default);
}
