using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.Sales;
using Accounting.Application.Security;
using Accounting.Domain.Common;
using Accounting.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Documents;

public sealed record SalesInvoiceItemReadDto(
    Guid Id,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountAmount,
    decimal TotalLineAmount,
    [property: CostSensitive] decimal? UnitCostSnapshot,
    [property: CostSensitive] decimal? Profit,
    string? Notes);

public sealed record SalesInvoiceReadDto(
    Guid Id,
    string Code,
    Guid CustomerId,
    string CustomerName,
    DateTimeOffset InvoiceDate,
    decimal SubTotal,
    decimal Discount,
    decimal TotalAmount,
    decimal PaidAmount,
    string Status,
    [property: CostSensitive] decimal? Profit,
    IReadOnlyList<SalesInvoiceItemReadDto> Items);

public sealed record PurchaseInvoiceItemReadDto(
    Guid Id,
    Guid ProductId,
    string ProductSku,
    string ProductName,
    decimal Quantity,
    [property: CostSensitive] decimal? UnitPrice,
    [property: CostSensitive] decimal? DiscountAmount,
    [property: CostSensitive] decimal? AllocatedCost,
    [property: CostSensitive] decimal? NetUnitCost,
    [property: CostSensitive] decimal? TotalLineAmount,
    string? Notes);

public interface ISalesInvoiceReadService
{
    Task<SalesInvoiceReadDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
}

public sealed class SalesInvoiceReadService(
    IAccountingDbContext dbContext,
    ICurrentUserService currentUserService) : ISalesInvoiceReadService
{
    public async Task<SalesInvoiceReadDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        bool canViewCost = currentUserService.CanViewCostAndProfit;

        var invoice = await dbContext.SalesInvoices
            .AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id,
                x.Code,
                x.CustomerId,
                CustomerName = x.Customer != null ? x.Customer.Name : string.Empty,
                x.InvoiceDate,
                x.SubTotal,
                x.Discount,
                x.TotalAmount,
                x.PaidAmount,
                x.Status,
                Items = x.Items
                    .OrderBy(i => i.Id)
                    .Select(i => new
                    {
                        i.Id,
                        i.ProductId,
                        ProductSku = i.Product != null ? i.Product.Sku : string.Empty,
                        ProductName = i.Product != null ? i.Product.Name : string.Empty,
                        i.Quantity,
                        i.UnitPrice,
                        i.DiscountAmount,
                        i.TotalLineAmount,
                        UnitCostSnapshot = canViewCost ? i.UnitCostSnapshot : (decimal?)null,
                        i.Notes
                    }).ToList()
            })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy hóa đơn bán hàng với ID '{id}'.");

        bool computeProfit = canViewCost && invoice.Status == InvoiceStatus.Completed;
        SalesInvoiceProfitResult? profitResult = null;
        if (computeProfit)
        {
            SalesInvoiceReturnDetail returnDetail =
                await SalesInvoiceProfitCalculator.LoadInvoiceReturnDetailAsync(
                    dbContext, id, includeCost: true, cancellationToken);
            profitResult = SalesInvoiceProfitCalculator.ComputeDetailProfit(
                invoice.Discount,
                invoice.TotalAmount,
                invoice.Items
                    .Select(i => new SalesInvoiceProfitLineInput(
                        i.Id, i.ProductId, i.Quantity, i.TotalLineAmount, i.UnitCostSnapshot))
                    .ToList(),
                returnDetail.ReturnedRevenue,
                returnDetail.Items);
        }

        List<SalesInvoiceItemReadDto> items = invoice.Items.Select((i, idx) =>
        {
            decimal? lineProfit = profitResult?.LineProfits[idx];

            return new SalesInvoiceItemReadDto(
                i.Id,
                i.ProductId,
                i.ProductSku,
                i.ProductName,
                i.Quantity,
                i.UnitPrice,
                i.DiscountAmount,
                i.TotalLineAmount,
                canViewCost ? i.UnitCostSnapshot : null,
                lineProfit,
                i.Notes);
        }).ToList();

        decimal? invoiceProfit = profitResult?.InvoiceProfit;

        return new SalesInvoiceReadDto(
            invoice.Id,
            invoice.Code,
            invoice.CustomerId,
            invoice.CustomerName,
            invoice.InvoiceDate,
            invoice.SubTotal,
            invoice.Discount,
            invoice.TotalAmount,
            invoice.PaidAmount,
            invoice.Status.ToString(),
            invoiceProfit,
            items);
    }
}
