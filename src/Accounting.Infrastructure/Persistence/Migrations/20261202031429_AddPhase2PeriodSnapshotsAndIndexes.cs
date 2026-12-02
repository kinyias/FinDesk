using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPhase2PeriodSnapshotsAndIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PeriodSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LockDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CutoffUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    PeriodLockId = table.Column<Guid>(type: "uuid", nullable: true),
                    GeneratedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    GeneratedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    InventoryRowCount = table.Column<int>(type: "integer", nullable: false),
                    DebtRowCount = table.Column<int>(type: "integer", nullable: false),
                    CashRowCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PeriodSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PeriodSnapshots_PeriodLocks_PeriodLockId",
                        column: x => x.PeriodLockId,
                        principalTable: "PeriodLocks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PeriodCashSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PeriodSnapshotId = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentMethod = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ClosingBalance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PeriodCashSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PeriodCashSnapshots_PeriodSnapshots_PeriodSnapshotId",
                        column: x => x.PeriodSnapshotId,
                        principalTable: "PeriodSnapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PeriodDebtSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PeriodSnapshotId = table.Column<Guid>(type: "uuid", nullable: false),
                    PartnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    DebtType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ClosingDebt = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PeriodDebtSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PeriodDebtSnapshots_Partners_PartnerId",
                        column: x => x.PartnerId,
                        principalTable: "Partners",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PeriodDebtSnapshots_PeriodSnapshots_PeriodSnapshotId",
                        column: x => x.PeriodSnapshotId,
                        principalTable: "PeriodSnapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PeriodInventorySnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PeriodSnapshotId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClosingQty = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ClosingValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ClosingAvgCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PeriodInventorySnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PeriodInventorySnapshots_PeriodSnapshots_PeriodSnapshotId",
                        column: x => x.PeriodSnapshotId,
                        principalTable: "PeriodSnapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PeriodInventorySnapshots_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_ExpiresAt",
                table: "RefreshTokens",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_EntityName_Timestamp",
                table: "AuditLogs",
                columns: new[] { "EntityName", "Timestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_Timestamp_MachineName",
                table: "AuditLogs",
                columns: new[] { "Timestamp", "MachineName" });

            migrationBuilder.CreateIndex(
                name: "IX_PeriodCashSnapshots_PeriodSnapshotId_PaymentMethod",
                table: "PeriodCashSnapshots",
                columns: new[] { "PeriodSnapshotId", "PaymentMethod" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PeriodDebtSnapshots_PartnerId",
                table: "PeriodDebtSnapshots",
                column: "PartnerId");

            migrationBuilder.CreateIndex(
                name: "IX_PeriodDebtSnapshots_PeriodSnapshotId_DebtType_PartnerId",
                table: "PeriodDebtSnapshots",
                columns: new[] { "PeriodSnapshotId", "DebtType", "PartnerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PeriodInventorySnapshots_PeriodSnapshotId_ProductId",
                table: "PeriodInventorySnapshots",
                columns: new[] { "PeriodSnapshotId", "ProductId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PeriodInventorySnapshots_ProductId",
                table: "PeriodInventorySnapshots",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_PeriodSnapshots_CutoffUtc",
                table: "PeriodSnapshots",
                column: "CutoffUtc");

            migrationBuilder.CreateIndex(
                name: "IX_PeriodSnapshots_LockDate",
                table: "PeriodSnapshots",
                column: "LockDate",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PeriodSnapshots_PeriodLockId",
                table: "PeriodSnapshots",
                column: "PeriodLockId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PeriodCashSnapshots");

            migrationBuilder.DropTable(
                name: "PeriodDebtSnapshots");

            migrationBuilder.DropTable(
                name: "PeriodInventorySnapshots");

            migrationBuilder.DropTable(
                name: "PeriodSnapshots");

            migrationBuilder.DropIndex(
                name: "IX_RefreshTokens_ExpiresAt",
                table: "RefreshTokens");

            migrationBuilder.DropIndex(
                name: "IX_AuditLogs_EntityName_Timestamp",
                table: "AuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_AuditLogs_Timestamp_MachineName",
                table: "AuditLogs");
        }
    }
}
