using Accounting.Domain.Enums;
using Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class SchemaAndMigrationTests(FinDeskWebApplicationFactory factory)
{
    [Fact]
    public async Task InitialMigration_CreatesAll17TablesWithExactDecimalPrecisionsAndNoFloats()
    {
        await using NpgsqlConnection conn = new(FinDeskWebApplicationFactory.TestConnectionString);
        await conn.OpenAsync();

        string[] expectedTables =
        [
            "Categories",
            "Units",
            "Products",
            "Partners",
            "PurchaseInvoices",
            "PurchaseInvoiceItems",
            "PurchaseReturns",
            "PurchaseReturnItems",
            "SalesInvoices",
            "SalesInvoiceItems",
            "SalesReturns",
            "SalesReturnItems",
            "StocktakeVouchers",
            "StocktakeVoucherItems",
            "CashVouchers",
            "CashVoucherAllocations",
            "InventoryTransactions",
            "DebtTransactions",
            "Roles",
            "Users",
            "RefreshTokens",
            "SystemSettings",
            "AuditLogs",
            "PeriodLocks",
            "PeriodSnapshots",
            "PeriodInventorySnapshots",
            "PeriodDebtSnapshots",
            "PeriodCashSnapshots"
        ];

        List<string> actualTables = [];
        await using (NpgsqlCommand cmd = new(
            """
            SELECT table_name
            FROM information_schema.tables
            WHERE table_schema = 'public' AND table_type = 'BASE TABLE'
            """, conn))
        await using (NpgsqlDataReader reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                actualTables.Add(reader.GetString(0));
            }
        }

        foreach (string table in expectedTables)
        {
            Assert.Contains(table, actualTables);
        }

        // Kiểm tra không có cột kiểu float/double (real / double precision) và mọi cột numeric đều đúng (18,2) hoặc (18,4)
        List<(string Table, string Column, string DataType, int? Precision, int? Scale)> numericColumns = [];
        await using (NpgsqlCommand cmd = new(
            """
            SELECT table_name, column_name, data_type, numeric_precision, numeric_scale
            FROM information_schema.columns
            WHERE table_schema = 'public'
              AND data_type IN ('numeric', 'real', 'double precision')
            """, conn))
        await using (NpgsqlDataReader reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                numericColumns.Add((
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetInt32(3),
                    reader.IsDBNull(4) ? null : reader.GetInt32(4)));
            }
        }

        Assert.DoesNotContain(numericColumns, c => c.DataType is "real" or "double precision");
        Assert.NotEmpty(numericColumns);

        HashSet<(string Table, string Column)> expectedScale4 =
        [
            ("Products", "DefaultSalePrice"),
            ("Products", "CurrentAvgCost"),
            ("Products", "CurrentStock"),
            ("Products", "MinStock"),
            ("PurchaseInvoiceItems", "Quantity"),
            ("PurchaseInvoiceItems", "UnitPrice"),
            ("PurchaseInvoiceItems", "NetUnitCost"),
            ("PurchaseReturnItems", "Quantity"),
            ("PurchaseReturnItems", "ReturnUnitCost"),
            ("SalesInvoiceItems", "Quantity"),
            ("SalesInvoiceItems", "UnitPrice"),
            ("SalesInvoiceItems", "UnitCostSnapshot"),
            ("SalesReturnItems", "Quantity"),
            ("SalesReturnItems", "UnitPrice"),
            ("SalesReturnItems", "UnitCostSnapshot"),
            ("StocktakeVoucherItems", "SystemQty"),
            ("StocktakeVoucherItems", "ActualQty"),
            ("StocktakeVoucherItems", "VarianceQty"),
            ("StocktakeVoucherItems", "UnitCost"),
            ("InventoryTransactions", "QtyChange"),
            ("InventoryTransactions", "UnitCost"),
            ("InventoryTransactions", "BalanceQtyAfter"),
            ("InventoryTransactions", "AvgCostAfter"),
            ("PeriodInventorySnapshots", "ClosingQty")
        ];

        foreach (var col in numericColumns)
        {
            Assert.Equal(18, col.Precision);
            int expectedScale = expectedScale4.Contains((col.Table, col.Column)) ? 4 : 2;
            Assert.Equal(expectedScale, col.Scale);
        }
    }

    [Fact]
    public async Task Seeder_CreatesDefaultRolesAdminUnitsAndBlockNegativeStockSetting()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AccountingDbContext dbContext = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        var roles = await dbContext.Roles.AsNoTracking().ToListAsync();
        Assert.Contains(roles, r => r.RoleCode == UserRole.Admin && r.CanViewCostAndProfit);
        Assert.Contains(roles, r => r.RoleCode == UserRole.Accountant && r.CanViewCostAndProfit);
        Assert.Contains(roles, r => r.RoleCode == UserRole.SalesStaff && !r.CanViewCostAndProfit);

        var admin = await dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedUsername == "admin");
        Assert.NotNull(admin);
        Assert.StartsWith("$argon2id$", admin.PasswordHash, StringComparison.Ordinal);

        var allowNegativeStock = await dbContext.SystemSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == "AllowNegativeStock");
        Assert.NotNull(allowNegativeStock);
        Assert.Equal("false", allowNegativeStock.Value);

        Assert.True(await dbContext.Units.CountAsync() >= 5);
    }
}
