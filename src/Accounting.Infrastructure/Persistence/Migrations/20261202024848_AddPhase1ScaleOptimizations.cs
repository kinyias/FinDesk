using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPhase1ScaleOptimizations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SalesReturnItems_SalesReturnId",
                table: "SalesReturnItems");

            migrationBuilder.DropIndex(
                name: "IX_SalesInvoiceItems_SalesInvoiceId",
                table: "SalesInvoiceItems");

            migrationBuilder.CreateTable(
                name: "DocumentSequences",
                columns: table => new
                {
                    PrefixKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    LastNumber = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentSequences", x => x.PrefixKey);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturnItems_SalesReturnId",
                table: "SalesReturnItems",
                column: "SalesReturnId")
                .Annotation("Npgsql:IndexInclude", new[] { "ProductId", "Quantity", "UnitCostSnapshot", "TotalLineAmount" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesInvoices_OpenDebt_Customer_Date",
                table: "SalesInvoices",
                columns: new[] { "CustomerId", "InvoiceDate", "CreatedAt" },
                filter: "\"Status\" = 'Completed' AND \"TotalAmount\" > \"PaidAmount\"");

            migrationBuilder.CreateIndex(
                name: "IX_SalesInvoiceItems_SalesInvoiceId",
                table: "SalesInvoiceItems",
                column: "SalesInvoiceId")
                .Annotation("Npgsql:IndexInclude", new[] { "ProductId", "Quantity", "UnitCostSnapshot", "TotalLineAmount" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_OpenDebt_Supplier_Date",
                table: "PurchaseInvoices",
                columns: new[] { "SupplierId", "InvoiceDate", "CreatedAt" },
                filter: "\"Status\" = 'Completed' AND \"TotalAmount\" > \"PaidAmount\"");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryTransactions_Active_Product_Date_Desc",
                table: "InventoryTransactions",
                columns: new[] { "ProductId", "TransactionDate", "CreatedAt", "Id" },
                descending: new[] { false, true, true, true },
                filter: "\"IsVoided\" = false")
                .Annotation("Npgsql:IndexInclude", new[] { "QtyChange", "TotalCostChange", "BalanceQtyAfter", "AvgCostAfter" });

            migrationBuilder.CreateIndex(
                name: "IX_CashVouchers_Completed_Type_Date",
                table: "CashVouchers",
                columns: new[] { "VoucherType", "VoucherDate" },
                filter: "\"Status\" = 'Completed'")
                .Annotation("Npgsql:IndexInclude", new[] { "Amount", "PaymentMethod" });

            migrationBuilder.CreateIndex(
                name: "IX_CashVouchers_ReferenceInvoiceId",
                table: "CashVouchers",
                column: "ReferenceInvoiceId",
                filter: "\"ReferenceInvoiceId\" IS NOT NULL");

            migrationBuilder.Sql(
                """
                INSERT INTO "DocumentSequences" ("PrefixKey", "LastNumber", "UpdatedAt")
                SELECT prefix_key, MAX(suffix_num), NOW()
                FROM (
                    SELECT substring("Code" FROM '^(HD-[0-9]{6}-)') AS prefix_key,
                           substring("Code" FROM '^HD-[0-9]{6}-([0-9]+)$')::int AS suffix_num
                    FROM "SalesInvoices"
                    WHERE "Code" ~ '^HD-[0-9]{6}-[0-9]+$'
                    UNION ALL
                    SELECT substring("Code" FROM '^(PN-[0-9]{6}-)'),
                           substring("Code" FROM '^PN-[0-9]{6}-([0-9]+)$')::int
                    FROM "PurchaseInvoices"
                    WHERE "Code" ~ '^PN-[0-9]{6}-[0-9]+$'
                    UNION ALL
                    SELECT substring("Code" FROM '^(THB-[0-9]{6}-)'),
                           substring("Code" FROM '^THB-[0-9]{6}-([0-9]+)$')::int
                    FROM "SalesReturns"
                    WHERE "Code" ~ '^THB-[0-9]{6}-[0-9]+$'
                    UNION ALL
                    SELECT substring("Code" FROM '^(THN-[0-9]{6}-)'),
                           substring("Code" FROM '^THN-[0-9]{6}-([0-9]+)$')::int
                    FROM "PurchaseReturns"
                    WHERE "Code" ~ '^THN-[0-9]{6}-[0-9]+$'
                    UNION ALL
                    SELECT substring("Code" FROM '^((?:PT|PC)-[0-9]{6}-)'),
                           substring("Code" FROM '^(?:PT|PC)-[0-9]{6}-([0-9]+)$')::int
                    FROM "CashVouchers"
                    WHERE "Code" ~ '^(PT|PC)-[0-9]{6}-[0-9]+$'
                    UNION ALL
                    SELECT 'SP-',
                           substring("Sku" FROM '^SP-([0-9]+)$')::int
                    FROM "Products"
                    WHERE "Sku" ~ '^SP-[0-9]+$'
                    UNION ALL
                    SELECT substring("Code" FROM '^((?:KH|NCC)-)'),
                           substring("Code" FROM '^(?:KH|NCC)-([0-9]+)$')::int
                    FROM "Partners"
                    WHERE "Code" ~ '^(KH|NCC)-[0-9]+$'
                ) seeded
                WHERE prefix_key IS NOT NULL AND suffix_num IS NOT NULL
                GROUP BY prefix_key
                ON CONFLICT ("PrefixKey")
                DO UPDATE SET
                    "LastNumber" = GREATEST("DocumentSequences"."LastNumber", EXCLUDED."LastNumber"),
                    "UpdatedAt" = NOW();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DocumentSequences");

            migrationBuilder.DropIndex(
                name: "IX_SalesReturnItems_SalesReturnId",
                table: "SalesReturnItems");

            migrationBuilder.DropIndex(
                name: "IX_SalesInvoices_OpenDebt_Customer_Date",
                table: "SalesInvoices");

            migrationBuilder.DropIndex(
                name: "IX_SalesInvoiceItems_SalesInvoiceId",
                table: "SalesInvoiceItems");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoices_OpenDebt_Supplier_Date",
                table: "PurchaseInvoices");

            migrationBuilder.DropIndex(
                name: "IX_InventoryTransactions_Active_Product_Date_Desc",
                table: "InventoryTransactions");

            migrationBuilder.DropIndex(
                name: "IX_CashVouchers_Completed_Type_Date",
                table: "CashVouchers");

            migrationBuilder.DropIndex(
                name: "IX_CashVouchers_ReferenceInvoiceId",
                table: "CashVouchers");

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturnItems_SalesReturnId",
                table: "SalesReturnItems",
                column: "SalesReturnId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesInvoiceItems_SalesInvoiceId",
                table: "SalesInvoiceItems",
                column: "SalesInvoiceId");
        }
    }
}
