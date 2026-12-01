using Accounting.Application.Security;

namespace Accounting.Application.Features.Reports;

public enum ProfitReportDimension
{
    Time = 1,
    Invoice = 2,
    Product = 3,
    Customer = 4
}

public enum ProfitTimeGranularity
{
    Day = 1,
    Month = 2
}

public sealed record ProfitReportFilterRequest(
    ProfitReportDimension Dimension = ProfitReportDimension.Time,
    ProfitTimeGranularity Granularity = ProfitTimeGranularity.Day,
    bool GroupProductsByCategory = false,
    DateTimeOffset? FromDate = null,
    DateTimeOffset? ToDate = null,
    Guid? CategoryId = null,
    Guid? CustomerId = null,
    string? Search = null);

public sealed record ProfitKpiSummaryDto(
    int InvoiceCount,
    int ReturnCount,
    [property: CostSensitive] decimal GrossSales,
    [property: CostSensitive] decimal InvoiceDiscount,
    [property: CostSensitive] decimal ReturnsAmount,
    [property: CostSensitive] decimal NetRevenue,
    [property: CostSensitive] decimal SalesCogs,
    [property: CostSensitive] decimal ReturnedCogs,
    [property: CostSensitive] decimal NetCogs,
    [property: CostSensitive] decimal GrossProfit,
    [property: CostSensitive] decimal GrossMarginPercent,
    [property: CostSensitive] decimal OperatingExpenses,
    [property: CostSensitive] decimal NetProfit);

public sealed record ProfitReportRowDto(
    string Key,
    string Label,
    string? SubLabel,
    DateTimeOffset? DocumentDate,
    int DocumentCount,
    decimal QuantitySold,
    [property: CostSensitive] decimal GrossSales,
    [property: CostSensitive] decimal InvoiceDiscount,
    [property: CostSensitive] decimal ReturnsAmount,
    [property: CostSensitive] decimal NetRevenue,
    [property: CostSensitive] decimal SalesCogs,
    [property: CostSensitive] decimal ReturnedCogs,
    [property: CostSensitive] decimal NetCogs,
    [property: CostSensitive] decimal GrossProfit,
    [property: CostSensitive] decimal GrossMarginPercent,
    [property: CostSensitive] decimal OperatingExpenses,
    [property: CostSensitive] decimal NetProfit);

public sealed record ProfitReportResponse(
    ProfitReportDimension Dimension,
    ProfitTimeGranularity Granularity,
    bool GroupProductsByCategory,
    DateTimeOffset FromDate,
    DateTimeOffset ToDate,
    ProfitKpiSummaryDto Summary,
    IReadOnlyList<ProfitReportRowDto> Items);

public interface IProfitReportService
{
    Task<ProfitReportResponse> GetProfitReportAsync(
        ProfitReportFilterRequest filter,
        CancellationToken cancellationToken = default);
}

public interface IProfitReportExcelExporter
{
    Task<byte[]> ExportProfitWorkbookAsync(
        ProfitReportFilterRequest filter,
        CancellationToken cancellationToken = default);
}
