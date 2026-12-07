using System.Globalization;
using Accounting.Application.Features.Reports;
using Accounting.Domain.Common;
using ClosedXML.Excel;

namespace Accounting.Infrastructure.Excel;

public sealed class InventoryReportExcelExporter(IInventoryReportService inventoryReportService) : IInventoryReportExcelExporter
{
    public async Task<byte[]> ExportInventorySummaryAsync(
        InventorySummaryFilterRequest filter,
        bool includeCost,
        CancellationToken cancellationToken = default)
    {
        InventorySummaryReportResponse data = await inventoryReportService.GetInventorySummaryAsync(filter, cancellationToken);
        ExcelExportGuard.EnsureRowLimit(data.Items.Count, "Xuất - Nhập - Tồn kho");
        int maxCol = includeCost ? 14 : 9;

        using XLWorkbook workbook = new();
        IXLWorksheet ws = workbook.Worksheets.Add("XuatNhapTon");

        ws.Cell(1, 1).Value = "BÁO CÁO XUẤT – NHẬP – TỒN KHO HÀNG HÓA";
        ws.Range(1, 1, 1, maxCol).Merge();
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml("#0052CC");

        ws.Cell(2, 1).Value =
            $"Kỳ báo cáo: {data.FromDate.ToVietnamTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} — {data.ToDate.ToVietnamTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}";
        ws.Range(2, 1, 2, maxCol).Merge();
        ws.Cell(2, 1).Style.Font.Italic = true;

        const int groupRow = 4;
        const int subRow = 5;

        string[] fixedCols = ["STT", "Mã SKU", "Tên hàng hóa", "Nhóm hàng", "ĐVT"];
        for (int c = 0; c < fixedCols.Length; c++)
        {
            ws.Cell(groupRow, c + 1).Value = fixedCols[c];
            ws.Range(groupRow, c + 1, subRow, c + 1).Merge();
        }

        if (includeCost)
        {
            string[] groups = ["Tồn đầu kỳ", "Nhập trong kỳ", "Xuất trong kỳ", "Tồn cuối kỳ"];
            for (int g = 0; g < groups.Length; g++)
            {
                int colStart = 6 + (g * 2);
                ws.Cell(groupRow, colStart).Value = groups[g];
                ws.Range(groupRow, colStart, groupRow, colStart + 1).Merge();
                ws.Cell(groupRow, colStart).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                ws.Cell(subRow, colStart).Value = "Số lượng";
                ws.Cell(subRow, colStart + 1).Value = "Giá trị (VND)";
            }

            ws.Cell(groupRow, 14).Value = "Giá vốn MAC hiện tại";
            ws.Range(groupRow, 14, subRow, 14).Merge();
        }
        else
        {
            ws.Cell(groupRow, 6).Value = "Tồn đầu kỳ (SL)";
            ws.Cell(groupRow, 7).Value = "Nhập trong kỳ (SL)";
            ws.Cell(groupRow, 8).Value = "Xuất trong kỳ (SL)";
            ws.Cell(groupRow, 9).Value = "Tồn cuối kỳ (SL)";
            for (int c = 6; c <= 9; c++)
            {
                ws.Range(groupRow, c, subRow, c).Merge();
            }
        }

        IXLRange headerRange = ws.Range(groupRow, 1, subRow, maxCol);
        headerRange.Style.Font.Bold = true;
        headerRange.Style.Font.FontColor = XLColor.White;
        headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#0070F4");
        headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;

        int row = subRow + 1;
        for (int i = 0; i < data.Items.Count; i++)
        {
            InventorySummaryRowDto item = data.Items[i];
            ws.Cell(row, 1).Value = i + 1;
            ws.Cell(row, 2).Value = item.Sku;
            ws.Cell(row, 3).Value = item.ProductName;
            ws.Cell(row, 4).Value = item.CategoryName ?? "—";
            ws.Cell(row, 5).Value = item.UnitName;

            if (includeCost)
            {
                WriteQtyCell(ws.Cell(row, 6), item.OpeningQty);
                WriteMoneyCell(ws.Cell(row, 7), item.OpeningValue ?? 0m);
                WriteQtyCell(ws.Cell(row, 8), item.InQty);
                WriteMoneyCell(ws.Cell(row, 9), item.InValue ?? 0m);
                WriteQtyCell(ws.Cell(row, 10), item.OutQty);
                WriteMoneyCell(ws.Cell(row, 11), item.OutValue ?? 0m);
                WriteQtyCell(ws.Cell(row, 12), item.ClosingQty, bold: true);
                WriteMoneyCell(ws.Cell(row, 13), item.ClosingValue ?? 0m, bold: true);
                WriteUnitCostCell(ws.Cell(row, 14), item.CurrentAvgCost ?? 0m);
            }
            else
            {
                WriteQtyCell(ws.Cell(row, 6), item.OpeningQty);
                WriteQtyCell(ws.Cell(row, 7), item.InQty);
                WriteQtyCell(ws.Cell(row, 8), item.OutQty);
                WriteQtyCell(ws.Cell(row, 9), item.ClosingQty, bold: true);
            }

            row++;
        }

        ws.Cell(row, 1).Value = "TỔNG CỘNG";
        ws.Range(row, 1, row, 5).Merge();
        ws.Cell(row, 1).Style.Font.Bold = true;

        if (includeCost)
        {
            WriteQtyCell(ws.Cell(row, 6), data.TotalOpeningQty, bold: true);
            WriteMoneyCell(ws.Cell(row, 7), data.TotalOpeningValue ?? 0m, bold: true);
            WriteQtyCell(ws.Cell(row, 8), data.TotalInQty, bold: true);
            WriteMoneyCell(ws.Cell(row, 9), data.TotalInValue ?? 0m, bold: true);
            WriteQtyCell(ws.Cell(row, 10), data.TotalOutQty, bold: true);
            WriteMoneyCell(ws.Cell(row, 11), data.TotalOutValue ?? 0m, bold: true);
            WriteQtyCell(ws.Cell(row, 12), data.TotalClosingQty, bold: true);
            WriteMoneyCell(ws.Cell(row, 13), data.TotalClosingValue ?? 0m, bold: true);
        }
        else
        {
            WriteQtyCell(ws.Cell(row, 6), data.TotalOpeningQty, bold: true);
            WriteQtyCell(ws.Cell(row, 7), data.TotalInQty, bold: true);
            WriteQtyCell(ws.Cell(row, 8), data.TotalOutQty, bold: true);
            WriteQtyCell(ws.Cell(row, 9), data.TotalClosingQty, bold: true);
        }

        ws.Range(row, 1, row, maxCol).Style.Fill.BackgroundColor = XLColor.FromHtml("#F1F5F9");
        ws.Range(groupRow, 1, row, maxCol).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        ws.Range(groupRow, 1, row, maxCol).Style.Border.InsideBorder = XLBorderStyleValues.Hair;
        ExcelExportGuard.AutoAdjustColumnsIfSafe(ws, data.Items.Count, maxCol, 8.0, 42.0);

        using MemoryStream ms = new();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<byte[]> ExportStockCardAsync(
        Guid productId,
        DateTimeOffset? fromDate,
        DateTimeOffset? toDate,
        bool includeCost,
        CancellationToken cancellationToken = default)
    {
        ProductStockCardResponse card = await inventoryReportService.GetStockCardAsync(
            productId, fromDate, toDate, cancellationToken);
        ExcelExportGuard.EnsureRowLimit(card.Entries.Count, $"Thẻ kho {card.Sku}");
        int maxCol = includeCost ? 10 : 7;

        using XLWorkbook workbook = new();
        IXLWorksheet ws = workbook.Worksheets.Add("TheKho");

        ws.Cell(1, 1).Value = $"THẺ KHO CHI TIẾT — {card.Sku} ({card.ProductName})";
        ws.Range(1, 1, 1, maxCol).Merge();
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml("#0052CC");

        ws.Cell(2, 1).Value =
            $"ĐVT: {card.UnitName} · Nhóm: {card.CategoryName ?? "—"} · Kỳ: {card.FromDate.ToVietnamTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} — {card.ToDate.ToVietnamTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";
        ws.Range(2, 1, 2, maxCol).Merge();
        ws.Cell(2, 1).Style.Font.Italic = true;

        List<string> headers =
        [
            "Ngày chứng từ",
            "Mã chứng từ",
            "Loại nghiệp vụ",
            "SL Nhập",
            "SL Xuất",
            "Tồn sau GD"
        ];
        if (includeCost)
        {
            headers.Add("Đơn giá vốn");
            headers.Add("Biến động giá trị");
            headers.Add("Giá vốn MAC sau GD");
        }
        headers.Add("Diễn giải");

        const int headerRow = 4;
        for (int c = 0; c < headers.Count; c++)
        {
            IXLCell cell = ws.Cell(headerRow, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0070F4");
        }

        int row = headerRow + 1;
        ws.Cell(row, 1).Value = card.FromDate.ToVietnamTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        ws.Cell(row, 2).Value = "ĐẦU KỲ";
        ws.Cell(row, 3).Value = "Tồn kho đầu kỳ";
        WriteQtyCell(ws.Cell(row, 6), card.OpeningQty, bold: true);
        if (includeCost)
        {
            WriteMoneyCell(ws.Cell(row, 8), card.OpeningValue ?? 0m, bold: true);
        }
        ws.Range(row, 1, row, maxCol).Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
        row++;

        foreach (StockCardEntryDto entry in card.Entries)
        {
            ws.Cell(row, 1).Value = entry.TransactionDate.ToVietnamTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            ws.Cell(row, 2).Value = entry.RefCode;
            ws.Cell(row, 3).Value = entry.RefTypeLabel;
            WriteQtyCell(ws.Cell(row, 4), entry.InQty);
            WriteQtyCell(ws.Cell(row, 5), entry.OutQty);
            WriteQtyCell(ws.Cell(row, 6), entry.BalanceQtyAfter, bold: true);
            if (includeCost)
            {
                WriteUnitCostCell(ws.Cell(row, 7), entry.UnitCost ?? 0m);
                WriteMoneyCell(ws.Cell(row, 8), entry.TotalCostChange ?? 0m);
                WriteUnitCostCell(ws.Cell(row, 9), entry.AvgCostAfter ?? 0m);
                ws.Cell(row, 10).Value = entry.Notes ?? "—";
            }
            else
            {
                ws.Cell(row, 7).Value = entry.Notes ?? "—";
            }
            row++;
        }

        ws.Cell(row, 1).Value = "CỘNG PHÁT SINH & TỒN CUỐI KỲ";
        ws.Range(row, 1, row, 3).Merge();
        ws.Cell(row, 1).Style.Font.Bold = true;
        WriteQtyCell(ws.Cell(row, 4), card.InQty, bold: true);
        WriteQtyCell(ws.Cell(row, 5), card.OutQty, bold: true);
        WriteQtyCell(ws.Cell(row, 6), card.ClosingQty, bold: true);
        if (includeCost)
        {
            WriteMoneyCell(ws.Cell(row, 8), card.ClosingValue ?? 0m, bold: true);
        }
        ws.Range(row, 1, row, maxCol).Style.Fill.BackgroundColor = XLColor.FromHtml("#EFF6FF");

        ws.Range(headerRow, 1, row, maxCol).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        ws.Range(headerRow, 1, row, maxCol).Style.Border.InsideBorder = XLBorderStyleValues.Hair;
        ExcelExportGuard.AutoAdjustColumnsIfSafe(ws, card.Entries.Count, maxCol, 8.0, 44.0);

        using MemoryStream ms = new();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    private static void WriteQtyCell(IXLCell cell, decimal value, bool bold = false)
    {
        cell.Value = value;
        cell.Style.NumberFormat.Format = value % 1 == 0 ? "#,##0" : "#,##0.####";
        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        if (bold) cell.Style.Font.Bold = true;
    }

    private static void WriteUnitCostCell(IXLCell cell, decimal value, bool bold = false)
    {
        cell.Value = value;
        cell.Style.NumberFormat.Format = value % 1 == 0 ? "#,##0" : "#,##0.####";
        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        if (bold) cell.Style.Font.Bold = true;
    }

    private static void WriteMoneyCell(IXLCell cell, decimal value, bool bold = false)
    {
        cell.Value = value;
        cell.Style.NumberFormat.Format = "#,##0";
        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        if (bold) cell.Style.Font.Bold = true;
    }
}
