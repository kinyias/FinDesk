using Accounting.Application.Abstractions;
using Accounting.Domain.Common;
using Accounting.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Features.Sales;

internal sealed record SalesInvoiceReturnSummary(
    decimal ReturnCreditAmount,
    decimal ReturnedRevenue,
    decimal ReturnedCogs);

internal sealed record SalesReturnItemCostLine(
    Guid? SalesInvoiceItemId,
    Guid ProductId,
    decimal Quantity,
    decimal UnitCostSnapshot,
    decimal TotalLineAmount);

internal sealed record SalesInvoiceReturnDetail(
    decimal ReturnCreditAmount,
    decimal ReturnedRevenue,
    IReadOnlyList<SalesReturnItemCostLine> Items);

internal sealed record SalesInvoiceProfitLineInput(
    Guid Id,
    Guid ProductId,
    decimal Quantity,
    decimal TotalLineAmount,
    decimal? UnitCostSnapshot);

internal sealed record SalesInvoiceProfitResult(
    decimal InvoiceProfit,
    IReadOnlyList<decimal?> LineProfits);

internal static class SalesInvoiceProfitCalculator
{
    public static async Task<Dictionary<Guid, SalesInvoiceReturnSummary>> LoadReturnSummariesByInvoiceAsync(
        IAccountingDbContext dbContext,
        IReadOnlyCollection<Guid> invoiceIds,
        bool includeCost,
        CancellationToken cancellationToken)
    {
        if (invoiceIds.Count == 0)
        {
            return [];
        }

        var returnTotals = await dbContext.SalesReturns
            .AsNoTracking()
            .Where(sr => sr.Status == InvoiceStatus.Completed && invoiceIds.Contains(sr.SalesInvoiceId))
            .GroupBy(sr => sr.SalesInvoiceId)
            .Select(g => new
            {
                InvoiceId = g.Key,
                Credit = g.Sum(x => x.TotalAmount - x.RefundedAmount),
                ReturnedRevenue = g.Sum(x => x.TotalAmount)
            })
            .ToListAsync(cancellationToken);

        if (returnTotals.Count == 0)
        {
            return [];
        }

        Dictionary<Guid, decimal> returnedCogsByInvoice = !includeCost
            ? []
            : (await dbContext.SalesReturnItems
                .AsNoTracking()
                .Where(sri => sri.SalesReturn != null
                    && sri.SalesReturn.Status == InvoiceStatus.Completed
                    && invoiceIds.Contains(sri.SalesReturn.SalesInvoiceId))
                .GroupBy(sri => sri.SalesReturn!.SalesInvoiceId)
                .Select(g => new
                {
                    InvoiceId = g.Key,
                    ReturnedCogs = g.Sum(i => i.Quantity * i.UnitCostSnapshot)
                })
                .ToListAsync(cancellationToken))
                .ToDictionary(x => x.InvoiceId, x => x.ReturnedCogs);

        return returnTotals.ToDictionary(
            x => x.InvoiceId,
            x => new SalesInvoiceReturnSummary(
                Math.Max(0m, AccountingMath.RoundMoney(x.Credit)),
                AccountingMath.RoundMoney(x.ReturnedRevenue),
                returnedCogsByInvoice.GetValueOrDefault(x.InvoiceId)));
    }

    public static async Task<SalesInvoiceReturnDetail> LoadInvoiceReturnDetailAsync(
        IAccountingDbContext dbContext,
        Guid invoiceId,
        bool includeCost,
        CancellationToken cancellationToken)
    {
        var returnHeaders = await dbContext.SalesReturns
            .AsNoTracking()
            .Where(sr => sr.SalesInvoiceId == invoiceId && sr.Status == InvoiceStatus.Completed)
            .Select(sr => new
            {
                sr.TotalAmount,
                sr.RefundedAmount
            })
            .ToListAsync(cancellationToken);

        if (returnHeaders.Count == 0)
        {
            return new SalesInvoiceReturnDetail(0m, 0m, []);
        }

        decimal returnCreditAmount = Math.Max(0m, AccountingMath.RoundMoney(
            returnHeaders.Sum(x => x.TotalAmount - x.RefundedAmount)));
        decimal returnedRevenue = AccountingMath.RoundMoney(
            returnHeaders.Sum(x => x.TotalAmount));

        IReadOnlyList<SalesReturnItemCostLine> items = !includeCost
            ? []
            : await dbContext.SalesReturnItems
                .AsNoTracking()
                .Where(sri => sri.SalesReturn != null
                    && sri.SalesReturn.SalesInvoiceId == invoiceId
                    && sri.SalesReturn.Status == InvoiceStatus.Completed)
                .OrderBy(sri => sri.Id)
                .Select(sri => new SalesReturnItemCostLine(
                    sri.SalesInvoiceItemId,
                    sri.ProductId,
                    sri.Quantity,
                    sri.UnitCostSnapshot,
                    sri.TotalLineAmount))
                .ToListAsync(cancellationToken);

        return new SalesInvoiceReturnDetail(returnCreditAmount, returnedRevenue, items);
    }

    public static decimal? ComputeListProfit(
        InvoiceStatus status,
        bool canViewCost,
        decimal totalAmount,
        decimal estimatedCost,
        SalesInvoiceReturnSummary? returnSummary)
    {
        if (!canViewCost || status != InvoiceStatus.Completed)
        {
            return null;
        }

        decimal returnedRevenue = returnSummary?.ReturnedRevenue ?? 0m;
        decimal returnedCogs = returnSummary?.ReturnedCogs ?? 0m;
        return AccountingMath.RoundMoney((totalAmount - returnedRevenue) - (estimatedCost - returnedCogs));
    }

    public static SalesInvoiceProfitResult ComputeDetailProfit(
        decimal invoiceDiscount,
        decimal invoiceTotalAmount,
        IReadOnlyList<SalesInvoiceProfitLineInput> lines,
        decimal returnedRevenue,
        IReadOnlyList<SalesReturnItemCostLine> returnItems)
    {
        decimal salesCogs = lines.Sum(l => l.Quantity * (l.UnitCostSnapshot ?? 0m));
        decimal returnedCogs = returnItems.Sum(r => r.Quantity * r.UnitCostSnapshot);
        decimal invoiceProfit = AccountingMath.RoundMoney((invoiceTotalAmount - returnedRevenue) - (salesCogs - returnedCogs));

        if (lines.Count == 0)
        {
            return new SalesInvoiceProfitResult(invoiceProfit, []);
        }

        IReadOnlyList<decimal> itemDiscounts = AccountingMath.AllocateProportionally(
            invoiceDiscount,
            lines.Select(l => l.TotalLineAmount).ToList(),
            AccountingMath.MoneyScale);

        decimal[] returnedLineRev = new decimal[lines.Count];
        decimal[] returnedLineCogs = new decimal[lines.Count];
        decimal[] remainingQty = lines.Select(l => l.Quantity).ToArray();
        Dictionary<Guid, int> lineIndexById = new(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            lineIndexById[lines[i].Id] = i;
        }

        List<SalesReturnItemCostLine>? unmatchedReturns = null;
        foreach (SalesReturnItemCostLine ret in returnItems)
        {
            if (ret.SalesInvoiceItemId is { } lineId && lineIndexById.TryGetValue(lineId, out int idx))
            {
                returnedLineRev[idx] += ret.TotalLineAmount;
                returnedLineCogs[idx] += ret.Quantity * ret.UnitCostSnapshot;
                remainingQty[idx] = Math.Max(0m, remainingQty[idx] - ret.Quantity);
            }
            else
            {
                unmatchedReturns ??= [];
                unmatchedReturns.Add(ret);
            }
        }

        if (unmatchedReturns is not null)
        {
            foreach (SalesReturnItemCostLine ret in unmatchedReturns)
            {
                decimal remQty = ret.Quantity;
                decimal remRev = ret.TotalLineAmount;
                decimal remCogs = ret.Quantity * ret.UnitCostSnapshot;
                int lastMatchingIdx = -1;

                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines[i].ProductId != ret.ProductId)
                    {
                        continue;
                    }

                    lastMatchingIdx = i;
                    if (remainingQty[i] <= 0m || remQty <= 0m)
                    {
                        continue;
                    }

                    if (remQty <= remainingQty[i])
                    {
                        returnedLineRev[i] += remRev;
                        returnedLineCogs[i] += remCogs;
                        remainingQty[i] -= remQty;
                        remQty = 0m;
                        remRev = 0m;
                        remCogs = 0m;
                        break;
                    }

                    decimal ratio = remainingQty[i] / remQty;
                    decimal allocRev = AccountingMath.RoundMoney(remRev * ratio);
                    decimal allocCogs = remCogs * ratio;
                    returnedLineRev[i] += allocRev;
                    returnedLineCogs[i] += allocCogs;
                    remQty -= remainingQty[i];
                    remRev -= allocRev;
                    remCogs -= allocCogs;
                    remainingQty[i] = 0m;
                }

                if ((remRev != 0m || remCogs != 0m) && lastMatchingIdx >= 0)
                {
                    returnedLineRev[lastMatchingIdx] += remRev;
                    returnedLineCogs[lastMatchingIdx] += remCogs;
                }
            }
        }

        decimal?[] lineProfits = new decimal?[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            if (!lines[i].UnitCostSnapshot.HasValue)
            {
                lineProfits[i] = null;
                continue;
            }

            decimal netLineRevenue = (lines[i].TotalLineAmount - itemDiscounts[i]) - returnedLineRev[i];
            decimal netLineCogs = (lines[i].Quantity * lines[i].UnitCostSnapshot!.Value) - returnedLineCogs[i];
            lineProfits[i] = AccountingMath.RoundMoney(netLineRevenue - netLineCogs);
        }

        return new SalesInvoiceProfitResult(invoiceProfit, lineProfits);
    }
}
