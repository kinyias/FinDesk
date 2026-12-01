using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReportLedgerIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_InventoryTransactions_IsVoided_TransactionDate_ProductId",
                table: "InventoryTransactions",
                columns: new[] { "IsVoided", "TransactionDate", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_DebtTransactions_DebtType_PartnerId_TransactionDate_Id",
                table: "DebtTransactions",
                columns: new[] { "DebtType", "PartnerId", "TransactionDate", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InventoryTransactions_IsVoided_TransactionDate_ProductId",
                table: "InventoryTransactions");

            migrationBuilder.DropIndex(
                name: "IX_DebtTransactions_DebtType_PartnerId_TransactionDate_Id",
                table: "DebtTransactions");
        }
    }
}
