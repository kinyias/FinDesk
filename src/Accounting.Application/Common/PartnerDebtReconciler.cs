using Accounting.Application.Abstractions;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Entities.Partners;
using Accounting.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Application.Common;

/// <summary>
/// Tính lại cột số dư lũy kế (BalanceAfter) trên sổ công nợ và đồng bộ CurrentReceivable / CurrentPayable
/// sau khi xóa chứng từ cùng các bút toán công nợ liên quan.
/// </summary>
public static class PartnerDebtReconciler
{
    public static async Task ReconcileInTransactionAsync(
        IAccountingDbContext dbContext,
        Partner partner,
        DebtType debtType,
        DateTimeOffset fromTransactionDate,
        DateTimeOffset now,
        string actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(partner);

        DateTimeOffset fromUtc = fromTransactionDate.ToUniversalTime();

        decimal priorBalance = await dbContext.DebtTransactions
            .Where(d => d.PartnerId == partner.Id &&
                        d.DebtType == debtType &&
                        d.TransactionDate < fromUtc)
            .SumAsync(d => (decimal?)d.AmountChange, cancellationToken) ?? 0m;

        List<DebtTransaction> tail = await dbContext.DebtTransactions
            .Where(d => d.PartnerId == partner.Id &&
                        d.DebtType == debtType &&
                        d.TransactionDate >= fromUtc)
            .OrderBy(d => d.TransactionDate)
            .ThenBy(d => d.CreatedAt)
            .ThenBy(d => d.Id)
            .ToListAsync(cancellationToken);

        decimal running = AccountingMath.RoundMoney(priorBalance);
        foreach (DebtTransaction tx in tail)
        {
            running = AccountingMath.RoundMoney(running + tx.AmountChange);
            tx.BalanceAfter = running;
        }

        if (debtType == DebtType.Receivable)
        {
            partner.CurrentReceivable = running;
        }
        else
        {
            partner.CurrentPayable = running;
        }

        partner.UpdatedAt = now;
        partner.UpdatedBy = actor;
    }
}
