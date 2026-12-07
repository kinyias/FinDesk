using Accounting.Application.Features.Catalog;
using Accounting.Application.Security;
using Accounting.Domain.Enums;
using FluentValidation;

namespace Accounting.Application.Features.Inventory;

public sealed record StocktakeFilterRequest(
    DateTimeOffset? FromDate = null,
    DateTimeOffset? ToDate = null,
    InvoiceStatus? Status = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 20);

public sealed record StocktakeSummaryDto(
    Guid Id,
    string Code,
    DateTimeOffset StocktakeDate,
    InvoiceStatus Status,
    int ItemCount,
    int IncreaseItemCount,
    int DecreaseItemCount,
    int MatchedItemCount,
    decimal TotalIncreaseQty,
    decimal TotalDecreaseQty,
    [property: CostSensitive] decimal? TotalIncreaseValue,
    [property: CostSensitive] decimal? TotalDecreaseValue,
    [property: CostSensitive] decimal? NetVarianceValue,
    string? Notes,
    DateTimeOffset CreatedAt,
    string CreatedBy);

public sealed record StocktakeListResponse(
    int TotalCount,
    int Page,
    int PageSize,
    IReadOnlyList<StocktakeSummaryDto> Items);

public sealed record StocktakeItemDto(
    Guid Id,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    string UnitName,
    decimal SystemQty,
    decimal ActualQty,
    decimal VarianceQty,
    [property: CostSensitive] decimal? UnitCost,
    [property: CostSensitive] decimal? VarianceValue,
    string? Notes);

public sealed record StocktakeDetailDto(
    Guid Id,
    string Code,
    DateTimeOffset StocktakeDate,
    InvoiceStatus Status,
    decimal TotalIncreaseQty,
    decimal TotalDecreaseQty,
    [property: CostSensitive] decimal? TotalIncreaseValue,
    [property: CostSensitive] decimal? TotalDecreaseValue,
    [property: CostSensitive] decimal? NetVarianceValue,
    string? Notes,
    string? CancelReason,
    DateTimeOffset? CancelledAt,
    string? CancelledBy,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    IReadOnlyList<StocktakeItemDto> Items);

public sealed record SaveStocktakeItemRequest(
    Guid ProductId,
    decimal ActualQty,
    decimal? UnitCost = null,
    string? Notes = null);

public sealed record SaveStocktakeRequest(
    DateTimeOffset StocktakeDate,
    string? Notes = null,
    IReadOnlyList<SaveStocktakeItemRequest> Items = null!);

public sealed record AdjustProductStockRequest(
    decimal ActualQty,
    decimal? UnitCost = null,
    DateTimeOffset? TransactionDate = null,
    string? Notes = null);

public sealed record CancelStocktakeRequest(string CancelReason);

public sealed record StocktakeStockUpdateDto(
    Guid ProductId,
    string Sku,
    string Name,
    decimal CurrentStock);

public sealed record StocktakeCompletionResult(
    StocktakeDetailDto Voucher,
    IReadOnlyList<StocktakeStockUpdateDto> UpdatedStocks);

public sealed record AdjustProductStockResult(
    ProductSummaryDto Product,
    StocktakeDetailDto StocktakeVoucher,
    IReadOnlyList<StocktakeStockUpdateDto> UpdatedStocks);

public sealed record StocktakePreviewStateRequest(
    DateTimeOffset StocktakeDate,
    IReadOnlyList<Guid> ProductIds);

public sealed record StocktakePreviewStateItemDto(
    Guid ProductId,
    decimal SystemQty,
    [property: CostSensitive] decimal? AvgCost);

public sealed class SaveStocktakeItemRequestValidator : AbstractValidator<SaveStocktakeItemRequest>
{
    public SaveStocktakeItemRequestValidator()
    {
        RuleFor(x => x.ProductId)
            .NotEmpty().WithMessage("Vui lòng chọn sản phẩm cần kiểm kê.");

        RuleFor(x => x.ActualQty)
            .GreaterThanOrEqualTo(0m).WithMessage("Số lượng thực tế kiểm kê không được âm.");

        RuleFor(x => x.UnitCost)
            .GreaterThanOrEqualTo(0m)
            .When(x => x.UnitCost.HasValue)
            .WithMessage("Đơn giá vốn điều chỉnh không được âm.");

        RuleFor(x => x.Notes)
            .MaximumLength(500).WithMessage("Ghi chú dòng kiểm kê không được vượt quá 500 ký tự.");
    }
}

public sealed class SaveStocktakeRequestValidator : AbstractValidator<SaveStocktakeRequest>
{
    public SaveStocktakeRequestValidator()
    {
        RuleFor(x => x.Notes)
            .MaximumLength(1000).WithMessage("Ghi chú phiếu kiểm kê không được vượt quá 1000 ký tự.");

        RuleFor(x => x.Items)
            .NotEmpty().WithMessage("Phiếu kiểm kê kho phải có ít nhất 1 mặt hàng.");

        RuleForEach(x => x.Items)
            .SetValidator(new SaveStocktakeItemRequestValidator());
    }
}

public sealed class AdjustProductStockRequestValidator : AbstractValidator<AdjustProductStockRequest>
{
    public AdjustProductStockRequestValidator()
    {
        RuleFor(x => x.ActualQty)
            .GreaterThanOrEqualTo(0m).WithMessage("Số lượng tồn thực tế không được âm.");

        RuleFor(x => x.UnitCost)
            .GreaterThanOrEqualTo(0m)
            .When(x => x.UnitCost.HasValue)
            .WithMessage("Đơn giá vốn điều chỉnh không được âm.");

        RuleFor(x => x.Notes)
            .MaximumLength(500).WithMessage("Ghi chú điều chỉnh không được vượt quá 500 ký tự.");
    }
}

public sealed class CancelStocktakeRequestValidator : AbstractValidator<CancelStocktakeRequest>
{
    public CancelStocktakeRequestValidator()
    {
        RuleFor(x => x.CancelReason)
            .NotEmpty().WithMessage("Vui lòng nhập lý do hủy phiếu kiểm kê.")
            .MaximumLength(500).WithMessage("Lý do hủy không được vượt quá 500 ký tự.");
    }
}
