using System.Globalization;
using Accounting.Application.Features.Reports;
using Accounting.Domain.Common;
using ClosedXML.Excel;

namespace Accounting.Infrastructure.Excel;

public sealed class ProfitReportExcelExporter(IProfitReportService profitReportService) : IProfitReportExcelExporter
{
    public async Task<byte[]> ExportProfitWorkbookAsync(
        ProfitReportFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        ProfitReportResponse timeData = await profitReportService.GetProfitReportAsync(
            filter with { Dimension = ProfitReportDimension.Time },
            cancellationToken);
        ProfitReportResponse invoiceData = await profitReportService.GetProfitReportAsync(
            filter with { Dimension = ProfitReportDimension.Invoice },
            cancellationToken);
        ProfitReportResponse productData = await profitReportService.GetProfitReportAsync(
            filter with { Dimension = ProfitReportDimension.Product },
            cancellationToken);
        ProfitReportResponse customerData = await profitReportService.GetProfitReportAsync(
            filter with { Dimension = ProfitReportDimension.Customer },
            cancellationToken);

        int maxRows = Math.Max(
            Math.Max(timeData.Items.Count, invoiceData.Items.Count),
            Math.Max(productData.Items.Count, customerData.Items.Count));
        ExcelExportGuard.EnsureRowLimit(maxRows, "Báo cáo lợi nhuận đa chiều");

        using XLWorkbook workbook = new();

        WriteProfitSheet(
            workbook,
            "TheoThoiGian",
            filter.Granularity == ProfitTimeGranularity.Month
                ? "BÁO CÁO LỢI NHUẬN ĐA CHIỀU — THEO THÁNG"
                : "BÁO CÁO LỢI NHUẬN ĐA CHIỀU — THEO NGÀY",
            timeData,
            includeOperatingExpenses: true);

        WriteProfitSheet(
            workbook,
            "TheoHoaDon",
            "BÁO CÁO LỢI NHUẬN ĐA CHIỀU — THEO HÓA ĐƠN BÁN HÀNG",
            invoiceData,
            includeOperatingExpenses: false);

        WriteProfitSheet(
            workbook,
            "TheoSanPham",
            filter.GroupProductsByCategory
                ? "BÁO CÁO LỢI NHUẬN ĐA CHIỀU — THEO NHÓM HÀNG HÓA"
                : "BÁO CÁO LỢI NHUẬN ĐA CHIỀU — THEO SẢN PHẨM",
            productData,
            includeOperatingExpenses: false);

        WriteProfitSheet(
            workbook,
            "TheoKhachHang",
            "BÁO CÁO LỢI NHUẬN ĐA CHIỀU — THEO KHÁCH HÀNG",
            customerData,
            includeOperatingExpenses: false);

        using MemoryStream ms = new();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    private static void WriteProfitSheet(
        XLWorkbook workbook,
        string sheetName,
        string title,
        ProfitReportResponse data,
        bool includeOperatingExpenses)
    {
        IXLWorksheet ws = workbook.Worksheets.Add(sheetName);
        int maxCol = includeOperatingExpenses ? 13 : 11;

        ws.Cell(1, 1).Value = title;
        ws.Range(1, 1, 1, maxCol).Merge();
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml("#0052CC");

        ws.Cell(2, 1).Value =
            $"Kỳ báo cáo: {data.FromDate.ToVietnamTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} — {data.ToDate.ToVietnamTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}";
        ws.Range(2, 1, 2, maxCol).Merge();
        ws.Cell(2, 1).Style.Font.Italic = true;

        ProfitKpiSummaryDto s = data.Summary;
        ws.Cell(3, 1).Value =
            $"Doanh thu thuần: {s.NetRevenue.ToString("#,##0", CultureInfo.InvariantCulture)} đ | Giá vốn (COGS): {s.NetCogs.ToString("#,##0", CultureInfo.InvariantCulture)} đ | Lợi nhuận gộp: {s.GrossProfit.ToString("#,##0", CultureInfo.InvariantCulture)} đ ({s.GrossMarginPercent.ToString("0.00", CultureInfo.InvariantCulture)}%) | Chi phí HĐ: {s.OperatingExpenses.ToString("#,##0", CultureInfo.InvariantCulture)} đ | Lợi nhuận ròng: {s.NetProfit.ToString("#,##0", CultureInfo.InvariantCulture)} đ";
        ws.Range(3, 1, 3, maxCol).Merge();
        ws.Cell(3, 1).Style.Font.Bold = true;
        ws.Cell(3, 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#EFF6FF");

        List<string> headers =
        [
            "STT",
            "Đối tượng / Mốc thời gian",
            "Chi tiết",
            "SL bán",
            "Tổng bán hàng",
            "Chiết khấu HĐ",
            "Hàng trả lại",
            "Doanh thu thuần",
            "Giá vốn (COGS)",
            "Lợi nhuận gộp",
            "Tỷ suất LN gộp (%)"
        ];
        if (includeOperatingExpenses)
        {
            headers.Add("Chi phí hoạt động");
            headers.Add("Lợi nhuận ròng");
        }

        const int headerRow = 5;
        for (int c = 0; c < headers.Count; c++)
        {
            IXLCell cell = ws.Cell(headerRow, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0070F4");
            cell.Style.Alignment.Horizontal = c >= 3 ? XLAlignmentHorizontalValues.Right : XLAlignmentHorizontalValues.Left;
        }

        int row = headerRow + 1;
        for (int i = 0; i < data.Items.Count; i++)
        {
            ProfitReportRowDto item = data.Items[i];
            ws.Cell(row, 1).Value = i + 1;
            ws.Cell(row, 2).Value = item.Label;
            ws.Cell(row, 3).Value = item.SubLabel ?? "—";
            WriteQtyCell(ws.Cell(row, 4), item.QuantitySold);
            WriteMoneyCell(ws.Cell(row, 5), item.GrossSales);
            WriteMoneyCell(ws.Cell(row, 6), item.InvoiceDiscount);
            WriteMoneyCell(ws.Cell(row, 7), item.ReturnsAmount);
            WriteMoneyCell(ws.Cell(row, 8), item.NetRevenue, bold: true);
            WriteMoneyCell(ws.Cell(row, 9), item.NetCogs);
            WriteMoneyCell(ws.Cell(row, 10), item.GrossProfit, bold: true);
            WritePercentCell(ws.Cell(row, 11), item.GrossMarginPercent);
            if (includeOperatingExpenses)
            {
                WriteMoneyCell(ws.Cell(row, 12), item.OperatingExpenses);
                WriteMoneyCell(ws.Cell(row, 13), item.NetProfit, bold: true);
            }
            row++;
        }

        ws.Cell(row, 1).Value = "TỔNG CỘNG";
        ws.Range(row, 1, row, 3).Merge();
        ws.Cell(row, 1).Style.Font.Bold = true;
        WriteQtyCell(ws.Cell(row, 4), data.Items.Sum(x => x.QuantitySold), bold: true);
        WriteMoneyCell(ws.Cell(row, 5), s.GrossSales, bold: true);
        WriteMoneyCell(ws.Cell(row, 6), s.InvoiceDiscount, bold: true);
        WriteMoneyCell(ws.Cell(row, 7), s.ReturnsAmount, bold: true);
        WriteMoneyCell(ws.Cell(row, 8), s.NetRevenue, bold: true);
        WriteMoneyCell(ws.Cell(row, 9), s.NetCogs, bold: true);
        WriteMoneyCell(ws.Cell(row, 10), s.GrossProfit, bold: true);
        WritePercentCell(ws.Cell(row, 11), s.GrossMarginPercent, bold: true);
        if (includeOperatingExpenses)
        {
            WriteMoneyCell(ws.Cell(row, 12), s.OperatingExpenses, bold: true);
            WriteMoneyCell(ws.Cell(row, 13), s.NetProfit, bold: true);
        }
        ws.Range(row, 1, row, maxCol).Style.Fill.BackgroundColor = XLColor.FromHtml("#F1F5F9");

        ws.Range(headerRow, 1, row, maxCol).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        ws.Range(headerRow, 1, row, maxCol).Style.Border.InsideBorder = XLBorderStyleValues.Hair;
        ExcelExportGuard.AutoAdjustColumnsIfSafe(ws, data.Items.Count, maxCol, 8.0, 44.0);
    }

    private static void WriteQtyCell(IXLCell cell, decimal value, bool bold = false)
    {
        cell.Value = value;
        cell.Style.NumberFormat.Format = value % 1 == 0 ? "#,##0" : "#,##0.##";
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

    private static void WritePercentCell(IXLCell cell, decimal value, bool bold = false)
    {
        cell.Value = value;
        cell.Style.NumberFormat.Format = "0.00";
        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        if (bold) cell.Style.Font.Bold = true;
    }
}
