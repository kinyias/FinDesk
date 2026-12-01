using System.Data;
using Accounting.Application.Features.Catalog;
using Accounting.Domain.Common;
using Dapper;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Accounting.Infrastructure.Persistence.Queries;

public sealed class ProductQuickSearchRepository(IConfiguration configuration) : IProductQuickSearchQuery
{
    public async Task<IReadOnlyList<ProductQuickSearchDto>> SearchAsync(
        string query,
        bool includeCost,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        string connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Thiếu ConnectionStrings:DefaultConnection.");

        string raw = query.Trim();
        string normalized = VietnameseTextNormalizer.Normalize(raw);
        string skuPrefix = $"{raw}%";
        string skuContains = $"%{raw}%";
        string normalizedPrefix = $"{normalized}%";
        string normalizedContains = $"%{normalized}%";

        const string sql = """
            WITH matched AS (
                SELECT p."Id", p."Sku", p."Barcode", p."Name", u."Name" AS "UnitName",
                       p."DefaultSalePrice", p."CurrentAvgCost", p."CurrentStock", p."Specification",
                       p."NormalizedName",
                       0 AS "Rank"
                FROM "Products" p
                INNER JOIN "Units" u ON p."UnitId" = u."Id"
                WHERE p."IsActive" = true AND p."Barcode" = @ExactTerm

                UNION ALL

                SELECT p."Id", p."Sku", p."Barcode", p."Name", u."Name" AS "UnitName",
                       p."DefaultSalePrice", p."CurrentAvgCost", p."CurrentStock", p."Specification",
                       p."NormalizedName",
                       CASE
                           WHEN upper(p."Sku") = upper(@ExactTerm) THEN 1
                           WHEN p."Sku" ILIKE @SkuPrefix THEN 2
                           ELSE 3
                       END AS "Rank"
                FROM "Products" p
                INNER JOIN "Units" u ON p."UnitId" = u."Id"
                WHERE p."IsActive" = true AND p."Sku" ILIKE @SkuContains

                UNION ALL

                SELECT p."Id", p."Sku", p."Barcode", p."Name", u."Name" AS "UnitName",
                       p."DefaultSalePrice", p."CurrentAvgCost", p."CurrentStock", p."Specification",
                       p."NormalizedName",
                       CASE
                           WHEN p."NormalizedName" LIKE @NormalizedPrefix THEN 4
                           ELSE 5
                       END AS "Rank"
                FROM "Products" p
                INNER JOIN "Units" u ON p."UnitId" = u."Id"
                WHERE p."IsActive" = true AND p."NormalizedName" ILIKE @NormalizedContains
            ),
            dedup AS (
                SELECT DISTINCT ON ("Id")
                       "Id", "Sku", "Barcode", "Name", "UnitName",
                       "DefaultSalePrice", "CurrentAvgCost", "CurrentStock", "Specification", "Rank"
                FROM matched
                ORDER BY "Id", "Rank"
            )
            SELECT "Id", "Sku", "Barcode", "Name", "UnitName",
                   "DefaultSalePrice", "CurrentAvgCost", "CurrentStock", "Specification"
            FROM dedup
            ORDER BY "Rank", "Sku"
            LIMIT @Limit;
            """;

        await using NpgsqlConnection conn = new(connectionString);
        await conn.OpenAsync(cancellationToken);

        IEnumerable<ProductQuickSearchRow> rows = await conn.QueryAsync<ProductQuickSearchRow>(
            new CommandDefinition(
                sql,
                new
                {
                    ExactTerm = raw,
                    SkuPrefix = skuPrefix,
                    SkuContains = skuContains,
                    NormalizedPrefix = normalizedPrefix,
                    NormalizedContains = normalizedContains,
                    Limit = limit
                },
                cancellationToken: cancellationToken));

        return rows.Select(r => new ProductQuickSearchDto(
            r.Id,
            r.Sku,
            r.Barcode,
            r.Name,
            r.UnitName,
            r.DefaultSalePrice,
            includeCost ? r.CurrentAvgCost : null,
            r.CurrentStock,
            r.Specification)).ToList();
    }

    private sealed class ProductQuickSearchRow
    {
        public Guid Id { get; init; }
        public string Sku { get; init; } = string.Empty;
        public string? Barcode { get; init; }
        public string Name { get; init; } = string.Empty;
        public string UnitName { get; init; } = string.Empty;
        public decimal DefaultSalePrice { get; init; }
        public decimal CurrentAvgCost { get; init; }
        public decimal CurrentStock { get; init; }
        public string? Specification { get; init; }
    }
}
