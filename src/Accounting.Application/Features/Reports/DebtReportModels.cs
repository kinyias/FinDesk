using Accounting.Domain.Enums;

namespace Accounting.Application.Features.Reports;

public sealed record DebtSummaryFilterRequest(
    DebtType DebtType = DebtType.Receivable,
    DateTimeOffset? FromDate = null,
    DateTimeOffset? ToDate = null,
    bool OnlyWithBalance = false,
    string? Search = null);

public sealed record DebtSummaryRowDto(
    Guid PartnerId,
    string PartnerCode,
    string PartnerName,
    string PartnerTypeLabel,
    string? Phone,
    decimal OpeningDebt,
    decimal PeriodIncrease,
    decimal PeriodDecrease,
    decimal ClosingDebt);

public sealed record DebtSummaryReportResponse(
    DebtType DebtType,
    DateTimeOffset FromDate,
    DateTimeOffset ToDate,
    decimal TotalOpeningDebt,
    decimal TotalPeriodIncrease,
    decimal TotalPeriodDecrease,
    decimal TotalClosingDebt,
    bool IsReconciled,
    IReadOnlyList<DebtSummaryRowDto> Items);

public sealed record DebtLedgerInvoiceItemDto(
    Guid Id,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    string UnitName,
    string? Specification,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountAmount,
    decimal TotalLineAmount,
    string? Notes);

public sealed record DebtLedgerEntryDto(
    Guid Id,
    DateTimeOffset TransactionDate,
    DebtRefType RefType,
    string RefTypeLabel,
    Guid RefId,
    string RefCode,
    decimal IncreaseAmount,
    decimal DecreaseAmount,
    decimal AmountChange,
    decimal RunningBalance,
    string? Notes,
    string CreatedBy,
    decimal InvoiceDiscount = 0m,
    decimal InvoiceExtraCost = 0m,
    IReadOnlyList<DebtLedgerInvoiceItemDto>? Items = null);

public sealed record PartnerDebtLedgerResponse(
    Guid PartnerId,
    string PartnerCode,
    string PartnerName,
    string? Phone,
    string? Address,
    DebtType DebtType,
    DateTimeOffset FromDate,
    DateTimeOffset ToDate,
    decimal OpeningDebt,
    decimal PeriodIncrease,
    decimal PeriodDecrease,
    decimal ClosingDebt,
    bool IsReconciled,
    IReadOnlyList<DebtLedgerEntryDto> Entries);

public interface IDebtReportService
{
    Task<DebtSummaryReportResponse> GetDebtSummaryAsync(
        DebtSummaryFilterRequest filter,
        CancellationToken cancellationToken = default);

    Task<PartnerDebtLedgerResponse> GetPartnerLedgerAsync(
        Guid partnerId,
        DebtType debtType,
        DateTimeOffset? fromDate,
        DateTimeOffset? toDate,
        CancellationToken cancellationToken = default);
}

public interface IDebtReportExcelExporter
{
    Task<byte[]> ExportDebtSummaryAsync(
        DebtSummaryFilterRequest filter,
        CancellationToken cancellationToken = default);

    Task<byte[]> ExportPartnerLedgerAsync(
        Guid partnerId,
        DebtType debtType,
        DateTimeOffset? fromDate,
        DateTimeOffset? toDate,
        CancellationToken cancellationToken = default);
}
