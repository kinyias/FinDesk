using System.Data.Common;
using Accounting.Application.Abstractions;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.Reports;
using Accounting.Domain.Common;
using Accounting.Domain.Enums;
using Dapper;

namespace Accounting.Infrastructure.Persistence.Queries;

public sealed class DebtReportRepository(
    IDbConnectionFactory connectionFactory,
    IDateTimeProvider dateTimeProvider) : IDebtReportService
{
    public async Task<DebtSummaryReportResponse> GetDebtSummaryAsync(
        DebtSummaryFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        (DateTimeOffset fromUtc, DateTimeOffset toUtc) = ResolveDateWindow(filter.FromDate, filter.ToDate);
        string debtTypeStr = filter.DebtType.ToString();
        string partnerTypeScope = filter.DebtType == DebtType.Receivable ? "Customer" : "Supplier";

        string? rawSearch = string.IsNullOrWhiteSpace(filter.Search) ? null : filter.Search.Trim();
        string? searchContains = rawSearch is null ? null : $"%{rawSearch}%";
        string? normalizedContains = rawSearch is null ? null : $"%{VietnameseTextNormalizer.Normalize(rawSearch)}%";

        await using DbConnection conn = await connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        ActivePeriodSnapshotRow? snapshot = await FindActiveSnapshotAsync(conn, fromUtc, cancellationToken);
        Guid snapId = snapshot?.Id ?? Guid.Empty;
        DateTimeOffset deltaFromUtc = snapshot?.CutoffUtc ?? new DateTimeOffset(1000, 1, 1, 0, 0, 0, TimeSpan.Zero);

        const string sql = """
            WITH partner_scope AS (
                SELECT p."Id", p."Code", p."Name", p."PartnerType", p."Phone"
                FROM "Partners" p
                WHERE (
                    p."PartnerType" IN (@PartnerTypeScope, 'Both')
                    OR EXISTS (
                        SELECT 1 FROM "DebtTransactions" dt
                        WHERE dt."PartnerId" = p."Id" AND dt."DebtType" = @DebtType
                    )
                )
                AND (
                    CAST(@SearchContains AS text) IS NULL
                    OR p."Code" ILIKE @SearchContains
                    OR p."NormalizedName" ILIKE @NormalizedContains
                    OR COALESCE(p."Phone", '') ILIKE @SearchContains
                )
            ),
            snap_agg AS (
                SELECT s."PartnerId", s."ClosingDebt"
                FROM "PeriodDebtSnapshots" s
                WHERE s."PeriodSnapshotId" = @SnapId
                  AND s."DebtType" = @DebtType
            ),
            delta_agg AS (
                SELECT d."PartnerId",
                       COALESCE(SUM(CASE WHEN d."TransactionDate" < @FromUtc THEN d."AmountChange" ELSE 0 END), 0) AS "DeltaOpenDebt",
                       COALESCE(SUM(CASE WHEN d."TransactionDate" >= @FromUtc AND d."TransactionDate" <= @ToUtc AND d."AmountChange" > 0 THEN d."AmountChange" ELSE 0 END), 0) AS "PeriodIncrease",
                       COALESCE(SUM(CASE WHEN d."TransactionDate" >= @FromUtc AND d."TransactionDate" <= @ToUtc AND d."AmountChange" < 0 THEN -d."AmountChange" ELSE 0 END), 0) AS "PeriodDecrease"
                FROM "DebtTransactions" d
                WHERE d."DebtType" = @DebtType
                  AND d."TransactionDate" >= @DeltaFromUtc
                  AND d."TransactionDate" <= @ToUtc
                GROUP BY d."PartnerId"
            )
            SELECT ps."Id" AS "PartnerId",
                   ps."Code" AS "PartnerCode",
                   ps."Name" AS "PartnerName",
                   ps."PartnerType" AS "PartnerType",
                   ps."Phone",
                   COALESCE(sn."ClosingDebt", 0) + COALESCE(da."DeltaOpenDebt", 0) AS "OpeningDebt",
                   COALESCE(da."PeriodIncrease", 0) AS "PeriodIncrease",
                   COALESCE(da."PeriodDecrease", 0) AS "PeriodDecrease"
            FROM partner_scope ps
            LEFT JOIN snap_agg sn ON sn."PartnerId" = ps."Id"
            LEFT JOIN delta_agg da ON da."PartnerId" = ps."Id"
            ORDER BY ps."Code";
            """;

        IEnumerable<DebtSummaryRawRow> rows = await conn.QueryAsync<DebtSummaryRawRow>(
            new CommandDefinition(
                sql,
                new
                {
                    DebtType = debtTypeStr,
                    PartnerTypeScope = partnerTypeScope,
                    SnapId = snapId,
                    DeltaFromUtc = deltaFromUtc,
                    FromUtc = fromUtc,
                    ToUtc = toUtc,
                    SearchContains = searchContains,
                    NormalizedContains = normalizedContains
                },
                cancellationToken: cancellationToken));

        List<DebtSummaryRowDto> items = [];
        decimal totalOpening = 0m;
        decimal totalIncrease = 0m;
        decimal totalDecrease = 0m;
        decimal totalClosing = 0m;

        foreach (DebtSummaryRawRow r in rows)
        {
            decimal opening = AccountingMath.RoundMoney(r.OpeningDebt);
            decimal inc = AccountingMath.RoundMoney(r.PeriodIncrease);
            decimal dec = AccountingMath.RoundMoney(r.PeriodDecrease);
            decimal closing = AccountingMath.RoundMoney(opening + inc - dec);

            if (filter.OnlyWithBalance && closing == 0m)
            {
                continue;
            }

            string partnerTypeLabel = r.PartnerType switch
            {
                "Customer" => "Khách hàng",
                "Supplier" => "Nhà cung cấp",
                "Both" => "KH & NCC",
                _ => r.PartnerType
            };

            items.Add(new DebtSummaryRowDto(
                r.PartnerId,
                r.PartnerCode,
                r.PartnerName,
                partnerTypeLabel,
                r.Phone,
                opening,
                inc,
                dec,
                closing));

            totalOpening = AccountingMath.RoundMoney(totalOpening + opening);
            totalIncrease = AccountingMath.RoundMoney(totalIncrease + inc);
            totalDecrease = AccountingMath.RoundMoney(totalDecrease + dec);
            totalClosing = AccountingMath.RoundMoney(totalClosing + closing);
        }

        bool isReconciled = totalClosing == AccountingMath.RoundMoney(totalOpening + totalIncrease - totalDecrease);

        return new DebtSummaryReportResponse(
            filter.DebtType,
            fromUtc,
            toUtc,
            totalOpening,
            totalIncrease,
            totalDecrease,
            totalClosing,
            isReconciled,
            items);
    }

    public async Task<PartnerDebtLedgerResponse> GetPartnerLedgerAsync(
        Guid partnerId,
        DebtType debtType,
        DateTimeOffset? fromDate,
        DateTimeOffset? toDate,
        CancellationToken cancellationToken = default)
    {
        (DateTimeOffset fromUtc, DateTimeOffset toUtc) = ResolveDateWindow(fromDate, toDate);
        string debtTypeStr = debtType.ToString();

        await using DbConnection conn = await connectionFactory.CreateOpenConnectionAsync(cancellationToken);

        PartnerMetaRow? partner = await conn.QueryFirstOrDefaultAsync<PartnerMetaRow>(
            new CommandDefinition(
                """
                SELECT "Id", "Code", "Name", "Phone", "Address"
                FROM "Partners"
                WHERE "Id" = @PartnerId
                LIMIT 1;
                """,
                new { PartnerId = partnerId },
                cancellationToken: cancellationToken))
            ?? throw new NotFoundException($"Không tìm thấy đối tác với ID '{partnerId}'.");

        ActivePeriodSnapshotRow? snapshot = await FindActiveSnapshotAsync(conn, fromUtc, cancellationToken);
        Guid snapId = snapshot?.Id ?? Guid.Empty;
        DateTimeOffset deltaFromUtc = snapshot?.CutoffUtc ?? new DateTimeOffset(1000, 1, 1, 0, 0, 0, TimeSpan.Zero);

        decimal openingDebt = AccountingMath.RoundMoney(await conn.ExecuteScalarAsync<decimal>(
            new CommandDefinition(
                """
                SELECT COALESCE((
                           SELECT s."ClosingDebt"
                           FROM "PeriodDebtSnapshots" s
                           WHERE s."PeriodSnapshotId" = @SnapId
                             AND s."PartnerId" = @PartnerId
                             AND s."DebtType" = @DebtType
                       ), 0)
                     + COALESCE(SUM("AmountChange"), 0)
                FROM "DebtTransactions"
                WHERE "PartnerId" = @PartnerId
                  AND "DebtType" = @DebtType
                  AND "TransactionDate" >= @DeltaFromUtc
                  AND "TransactionDate" < @FromUtc;
                """,
                new
                {
                    PartnerId = partnerId,
                    DebtType = debtTypeStr,
                    SnapId = snapId,
                    DeltaFromUtc = deltaFromUtc,
                    FromUtc = fromUtc
                },
                cancellationToken: cancellationToken)));

        const string ledgerSql = """
            SELECT d."Id",
                   d."TransactionDate",
                   d."RefType",
                   d."RefId",
                   d."RefCode",
                   d."AmountChange",
                   @OpeningDebt + SUM(d."AmountChange") OVER (
                       ORDER BY d."TransactionDate", d."CreatedAt", d."Id"
                       ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW
                   ) AS "RunningBalance",
                   d."Notes",
                   d."CreatedBy"
            FROM "DebtTransactions" d
            WHERE d."PartnerId" = @PartnerId
              AND d."DebtType" = @DebtType
              AND d."TransactionDate" >= @FromUtc
              AND d."TransactionDate" <= @ToUtc
            ORDER BY d."TransactionDate", d."CreatedAt", d."Id";
            """;

        IEnumerable<DebtLedgerRawRow> rawEntries = await conn.QueryAsync<DebtLedgerRawRow>(
            new CommandDefinition(
                ledgerSql,
                new
                {
                    PartnerId = partnerId,
                    DebtType = debtTypeStr,
                    FromUtc = fromUtc,
                    ToUtc = toUtc,
                    OpeningDebt = openingDebt
                },
                cancellationToken: cancellationToken));

        List<DebtLedgerRawRow> rawList = rawEntries.AsList();

        List<Guid> salesInvoiceIds = [];
        List<Guid> purchaseInvoiceIds = [];
        List<Guid> salesReturnIds = [];
        List<Guid> purchaseReturnIds = [];

        foreach (DebtLedgerRawRow row in rawList)
        {
            DebtRefType refType = Enum.Parse<DebtRefType>(row.RefType, ignoreCase: true);
            switch (refType)
            {
                case DebtRefType.SalesInvoice:
                    salesInvoiceIds.Add(row.RefId);
                    break;
                case DebtRefType.PurchaseInvoice:
                    purchaseInvoiceIds.Add(row.RefId);
                    break;
                case DebtRefType.SalesReturn:
                    salesReturnIds.Add(row.RefId);
                    break;
                case DebtRefType.PurchaseReturn:
                    purchaseReturnIds.Add(row.RefId);
                    break;
            }
        }

        Dictionary<(DebtRefType RefType, Guid RefId), InvoiceDetailBundle> invoiceDetails =
            await LoadDocumentDetailsAsync(
                conn,
                salesInvoiceIds,
                purchaseInvoiceIds,
                salesReturnIds,
                purchaseReturnIds,
                cancellationToken);

        List<DebtLedgerEntryDto> entries = [];
        decimal periodIncrease = 0m;
        decimal periodDecrease = 0m;

        foreach (DebtLedgerRawRow row in rawList)
        {
            DebtRefType refType = Enum.Parse<DebtRefType>(row.RefType, ignoreCase: true);
            decimal change = AccountingMath.RoundMoney(row.AmountChange);
            decimal inc = change > 0m ? change : 0m;
            decimal dec = change < 0m ? -change : 0m;

            periodIncrease = AccountingMath.RoundMoney(periodIncrease + inc);
            periodDecrease = AccountingMath.RoundMoney(periodDecrease + dec);

            invoiceDetails.TryGetValue((refType, row.RefId), out InvoiceDetailBundle? detail);

            entries.Add(new DebtLedgerEntryDto(
                row.Id,
                row.TransactionDate,
                refType,
                MapRefTypeLabel(refType),
                row.RefId,
                row.RefCode,
                inc,
                dec,
                change,
                AccountingMath.RoundMoney(row.RunningBalance),
                row.Notes,
                row.CreatedBy,
                detail?.Discount ?? 0m,
                detail?.ExtraCost ?? 0m,
                detail?.Items));
        }

        decimal closingDebt = AccountingMath.RoundMoney(openingDebt + periodIncrease - periodDecrease);
        bool isReconciled = entries.Count == 0
            ? closingDebt == openingDebt
            : entries[^1].RunningBalance == closingDebt;

        return new PartnerDebtLedgerResponse(
            partner.Id,
            partner.Code,
            partner.Name,
            partner.Phone,
            partner.Address,
            debtType,
            fromUtc,
            toUtc,
            openingDebt,
            periodIncrease,
            periodDecrease,
            closingDebt,
            isReconciled,
            entries);
    }

    private (DateTimeOffset FromUtc, DateTimeOffset ToUtc) ResolveDateWindow(
        DateTimeOffset? fromDate,
        DateTimeOffset? toDate)
    {
        DateTimeOffset nowLocal = dateTimeProvider.UtcNow.ToOffset(TimeSpan.FromHours(7));
        DateTimeOffset defaultFrom = new DateTimeOffset(nowLocal.Year, nowLocal.Month, 1, 0, 0, 0, TimeSpan.FromHours(7)).ToUniversalTime();
        DateTimeOffset fromUtc = fromDate?.ToUniversalTime() ?? defaultFrom;
        DateTimeOffset toUtc = toDate?.ToUniversalTime() ?? dateTimeProvider.UtcNow;
        return (fromUtc, toUtc);
    }

    private static string MapRefTypeLabel(DebtRefType refType) => refType switch
    {
        DebtRefType.SalesInvoice => "Hóa đơn bán hàng",
        DebtRefType.PurchaseInvoice => "Phiếu nhập hàng",
        DebtRefType.CashVoucher => "Phiếu thu / chi",
        DebtRefType.CancelSalesInvoice => "Hủy hóa đơn bán",
        DebtRefType.CancelPurchaseInvoice => "Hủy phiếu nhập",
        DebtRefType.SalesReturn => "Khách trả hàng bán",
        DebtRefType.PurchaseReturn => "Trả hàng nhập NCC",
        DebtRefType.OpeningBalance => "Công nợ đầu kỳ",
        DebtRefType.Adjustment => "Điều chỉnh / Hủy thu chi",
        _ => refType.ToString()
    };

    private static async Task<ActivePeriodSnapshotRow?> FindActiveSnapshotAsync(
        DbConnection conn,
        DateTimeOffset fromUtc,
        CancellationToken cancellationToken)
    {
        return await conn.QueryFirstOrDefaultAsync<ActivePeriodSnapshotRow>(
            new CommandDefinition(
                """
                SELECT ps."Id", ps."CutoffUtc"
                FROM "PeriodSnapshots" ps
                WHERE ps."CutoffUtc" <= @FromUtc
                  AND ps."LockDate" <= (
                      SELECT MAX(pl."LockDate") FROM "PeriodLocks" pl WHERE pl."IsActive" = true
                  )
                ORDER BY ps."CutoffUtc" DESC
                LIMIT 1;
                """,
                new { FromUtc = fromUtc },
                cancellationToken: cancellationToken));
    }

    private sealed class ActivePeriodSnapshotRow
    {
        public Guid Id { get; init; }
        public DateTimeOffset CutoffUtc { get; init; }
    }

    private sealed class DebtSummaryRawRow
    {
        public Guid PartnerId { get; init; }
        public string PartnerCode { get; init; } = string.Empty;
        public string PartnerName { get; init; } = string.Empty;
        public string PartnerType { get; init; } = string.Empty;
        public string? Phone { get; init; }
        public decimal OpeningDebt { get; init; }
        public decimal PeriodIncrease { get; init; }
        public decimal PeriodDecrease { get; init; }
    }

    private sealed class PartnerMetaRow
    {
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string? Phone { get; init; }
        public string? Address { get; init; }
    }

    private static async Task<Dictionary<(DebtRefType RefType, Guid RefId), InvoiceDetailBundle>> LoadDocumentDetailsAsync(
        DbConnection conn,
        List<Guid> salesInvoiceIds,
        List<Guid> purchaseInvoiceIds,
        List<Guid> salesReturnIds,
        List<Guid> purchaseReturnIds,
        CancellationToken cancellationToken)
    {
        Dictionary<(DebtRefType RefType, Guid RefId), InvoiceDetailBundle> result = [];

        if (salesInvoiceIds.Count > 0)
        {
            const string salesSql = """
                SELECT i."SalesInvoiceId" AS "DocId",
                       inv."Discount" AS "InvoiceDiscount",
                       CAST(0 AS numeric(18, 2)) AS "InvoiceExtraCost",
                       i."Id",
                       i."ProductId",
                       p."Sku" AS "ProductSku",
                       p."Name" AS "ProductName",
                       COALESCE(u."Name", '') AS "UnitName",
                       p."Specification",
                       i."Quantity",
                       i."UnitPrice",
                       i."DiscountAmount",
                       i."TotalLineAmount",
                       i."Notes"
                FROM "SalesInvoiceItems" i
                INNER JOIN "SalesInvoices" inv ON inv."Id" = i."SalesInvoiceId"
                INNER JOIN "Products" p ON p."Id" = i."ProductId"
                LEFT JOIN "Units" u ON u."Id" = p."UnitId"
                WHERE i."SalesInvoiceId" = ANY(@Ids)
                ORDER BY i."SalesInvoiceId", i."Id";
                """;
            IEnumerable<DocumentItemRawRow> rows = await conn.QueryAsync<DocumentItemRawRow>(
                new CommandDefinition(salesSql, new { Ids = salesInvoiceIds.Distinct().ToArray() }, cancellationToken: cancellationToken));
            AppendGroupedItems(result, DebtRefType.SalesInvoice, rows);
        }

        if (purchaseInvoiceIds.Count > 0)
        {
            const string purchaseSql = """
                SELECT i."PurchaseInvoiceId" AS "DocId",
                       inv."Discount" AS "InvoiceDiscount",
                       inv."ExtraCost" AS "InvoiceExtraCost",
                       i."Id",
                       i."ProductId",
                       p."Sku" AS "ProductSku",
                       p."Name" AS "ProductName",
                       COALESCE(u."Name", '') AS "UnitName",
                       p."Specification",
                       i."Quantity",
                       i."UnitPrice",
                       i."DiscountAmount",
                       i."TotalLineAmount",
                       i."Notes"
                FROM "PurchaseInvoiceItems" i
                INNER JOIN "PurchaseInvoices" inv ON inv."Id" = i."PurchaseInvoiceId"
                INNER JOIN "Products" p ON p."Id" = i."ProductId"
                LEFT JOIN "Units" u ON u."Id" = p."UnitId"
                WHERE i."PurchaseInvoiceId" = ANY(@Ids)
                ORDER BY i."PurchaseInvoiceId", i."Id";
                """;
            IEnumerable<DocumentItemRawRow> rows = await conn.QueryAsync<DocumentItemRawRow>(
                new CommandDefinition(purchaseSql, new { Ids = purchaseInvoiceIds.Distinct().ToArray() }, cancellationToken: cancellationToken));
            AppendGroupedItems(result, DebtRefType.PurchaseInvoice, rows);
        }

        if (salesReturnIds.Count > 0)
        {
            const string salesReturnSql = """
                SELECT i."SalesReturnId" AS "DocId",
                       CAST(0 AS numeric(18, 2)) AS "InvoiceDiscount",
                       CAST(0 AS numeric(18, 2)) AS "InvoiceExtraCost",
                       i."Id",
                       i."ProductId",
                       p."Sku" AS "ProductSku",
                       p."Name" AS "ProductName",
                       COALESCE(u."Name", '') AS "UnitName",
                       p."Specification",
                       i."Quantity",
                       i."UnitPrice",
                       CAST(0 AS numeric(18, 2)) AS "DiscountAmount",
                       i."TotalLineAmount",
                       i."Notes"
                FROM "SalesReturnItems" i
                INNER JOIN "Products" p ON p."Id" = i."ProductId"
                LEFT JOIN "Units" u ON u."Id" = p."UnitId"
                WHERE i."SalesReturnId" = ANY(@Ids)
                ORDER BY i."SalesReturnId", i."Id";
                """;
            IEnumerable<DocumentItemRawRow> rows = await conn.QueryAsync<DocumentItemRawRow>(
                new CommandDefinition(salesReturnSql, new { Ids = salesReturnIds.Distinct().ToArray() }, cancellationToken: cancellationToken));
            AppendGroupedItems(result, DebtRefType.SalesReturn, rows);
        }

        if (purchaseReturnIds.Count > 0)
        {
            const string purchaseReturnSql = """
                SELECT i."PurchaseReturnId" AS "DocId",
                       CAST(0 AS numeric(18, 2)) AS "InvoiceDiscount",
                       CAST(0 AS numeric(18, 2)) AS "InvoiceExtraCost",
                       i."Id",
                       i."ProductId",
                       p."Sku" AS "ProductSku",
                       p."Name" AS "ProductName",
                       COALESCE(u."Name", '') AS "UnitName",
                       p."Specification",
                       i."Quantity",
                       i."ReturnUnitCost" AS "UnitPrice",
                       CAST(0 AS numeric(18, 2)) AS "DiscountAmount",
                       i."TotalLineAmount",
                       i."Notes"
                FROM "PurchaseReturnItems" i
                INNER JOIN "Products" p ON p."Id" = i."ProductId"
                LEFT JOIN "Units" u ON u."Id" = p."UnitId"
                WHERE i."PurchaseReturnId" = ANY(@Ids)
                ORDER BY i."PurchaseReturnId", i."Id";
                """;
            IEnumerable<DocumentItemRawRow> rows = await conn.QueryAsync<DocumentItemRawRow>(
                new CommandDefinition(purchaseReturnSql, new { Ids = purchaseReturnIds.Distinct().ToArray() }, cancellationToken: cancellationToken));
            AppendGroupedItems(result, DebtRefType.PurchaseReturn, rows);
        }

        return result;
    }

    private static void AppendGroupedItems(
        Dictionary<(DebtRefType RefType, Guid RefId), InvoiceDetailBundle> target,
        DebtRefType refType,
        IEnumerable<DocumentItemRawRow> rows)
    {
        foreach (DocumentItemRawRow r in rows)
        {
            (DebtRefType, Guid) key = (refType, r.DocId);
            if (!target.TryGetValue(key, out InvoiceDetailBundle? bundle))
            {
                bundle = new InvoiceDetailBundle(
                    AccountingMath.RoundMoney(r.InvoiceDiscount),
                    AccountingMath.RoundMoney(r.InvoiceExtraCost),
                    []);
                target[key] = bundle;
            }

            bundle.Items.Add(new DebtLedgerInvoiceItemDto(
                r.Id,
                r.ProductId,
                r.ProductSku,
                r.ProductName,
                r.UnitName,
                r.Specification,
                r.Quantity,
                r.UnitPrice,
                AccountingMath.RoundMoney(r.DiscountAmount),
                AccountingMath.RoundMoney(r.TotalLineAmount),
                r.Notes));
        }
    }

    private sealed record InvoiceDetailBundle(
        decimal Discount,
        decimal ExtraCost,
        List<DebtLedgerInvoiceItemDto> Items);

    private sealed class DocumentItemRawRow
    {
        public Guid DocId { get; init; }
        public decimal InvoiceDiscount { get; init; }
        public decimal InvoiceExtraCost { get; init; }
        public Guid Id { get; init; }
        public Guid ProductId { get; init; }
        public string ProductSku { get; init; } = string.Empty;
        public string ProductName { get; init; } = string.Empty;
        public string UnitName { get; init; } = string.Empty;
        public string? Specification { get; init; }
        public decimal Quantity { get; init; }
        public decimal UnitPrice { get; init; }
        public decimal DiscountAmount { get; init; }
        public decimal TotalLineAmount { get; init; }
        public string? Notes { get; init; }
    }

    private sealed class DebtLedgerRawRow
    {
        public Guid Id { get; init; }
        public DateTimeOffset TransactionDate { get; init; }
        public string RefType { get; init; } = string.Empty;
        public Guid RefId { get; init; }
        public string RefCode { get; init; } = string.Empty;
        public decimal AmountChange { get; init; }
        public decimal RunningBalance { get; init; }
        public string? Notes { get; init; }
        public string CreatedBy { get; init; } = string.Empty;
    }
}
