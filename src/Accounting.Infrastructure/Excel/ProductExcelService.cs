using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Accounting.Application.Abstractions;
using Accounting.Application.Common;
using Accounting.Application.Common.Exceptions;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Partners;
using Accounting.Application.Features.SystemSettings;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Catalog;
using Accounting.Domain.Enums;
using Accounting.Infrastructure.Persistence;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;

namespace Accounting.Infrastructure.Excel;

public sealed class ProductExcelService(
    AccountingDbContext dbContext,
    IProductService productService,
    IPartnerService partnerService,
    ICurrentUserService currentUserService,
    IDateTimeProvider dateTimeProvider,
    IPeriodLockService periodLockService,
    IConfiguration configuration) : IProductExcelService
{
    public byte[] GenerateImportTemplate()
    {
        using XLWorkbook workbook = new();
        IXLWorksheet sheet = workbook.Worksheets.Add("DanhMucHangHoa");

        string[] headers =
        [
            "Mã hàng (SKU)",
            "Mã vạch (Barcode)",
            "Tên hàng hóa (*)",
            "Nhóm hàng",
            "Đơn vị tính (*)",
            "Giá bán",
            "Giá vốn đầu kỳ",
            "Tồn đầu kỳ",
            "Tồn tối thiểu",
            "Quy cách",
            "Ghi chú"
        ];

        for (int col = 1; col <= headers.Length; col++)
        {
            IXLCell cell = sheet.Cell(1, col);
            cell.Value = headers[col - 1];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0070F4");
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        }

        sheet.Row(1).Height = 26;
        sheet.SheetView.FreezeRows(1);

        // Dòng mẫu hướng dẫn nhập
        sheet.Cell(2, 1).Value = "SP-00001";
        sheet.Cell(2, 2).Value = "8938505974123";
        sheet.Cell(2, 3).Value = "Thép hộp mạ kẽm Hòa Phát 40x40x1.4";
        sheet.Cell(2, 4).Value = "Vật liệu xây dựng";
        sheet.Cell(2, 5).Value = "Cây";
        sheet.Cell(2, 6).Value = 215000m;
        sheet.Cell(2, 7).Value = 178000m;
        sheet.Cell(2, 8).Value = 50m;
        sheet.Cell(2, 9).Value = 10m;
        sheet.Cell(2, 10).Value = "6 mét / cây";
        sheet.Cell(2, 11).Value = "Hàng mẫu - có thể sửa hoặc xóa dòng này";

        sheet.Column(6).Style.NumberFormat.Format = "#,##0";
        sheet.Column(7).Style.NumberFormat.Format = "#,##0";
        sheet.Column(8).Style.NumberFormat.Format = "#,##0.####";
        sheet.Column(9).Style.NumberFormat.Format = "#,##0.####";

        sheet.Columns().AdjustToContents();

        using MemoryStream ms = new();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<ProductImportPreviewResponse> PreviewImportAsync(
        Stream excelStream,
        CancellationToken cancellationToken = default)
    {
        List<ParsedImportRow> parsed = ParseExcelRows(excelStream);
        IReadOnlyList<ProductImportRowPreviewDto> validated = await ValidateRowsAsync(parsed, cancellationToken);

        int validCount = validated.Count(r => r.IsValid);
        return new ProductImportPreviewResponse(
            validated.Count,
            validCount,
            validated.Count - validCount,
            validated);
    }

    public async Task<ProductImportConfirmResponse> ConfirmImportAsync(
        Stream excelStream,
        CancellationToken cancellationToken = default)
    {
        Stopwatch sw = Stopwatch.StartNew();

        List<ParsedImportRow> parsed = ParseExcelRows(excelStream);
        if (parsed.Count == 0)
        {
            throw new BusinessRuleException("File Excel không có dữ liệu hàng hóa nào để import.", "EXCEL_EMPTY");
        }

        IReadOnlyList<ProductImportRowPreviewDto> validated = await ValidateRowsAsync(parsed, cancellationToken);
        List<ProductImportRowPreviewDto> invalidRows = validated.Where(r => !r.IsValid).ToList();
        if (invalidRows.Count > 0)
        {
            string sample = string.Join("; ", invalidRows.Take(5).Select(r => $"Dòng {r.RowNumber}: {r.ErrorMessage}"));
            throw new BusinessRuleException(
                $"File Excel có {invalidRows.Count} dòng lỗi ({sample}). Vui lòng sửa trước khi xác nhận.",
                "EXCEL_VALIDATION_FAILED");
        }

        string connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Thiếu ConnectionStrings:DefaultConnection.");

        DateTimeOffset now = dateTimeProvider.UtcNow;
        if (validated.Any(r => AccountingMath.RoundQuantity(r.OpeningStock) > 0m))
        {
            await periodLockService.EnsureTransactionDateOpenAsync(
                now,
                "import hàng hóa có tồn kho đầu kỳ",
                cancellationToken);
        }

        string actor = currentUserService.Username;

        // Nạp danh mục & ĐVT đang hoạt động để resolve hoặc tạo mới
        Dictionary<string, Guid> unitMap = (await dbContext.Units
            .AsNoTracking()
            .Where(u => u.IsActive)
            .Select(u => new { u.NormalizedName, u.Id })
            .ToListAsync(cancellationToken))
            .GroupBy(u => u.NormalizedName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);

        Dictionary<string, Guid> categoryMap = (await dbContext.Categories
            .AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.ParentId != null)
            .ThenBy(c => c.Name)
            .Select(c => new { c.NormalizedName, c.Id })
            .ToListAsync(cancellationToken))
            .GroupBy(c => c.NormalizedName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);

        int autoSkuCount = validated.Count(r => string.IsNullOrWhiteSpace(r.Sku));
        int maxManualSp = 0;
        foreach (ProductImportRowPreviewDto row in validated)
        {
            if (!string.IsNullOrWhiteSpace(row.Sku) &&
                CodeSequenceHelper.TryExtractNumericSuffix(row.Sku.Trim().ToUpperInvariant(), "SP-", out int manualNum) &&
                manualNum > maxManualSp)
            {
                maxManualSp = manualNum;
            }
        }

        List<Unit> newUnits = [];
        List<Category> newCategories = [];

        foreach (ProductImportRowPreviewDto row in validated)
        {
            string unitNorm = VietnameseTextNormalizer.Normalize(row.UnitName);
            if (!unitMap.ContainsKey(unitNorm))
            {
                Unit newUnit = new()
                {
                    Name = row.UnitName.Trim(),
                    NormalizedName = unitNorm,
                    IsActive = true,
                    CreatedAt = now,
                    CreatedBy = actor
                };
                unitMap[unitNorm] = newUnit.Id;
                newUnits.Add(newUnit);
            }

            if (!string.IsNullOrWhiteSpace(row.CategoryName))
            {
                string catNorm = VietnameseTextNormalizer.Normalize(row.CategoryName);
                if (!categoryMap.ContainsKey(catNorm))
                {
                    Category newCat = new()
                    {
                        Name = row.CategoryName.Trim(),
                        NormalizedName = catNorm,
                        IsActive = true,
                        CreatedAt = now,
                        CreatedBy = actor
                    };
                    categoryMap[catNorm] = newCat.Id;
                    newCategories.Add(newCat);
                }
            }
        }

        await using NpgsqlConnection conn = new(connectionString);
        await conn.OpenAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        try
        {
            if (maxManualSp > 0)
            {
                await using NpgsqlCommand syncCmd = new(
                    """
                    INSERT INTO "DocumentSequences" ("PrefixKey", "LastNumber", "UpdatedAt")
                    VALUES ('SP-', @p_num, NOW())
                    ON CONFLICT ("PrefixKey")
                    DO UPDATE SET
                        "LastNumber" = GREATEST("DocumentSequences"."LastNumber", EXCLUDED."LastNumber"),
                        "UpdatedAt" = NOW();
                    """,
                    conn,
                    tx);
                syncCmd.Parameters.Add("p_num", NpgsqlDbType.Integer).Value = maxManualSp;
                await syncCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            int nextSkuSequence = 0;
            if (autoSkuCount > 0)
            {
                await using NpgsqlCommand seqCmd = new(
                    """
                    INSERT INTO "DocumentSequences" ("PrefixKey", "LastNumber", "UpdatedAt")
                    VALUES ('SP-', @p_count, NOW())
                    ON CONFLICT ("PrefixKey")
                    DO UPDATE SET
                        "LastNumber" = "DocumentSequences"."LastNumber" + @p_count,
                        "UpdatedAt" = NOW()
                    RETURNING "LastNumber";
                    """,
                    conn,
                    tx);
                seqCmd.Parameters.Add("p_count", NpgsqlDbType.Integer).Value = autoSkuCount;
                int lastNumber = Convert.ToInt32(await seqCmd.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
                nextSkuSequence = lastNumber - autoSkuCount;
            }

            List<PreparedProductRecord> prepared = new(validated.Count);
            foreach (ProductImportRowPreviewDto row in validated)
            {
                string sku = string.IsNullOrWhiteSpace(row.Sku)
                    ? CodeSequenceHelper.FormatSequenceCode("SP-", ++nextSkuSequence, 5)
                    : row.Sku.Trim().ToUpperInvariant();

                Guid unitId = unitMap[VietnameseTextNormalizer.Normalize(row.UnitName)];
                Guid? categoryId = !string.IsNullOrWhiteSpace(row.CategoryName)
                    ? categoryMap[VietnameseTextNormalizer.Normalize(row.CategoryName)]
                    : null;

                decimal openingStock = AccountingMath.RoundQuantity(row.OpeningStock);
                decimal openingCost = AccountingMath.RoundUnitPrice(row.OpeningCost);

                prepared.Add(new PreparedProductRecord(
                    Guid.CreateVersion7(),
                    sku,
                    string.IsNullOrWhiteSpace(row.Barcode) ? null : row.Barcode.Trim(),
                    row.Name.Trim(),
                    VietnameseTextNormalizer.Normalize(row.Name),
                    categoryId,
                    unitId,
                    AccountingMath.RoundUnitPrice(row.DefaultSalePrice),
                    openingStock > 0m || openingCost > 0m ? openingCost : 0m,
                    openingStock,
                    AccountingMath.RoundQuantity(row.MinStock),
                    string.IsNullOrWhiteSpace(row.Specification) ? null : row.Specification.Trim(),
                    string.IsNullOrWhiteSpace(row.Notes) ? null : row.Notes.Trim()));
            }
            if (newUnits.Count > 0)
            {
                await using NpgsqlBinaryImporter unitImporter = await conn.BeginBinaryImportAsync(
                    """COPY "Units" ("Id", "Name", "NormalizedName", "Description", "IsActive", "CreatedAt", "CreatedBy") FROM STDIN (FORMAT BINARY)""",
                    cancellationToken);

                foreach (Unit u in newUnits)
                {
                    await unitImporter.StartRowAsync(cancellationToken);
                    await unitImporter.WriteAsync(u.Id, NpgsqlDbType.Uuid, cancellationToken);
                    await unitImporter.WriteAsync(u.Name, NpgsqlDbType.Varchar, cancellationToken);
                    await unitImporter.WriteAsync(u.NormalizedName, NpgsqlDbType.Varchar, cancellationToken);
                    await unitImporter.WriteNullAsync(cancellationToken);
                    await unitImporter.WriteAsync(true, NpgsqlDbType.Boolean, cancellationToken);
                    await unitImporter.WriteAsync(now, NpgsqlDbType.TimestampTz, cancellationToken);
                    await unitImporter.WriteAsync(actor, NpgsqlDbType.Varchar, cancellationToken);
                }

                await unitImporter.CompleteAsync(cancellationToken);
            }

            if (newCategories.Count > 0)
            {
                await using NpgsqlBinaryImporter catImporter = await conn.BeginBinaryImportAsync(
                    """COPY "Categories" ("Id", "Name", "NormalizedName", "ParentId", "Description", "SortOrder", "IsActive", "CreatedAt", "CreatedBy") FROM STDIN (FORMAT BINARY)""",
                    cancellationToken);

                foreach (Category c in newCategories)
                {
                    await catImporter.StartRowAsync(cancellationToken);
                    await catImporter.WriteAsync(c.Id, NpgsqlDbType.Uuid, cancellationToken);
                    await catImporter.WriteAsync(c.Name, NpgsqlDbType.Varchar, cancellationToken);
                    await catImporter.WriteAsync(c.NormalizedName, NpgsqlDbType.Varchar, cancellationToken);
                    await catImporter.WriteNullAsync(cancellationToken);
                    await catImporter.WriteNullAsync(cancellationToken);
                    await catImporter.WriteAsync(0, NpgsqlDbType.Integer, cancellationToken);
                    await catImporter.WriteAsync(true, NpgsqlDbType.Boolean, cancellationToken);
                    await catImporter.WriteAsync(now, NpgsqlDbType.TimestampTz, cancellationToken);
                    await catImporter.WriteAsync(actor, NpgsqlDbType.Varchar, cancellationToken);
                }

                await catImporter.CompleteAsync(cancellationToken);
            }

            await using (NpgsqlBinaryImporter prodImporter = await conn.BeginBinaryImportAsync(
                """COPY "Products" ("Id", "Sku", "Barcode", "Name", "NormalizedName", "CategoryId", "UnitId", "DefaultSalePrice", "CurrentAvgCost", "CurrentStock", "MinStock", "Specification", "Notes", "IsActive", "CreatedAt", "CreatedBy") FROM STDIN (FORMAT BINARY)""",
                cancellationToken))
            {
                foreach (PreparedProductRecord p in prepared)
                {
                    await prodImporter.StartRowAsync(cancellationToken);
                    await prodImporter.WriteAsync(p.Id, NpgsqlDbType.Uuid, cancellationToken);
                    await prodImporter.WriteAsync(p.Sku, NpgsqlDbType.Varchar, cancellationToken);
                    if (p.Barcode is null)
                    {
                        await prodImporter.WriteNullAsync(cancellationToken);
                    }
                    else
                    {
                        await prodImporter.WriteAsync(p.Barcode, NpgsqlDbType.Varchar, cancellationToken);
                    }

                    await prodImporter.WriteAsync(p.Name, NpgsqlDbType.Varchar, cancellationToken);
                    await prodImporter.WriteAsync(p.NormalizedName, NpgsqlDbType.Varchar, cancellationToken);

                    if (p.CategoryId.HasValue)
                    {
                        await prodImporter.WriteAsync(p.CategoryId.Value, NpgsqlDbType.Uuid, cancellationToken);
                    }
                    else
                    {
                        await prodImporter.WriteNullAsync(cancellationToken);
                    }

                    await prodImporter.WriteAsync(p.UnitId, NpgsqlDbType.Uuid, cancellationToken);
                    await prodImporter.WriteAsync(p.DefaultSalePrice, NpgsqlDbType.Numeric, cancellationToken);
                    await prodImporter.WriteAsync(p.CurrentAvgCost, NpgsqlDbType.Numeric, cancellationToken);
                    await prodImporter.WriteAsync(p.CurrentStock, NpgsqlDbType.Numeric, cancellationToken);
                    await prodImporter.WriteAsync(p.MinStock, NpgsqlDbType.Numeric, cancellationToken);

                    if (p.Specification is null)
                    {
                        await prodImporter.WriteNullAsync(cancellationToken);
                    }
                    else
                    {
                        await prodImporter.WriteAsync(p.Specification, NpgsqlDbType.Varchar, cancellationToken);
                    }

                    if (p.Notes is null)
                    {
                        await prodImporter.WriteNullAsync(cancellationToken);
                    }
                    else
                    {
                        await prodImporter.WriteAsync(p.Notes, NpgsqlDbType.Varchar, cancellationToken);
                    }

                    await prodImporter.WriteAsync(true, NpgsqlDbType.Boolean, cancellationToken);
                    await prodImporter.WriteAsync(now, NpgsqlDbType.TimestampTz, cancellationToken);
                    await prodImporter.WriteAsync(actor, NpgsqlDbType.Varchar, cancellationToken);
                }

                await prodImporter.CompleteAsync(cancellationToken);
            }

            List<PreparedProductRecord> withOpeningStock = prepared.Where(p => p.CurrentStock > 0m).ToList();
            if (withOpeningStock.Count > 0)
            {
                await using NpgsqlBinaryImporter invImporter = await conn.BeginBinaryImportAsync(
                    """COPY "InventoryTransactions" ("Id", "ProductId", "TransactionDate", "RefType", "RefId", "RefCode", "QtyChange", "UnitCost", "TotalCostChange", "BalanceQtyAfter", "AvgCostAfter", "Notes", "IsVoided", "CreatedAt", "CreatedBy") FROM STDIN (FORMAT BINARY)""",
                    cancellationToken);

                string refType = InventoryRefType.Adjustment.ToString();
                foreach (PreparedProductRecord p in withOpeningStock)
                {
                    decimal totalCost = AccountingMath.RoundMoney(p.CurrentStock * p.CurrentAvgCost);
                    await invImporter.StartRowAsync(cancellationToken);
                    await invImporter.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid, cancellationToken);
                    await invImporter.WriteAsync(p.Id, NpgsqlDbType.Uuid, cancellationToken);
                    await invImporter.WriteAsync(now, NpgsqlDbType.TimestampTz, cancellationToken);
                    await invImporter.WriteAsync(refType, NpgsqlDbType.Varchar, cancellationToken);
                    await invImporter.WriteAsync(p.Id, NpgsqlDbType.Uuid, cancellationToken);
                    await invImporter.WriteAsync($"DK-{p.Sku}", NpgsqlDbType.Varchar, cancellationToken);
                    await invImporter.WriteAsync(p.CurrentStock, NpgsqlDbType.Numeric, cancellationToken);
                    await invImporter.WriteAsync(p.CurrentAvgCost, NpgsqlDbType.Numeric, cancellationToken);
                    await invImporter.WriteAsync(totalCost, NpgsqlDbType.Numeric, cancellationToken);
                    await invImporter.WriteAsync(p.CurrentStock, NpgsqlDbType.Numeric, cancellationToken);
                    await invImporter.WriteAsync(p.CurrentAvgCost, NpgsqlDbType.Numeric, cancellationToken);
                    await invImporter.WriteAsync("Import tồn đầu kỳ từ Excel", NpgsqlDbType.Varchar, cancellationToken);
                    await invImporter.WriteAsync(false, NpgsqlDbType.Boolean, cancellationToken);
                    await invImporter.WriteAsync(now, NpgsqlDbType.TimestampTz, cancellationToken);
                    await invImporter.WriteAsync(actor, NpgsqlDbType.Varchar, cancellationToken);
                }

                await invImporter.CompleteAsync(cancellationToken);
            }

            await tx.CommitAsync(cancellationToken);
            sw.Stop();

            return new ProductImportConfirmResponse(
                prepared.Count,
                newCategories.Count,
                newUnits.Count,
                sw.ElapsedMilliseconds);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<byte[]> ExportProductsAsync(
        ProductFilterRequest filter,
        bool includeCost,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ProductSummaryDto> items = await productService.SearchListAsync(filter, cancellationToken);
        ExcelExportGuard.EnsureRowLimit(items.Count, "Danh mục hàng hóa");

        using XLWorkbook workbook = new();
        IXLWorksheet sheet = workbook.Worksheets.Add("DanhMucHangHoa");

        List<string> headers =
        [
            "Mã hàng (SKU)",
            "Mã vạch",
            "Tên hàng hóa",
            "Nhóm hàng",
            "Đơn vị tính",
            "Giá bán"
        ];
        if (includeCost)
        {
            headers.Add("Giá vốn TB");
        }
        headers.AddRange(["Tồn kho", "Tồn tối thiểu", "Quy cách", "Trạng thái"]);

        for (int c = 1; c <= headers.Count; c++)
        {
            IXLCell cell = sheet.Cell(1, c);
            cell.Value = headers[c - 1];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0070F4");
        }
        sheet.Row(1).Height = 24;
        sheet.SheetView.FreezeRows(1);

        for (int i = 0; i < items.Count; i++)
        {
            ProductSummaryDto item = items[i];
            int row = i + 2;
            int col = 1;
            sheet.Cell(row, col++).Value = item.Sku;
            sheet.Cell(row, col++).Value = item.Barcode ?? string.Empty;
            sheet.Cell(row, col++).Value = item.Name;
            sheet.Cell(row, col++).Value = item.CategoryName ?? string.Empty;
            sheet.Cell(row, col++).Value = item.UnitName;

            IXLCell saleCell = sheet.Cell(row, col++);
            saleCell.Value = item.DefaultSalePrice;
            saleCell.Style.NumberFormat.Format = "#,##0";

            if (includeCost)
            {
                IXLCell costCell = sheet.Cell(row, col++);
                costCell.Value = item.CurrentAvgCost ?? 0m;
                costCell.Style.NumberFormat.Format = "#,##0";
            }

            IXLCell stockCell = sheet.Cell(row, col++);
            stockCell.Value = item.CurrentStock;
            stockCell.Style.NumberFormat.Format = "#,##0.####";

            IXLCell minCell = sheet.Cell(row, col++);
            minCell.Value = item.MinStock;
            minCell.Style.NumberFormat.Format = "#,##0.####";

            sheet.Cell(row, col++).Value = item.Specification ?? string.Empty;
            sheet.Cell(row, col).Value = item.IsActive ? "Đang kinh doanh" : "Ngừng bán";
        }

        ExcelExportGuard.AutoAdjustColumnsIfSafe(sheet, items.Count, headers.Count, 8.0, 42.0);
        using MemoryStream ms = new();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<byte[]> ExportPartnersAsync(
        PartnerFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<PartnerDto> items = await partnerService.GetListAsync(filter, cancellationToken);
        ExcelExportGuard.EnsureRowLimit(items.Count, "Danh mục đối tác");
        bool includePayable = currentUserService.CanViewCostAndProfit;

        using XLWorkbook workbook = new();
        IXLWorksheet sheet = workbook.Worksheets.Add("DanhMucDoiTac");

        List<string> headers =
        [
            "Mã đối tác",
            "Tên đối tác",
            "Phân loại",
            "Số điện thoại",
            "Địa chỉ",
            "Mã số thuế",
            "Nợ cần thu (KH)"
        ];
        if (includePayable)
        {
            headers.Add("Nợ cần trả (NCC)");
        }
        headers.Add("Trạng thái");

        for (int c = 1; c <= headers.Count; c++)
        {
            IXLCell cell = sheet.Cell(1, c);
            cell.Value = headers[c - 1];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0070F4");
        }
        sheet.Row(1).Height = 24;
        sheet.SheetView.FreezeRows(1);

        for (int i = 0; i < items.Count; i++)
        {
            PartnerDto p = items[i];
            int row = i + 2;
            int col = 1;
            sheet.Cell(row, col++).Value = p.Code;
            sheet.Cell(row, col++).Value = p.Name;
            sheet.Cell(row, col++).Value = p.PartnerTypeLabel;
            sheet.Cell(row, col++).Value = p.Phone ?? string.Empty;
            sheet.Cell(row, col++).Value = p.Address ?? string.Empty;
            sheet.Cell(row, col++).Value = p.TaxCode ?? string.Empty;

            IXLCell recCell = sheet.Cell(row, col++);
            recCell.Value = p.CurrentReceivable;
            recCell.Style.NumberFormat.Format = "#,##0";

            if (includePayable)
            {
                IXLCell payCell = sheet.Cell(row, col++);
                payCell.Value = p.CurrentPayable ?? 0m;
                payCell.Style.NumberFormat.Format = "#,##0";
            }

            sheet.Cell(row, col).Value = p.IsActive ? "Hoạt động" : "Ngừng hoạt động";
        }

        ExcelExportGuard.AutoAdjustColumnsIfSafe(sheet, items.Count, headers.Count, 8.0, 42.0);
        using MemoryStream ms = new();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    private static List<ParsedImportRow> ParseExcelRows(Stream excelStream)
    {
        if (excelStream.CanSeek)
        {
            excelStream.Position = 0;
        }

        using XLWorkbook workbook = new(excelStream);
        IXLWorksheet? sheet = workbook.Worksheets.FirstOrDefault();
        if (sheet is null)
        {
            return [];
        }

        int? lastRowUsed = sheet.LastRowUsed()?.RowNumber();
        if (lastRowUsed is null or < 2)
        {
            return [];
        }

        int lastRow = lastRowUsed.Value;
        List<ParsedImportRow> rows = new(Math.Max(0, lastRow - 1));

        for (int r = 2; r <= lastRow; r++)
        {
            IXLRow xlRow = sheet.Row(r);
            if (xlRow.IsEmpty())
            {
                continue;
            }

            rows.Add(new ParsedImportRow(
                r,
                GetTrimmedString(xlRow.Cell(1)),
                GetTrimmedString(xlRow.Cell(2)),
                GetTrimmedString(xlRow.Cell(3)),
                GetTrimmedString(xlRow.Cell(4)),
                GetTrimmedString(xlRow.Cell(5)),
                ParseDecimalCell(xlRow.Cell(6), 0m),
                ParseDecimalCell(xlRow.Cell(7), 0m),
                ParseDecimalCell(xlRow.Cell(8), 0m),
                ParseDecimalCell(xlRow.Cell(9), 0m),
                GetTrimmedString(xlRow.Cell(10)),
                GetTrimmedString(xlRow.Cell(11))));
        }

        return rows;
    }

    private async Task<IReadOnlyList<ProductImportRowPreviewDto>> ValidateRowsAsync(
        IReadOnlyList<ParsedImportRow> rows,
        CancellationToken cancellationToken)
    {
        var existing = await dbContext.Products
            .AsNoTracking()
            .Select(p => new { p.Sku, p.Barcode })
            .ToListAsync(cancellationToken);

        HashSet<string> dbSkus = existing
            .Select(x => x.Sku.ToUpperInvariant())
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> dbBarcodes = existing
            .Where(x => !string.IsNullOrWhiteSpace(x.Barcode))
            .Select(x => x.Barcode!.Trim())
            .ToHashSet(StringComparer.Ordinal);

        HashSet<string> fileSkus = new(StringComparer.Ordinal);
        HashSet<string> fileBarcodes = new(StringComparer.Ordinal);

        List<ProductImportRowPreviewDto> results = new(rows.Count);

        foreach (ParsedImportRow row in rows)
        {
            List<string> errors = [];
            string sku = row.Sku?.Trim().ToUpperInvariant() ?? string.Empty;
            string barcode = row.Barcode?.Trim() ?? string.Empty;
            string name = row.Name?.Trim() ?? string.Empty;
            string unit = row.UnitName?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add("Thiếu Tên hàng hóa");
            }
            else if (name.Length > 250)
            {
                errors.Add("Tên hàng hóa vượt quá 250 ký tự");
            }

            if (string.IsNullOrWhiteSpace(unit))
            {
                errors.Add("Thiếu Đơn vị tính");
            }
            else if (unit.Length > 50)
            {
                errors.Add("Đơn vị tính vượt quá 50 ký tự");
            }

            if (!string.IsNullOrEmpty(sku))
            {
                if (sku.Length > 64)
                {
                    errors.Add("SKU vượt quá 64 ký tự");
                }
                else if (dbSkus.Contains(sku))
                {
                    errors.Add($"SKU '{sku}' đã tồn tại trong hệ thống");
                }
                else if (!fileSkus.Add(sku))
                {
                    errors.Add($"SKU '{sku}' bị trùng trong file Excel");
                }
            }

            if (!string.IsNullOrEmpty(barcode))
            {
                if (barcode.Length > 64)
                {
                    errors.Add("Barcode vượt quá 64 ký tự");
                }
                else if (dbBarcodes.Contains(barcode))
                {
                    errors.Add($"Barcode '{barcode}' đã tồn tại trong hệ thống");
                }
                else if (!fileBarcodes.Add(barcode))
                {
                    errors.Add($"Barcode '{barcode}' bị trùng trong file Excel");
                }
            }

            decimal salePrice = row.SalePrice.Value;
            if (!row.SalePrice.IsValid || salePrice < 0m)
            {
                errors.Add("Giá bán phải là số >= 0");
            }

            decimal openingCost = row.OpeningCost.Value;
            if (!row.OpeningCost.IsValid || openingCost < 0m)
            {
                errors.Add("Giá vốn đầu kỳ phải là số >= 0");
            }

            decimal openingStock = row.OpeningStock.Value;
            if (!row.OpeningStock.IsValid || openingStock < 0m)
            {
                errors.Add("Tồn đầu kỳ phải là số >= 0");
            }

            decimal minStock = row.MinStock.Value;
            if (!row.MinStock.IsValid || minStock < 0m)
            {
                errors.Add("Tồn tối thiểu phải là số >= 0");
            }

            const decimal maxNumericValue = 99_999_999_999_999m;
            if (salePrice > maxNumericValue || openingCost > maxNumericValue || openingStock > maxNumericValue || minStock > maxNumericValue)
            {
                errors.Add("Giá trị số vượt quá giới hạn cho phép");
            }

            string? categoryName = string.IsNullOrWhiteSpace(row.CategoryName) ? null : row.CategoryName.Trim();
            if (categoryName is { Length: > 150 })
            {
                errors.Add("Nhóm hàng vượt quá 150 ký tự");
            }

            string? specification = string.IsNullOrWhiteSpace(row.Specification) ? null : row.Specification.Trim();
            if (specification is { Length: > 250 })
            {
                errors.Add("Quy cách vượt quá 250 ký tự");
            }

            string? notes = string.IsNullOrWhiteSpace(row.Notes) ? null : row.Notes.Trim();
            if (notes is { Length: > 1000 })
            {
                errors.Add("Ghi chú vượt quá 1000 ký tự");
            }

            results.Add(new ProductImportRowPreviewDto(
                row.RowNumber,
                string.IsNullOrEmpty(sku) ? null : sku,
                string.IsNullOrEmpty(barcode) ? null : barcode,
                name,
                categoryName,
                unit,
                salePrice,
                openingCost,
                openingStock,
                minStock,
                specification,
                notes,
                errors.Count == 0,
                errors.Count == 0 ? null : string.Join("; ", errors)));
        }

        return results;
    }

    private static string? GetTrimmedString(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return null;
        }

        string text = cell.GetFormattedString().Trim();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static ParsedDecimalValue ParseDecimalCell(IXLCell cell, decimal defaultValue)
    {
        if (cell.IsEmpty())
        {
            return new ParsedDecimalValue(true, defaultValue);
        }

        if (cell.Value.IsNumber)
        {
            return new ParsedDecimalValue(true, Convert.ToDecimal(cell.Value.GetNumber(), CultureInfo.InvariantCulture));
        }

        string raw = cell.GetFormattedString().Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return new ParsedDecimalValue(true, defaultValue);
        }

        return TryParseExcelDecimal(raw, out decimal parsed)
            ? new ParsedDecimalValue(true, parsed)
            : new ParsedDecimalValue(false, 0m);
    }

    public static bool TryParseExcelDecimal(string? raw, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string cleaned = raw
            .Replace('\u00A0', ' ')
            .Trim();

        cleaned = Regex.Replace(cleaned, @"(?:\s*(?:vnd|₫|đ)\s*)+$", string.Empty, RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned, @"^(?:\s*(?:vnd|₫|đ)\s*)+", string.Empty, RegexOptions.IgnoreCase);
        cleaned = cleaned.Replace(" ", string.Empty, StringComparison.Ordinal).Trim();

        if (string.IsNullOrEmpty(cleaned))
        {
            return false;
        }

        bool isNegative = cleaned.StartsWith('-');
        string unsigned = (isNegative || cleaned.StartsWith('+')) ? cleaned[1..] : cleaned;
        if (string.IsNullOrEmpty(unsigned) || !unsigned.All(c => char.IsAsciiDigit(c) || c is '.' or ','))
        {
            return false;
        }

        string normalizedSigned = isNegative ? "-" + unsigned : unsigned;
        bool hasDot = unsigned.Contains('.');
        bool hasComma = unsigned.Contains(',');

        if (hasDot && hasComma)
        {
            int lastDot = unsigned.LastIndexOf('.');
            int lastComma = unsigned.LastIndexOf(',');
            CultureInfo culture = lastDot > lastComma
                ? CultureInfo.InvariantCulture
                : CultureInfo.GetCultureInfo("vi-VN");
            return decimal.TryParse(
                normalizedSigned,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands,
                culture,
                out value);
        }

        if (hasDot)
        {
            // Mẫu phân cách hàng nghìn VN (VD: "150.000", "1.250.000") -> vi-VN
            if (Regex.IsMatch(unsigned, @"^\d{1,3}(\.\d{3})+$"))
            {
                return decimal.TryParse(
                    normalizedSigned,
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands,
                    CultureInfo.GetCultureInfo("vi-VN"),
                    out value);
            }

            // Số thập phân dùng dấu chấm (VD: "12.5", "12.3456") -> InvariantCulture
            return decimal.TryParse(
                normalizedSigned,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out value);
        }

        if (hasComma)
        {
            // Nhiều cụm dấu phẩy (VD: "1,250,000") hoặc 2-3 chữ số đầu kèm cụm 3 số (VD: "150,000") -> hàng nghìn
            if (Regex.IsMatch(unsigned, @"^\d{1,3}(,\d{3}){2,}$") ||
                Regex.IsMatch(unsigned, @"^\d{2,3},\d{3}$"))
            {
                return decimal.TryParse(
                    normalizedSigned,
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture,
                    out value);
            }

            // Số thập phân dấu phẩy kiểu Việt Nam (VD: "2,5", "12,75") -> vi-VN
            return decimal.TryParse(
                normalizedSigned,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.GetCultureInfo("vi-VN"),
                out value);
        }

        return decimal.TryParse(
            normalizedSigned,
            NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out value);
    }

    private readonly record struct ParsedDecimalValue(bool IsValid, decimal Value);

    private sealed record ParsedImportRow(
        int RowNumber,
        string? Sku,
        string? Barcode,
        string? Name,
        string? CategoryName,
        string? UnitName,
        ParsedDecimalValue SalePrice,
        ParsedDecimalValue OpeningCost,
        ParsedDecimalValue OpeningStock,
        ParsedDecimalValue MinStock,
        string? Specification,
        string? Notes);

    private sealed record PreparedProductRecord(
        Guid Id,
        string Sku,
        string? Barcode,
        string Name,
        string NormalizedName,
        Guid? CategoryId,
        Guid UnitId,
        decimal DefaultSalePrice,
        decimal CurrentAvgCost,
        decimal CurrentStock,
        decimal MinStock,
        string? Specification,
        string? Notes);
}
