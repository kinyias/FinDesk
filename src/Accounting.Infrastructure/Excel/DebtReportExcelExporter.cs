using System.Globalization;
using Accounting.Application.Features.Reports;
using Accounting.Domain.Common;
using Accounting.Domain.Enums;
using ClosedXML.Excel;

namespace Accounting.Infrastructure.Excel;

public sealed class DebtReportExcelExporter(IDebtReportService debtReportService) : IDebtReportExcelExporter
{
    public async Task<byte[]> ExportDebtSummaryAsync(
        DebtSummaryFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        DebtSummaryReportResponse data = await debtReportService.GetDebtSummaryAsync(filter, cancellationToken);
        ExcelExportGuard.EnsureRowLimit(data.Items.Count, "Tổng hợp công nợ");
        string title = filter.DebtType == DebtType.Receivable
            ? "BÁO CÁO TỔNG HỢP CÔNG NỢ PHẢI THU KHÁCH HÀNG"
            : "BÁO CÁO TỔNG HỢP CÔNG NỢ PHẢI TRẢ NHÀ CUNG CẤP";

        using XLWorkbook workbook = new();
        IXLWorksheet ws = workbook.Worksheets.Add("TongHopCongNo");

        ws.Cell(1, 1).Value = title;
        ws.Range(1, 1, 1, 9).Merge();
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml("#0052CC");

        ws.Cell(2, 1).Value =
            $"Kỳ báo cáo: {data.FromDate.ToVietnamTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} — {data.ToDate.ToVietnamTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}";
        ws.Range(2, 1, 2, 9).Merge();
        ws.Cell(2, 1).Style.Font.Italic = true;

        string[] headers =
        [
            "STT",
            "Mã đối tác",
            "Tên đối tác",
            "Phân loại",
            "Điện thoại",
            "Nợ đầu kỳ",
            "Phát sinh tăng",
            "Phát sinh giảm",
            "Nợ cuối kỳ"
        ];

        const int headerRow = 4;
        for (int c = 0; c < headers.Length; c++)
        {
            IXLCell cell = ws.Cell(headerRow, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0070F4");
            cell.Style.Alignment.Horizontal = c >= 5 ? XLAlignmentHorizontalValues.Right : XLAlignmentHorizontalValues.Left;
        }

        int row = headerRow + 1;
        for (int i = 0; i < data.Items.Count; i++)
        {
            DebtSummaryRowDto item = data.Items[i];
            ws.Cell(row, 1).Value = i + 1;
            ws.Cell(row, 2).Value = item.PartnerCode;
            ws.Cell(row, 3).Value = item.PartnerName;
            ws.Cell(row, 4).Value = item.PartnerTypeLabel;
            ws.Cell(row, 5).Value = item.Phone ?? "—";

            WriteMoneyCell(ws.Cell(row, 6), item.OpeningDebt);
            WriteMoneyCell(ws.Cell(row, 7), item.PeriodIncrease);
            WriteMoneyCell(ws.Cell(row, 8), item.PeriodDecrease);
            WriteMoneyCell(ws.Cell(row, 9), item.ClosingDebt, bold: true);
            row++;
        }

        ws.Cell(row, 1).Value = "TỔNG CỘNG";
        ws.Range(row, 1, row, 5).Merge();
        ws.Cell(row, 1).Style.Font.Bold = true;
        WriteMoneyCell(ws.Cell(row, 6), data.TotalOpeningDebt, bold: true);
        WriteMoneyCell(ws.Cell(row, 7), data.TotalPeriodIncrease, bold: true);
        WriteMoneyCell(ws.Cell(row, 8), data.TotalPeriodDecrease, bold: true);
        WriteMoneyCell(ws.Cell(row, 9), data.TotalClosingDebt, bold: true);
        ws.Range(row, 1, row, 9).Style.Fill.BackgroundColor = XLColor.FromHtml("#F1F5F9");

        ws.Range(headerRow, 1, row, 9).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        ws.Range(headerRow, 1, row, 9).Style.Border.InsideBorder = XLBorderStyleValues.Hair;
        ExcelExportGuard.AutoAdjustColumnsIfSafe(ws, data.Items.Count, 9, 8.0, 44.0);

        using MemoryStream ms = new();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<byte[]> ExportPartnerLedgerAsync(
        Guid partnerId,
        DebtType debtType,
        DateTimeOffset? fromDate,
        DateTimeOffset? toDate,
        CancellationToken cancellationToken = default)
    {
        PartnerDebtLedgerResponse ledger = await debtReportService.GetPartnerLedgerAsync(
            partnerId, debtType, fromDate, toDate, cancellationToken);
        ExcelExportGuard.EnsureRowLimit(ledger.Entries.Count, "Sổ chi tiết công nợ đối tác");

        using XLWorkbook workbook = new();
        IXLWorksheet ws = workbook.Worksheets.Add("DoiChieuCongNo");

        string docTitle = debtType == DebtType.Receivable
            ? "BẢNG ĐỐI CHIẾU CÔNG NỢ PHẢI THU KHÁCH HÀNG"
            : "BẢNG ĐỐI CHIẾU CÔNG NỢ PHẢI TRẢ NHÀ CUNG CẤP";

        ws.Cell(1, 1).Value = docTitle;
        ws.Range(1, 1, 1, 7).Merge();
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml("#0052CC");
        ws.Cell(1, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        ws.Cell(2, 1).Value = $"Đối tác: {ledger.PartnerCode} — {ledger.PartnerName}";
        ws.Range(2, 1, 2, 7).Merge();
        ws.Cell(2, 1).Style.Font.Bold = true;

        ws.Cell(3, 1).Value = $"SĐT: {ledger.Phone ?? "—"} · Địa chỉ: {ledger.Address ?? "—"}";
        ws.Range(3, 1, 3, 7).Merge();

        ws.Cell(4, 1).Value =
            $"Kỳ đối chiếu: {ledger.FromDate.ToVietnamTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} đến {ledger.ToDate.ToVietnamTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";
        ws.Range(4, 1, 4, 7).Merge();
        ws.Cell(4, 1).Style.Font.Italic = true;

        string[] headers =
        [
            "Ngày chứng từ",
            "Mã chứng từ",
            "Loại nghiệp vụ",
            "Diễn giải",
            "Phát sinh tăng",
            "Phát sinh giảm",
            "Số dư lũy kế"
        ];

        const int headerRow = 6;
        for (int c = 0; c < headers.Length; c++)
        {
            IXLCell cell = ws.Cell(headerRow, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0070F4");
            cell.Style.Alignment.Horizontal = c >= 4 ? XLAlignmentHorizontalValues.Right : XLAlignmentHorizontalValues.Left;
        }

        int row = headerRow + 1;
        ws.Cell(row, 1).Value = ledger.FromDate.ToVietnamTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        ws.Cell(row, 2).Value = "ĐẦU KỲ";
        ws.Cell(row, 3).Value = "Số dư nợ đầu kỳ";
        ws.Cell(row, 4).Value = "Số dư chuyển sang từ kỳ trước";
        WriteMoneyCell(ws.Cell(row, 7), ledger.OpeningDebt, bold: true);
        ws.Range(row, 1, row, 7).Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
        row++;

        foreach (DebtLedgerEntryDto entry in ledger.Entries)
        {
            ws.Cell(row, 1).Value = entry.TransactionDate.ToVietnamTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            ws.Cell(row, 2).Value = entry.RefCode;
            ws.Cell(row, 3).Value = entry.RefTypeLabel;
            ws.Cell(row, 4).Value = entry.Notes ?? "—";
            WriteMoneyCell(ws.Cell(row, 5), entry.IncreaseAmount);
            WriteMoneyCell(ws.Cell(row, 6), entry.DecreaseAmount);
            WriteMoneyCell(ws.Cell(row, 7), entry.RunningBalance, bold: true);
            row++;
        }

        ws.Cell(row, 1).Value = "CỘNG PHÁT SINH & SỐ DƯ CUỐI KỲ";
        ws.Range(row, 1, row, 4).Merge();
        ws.Cell(row, 1).Style.Font.Bold = true;
        WriteMoneyCell(ws.Cell(row, 5), ledger.PeriodIncrease, bold: true);
        WriteMoneyCell(ws.Cell(row, 6), ledger.PeriodDecrease, bold: true);
        WriteMoneyCell(ws.Cell(row, 7), ledger.ClosingDebt, bold: true);
        ws.Range(row, 1, row, 7).Style.Fill.BackgroundColor = XLColor.FromHtml("#EFF6FF");

        ws.Range(headerRow, 1, row, 7).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        ws.Range(headerRow, 1, row, 7).Style.Border.InsideBorder = XLBorderStyleValues.Hair;

        int sigRow = row + 2;
        ws.Cell(sigRow, 1).Value = "ĐẠI DIỆN ĐƠN VỊ (Ký, ghi rõ họ tên)";
        ws.Range(sigRow, 1, sigRow, 3).Merge();
        ws.Cell(sigRow, 1).Style.Font.Bold = true;
        ws.Cell(sigRow, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        ws.Cell(sigRow, 5).Value = "XÁC NHẬN CỦA ĐỐI TÁC (Ký, ghi rõ họ tên)";
        ws.Range(sigRow, 5, sigRow, 7).Merge();
        ws.Cell(sigRow, 5).Style.Font.Bold = true;
        ws.Cell(sigRow, 5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        ExcelExportGuard.AutoAdjustColumnsIfSafe(ws, ledger.Entries.Count, 7, 10.0, 48.0);

        using MemoryStream ms = new();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    private static void WriteMoneyCell(IXLCell cell, decimal value, bool bold = false)
    {
        cell.Value = value;
        cell.Style.NumberFormat.Format = "#,##0";
        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        if (bold)
        {
            cell.Style.Font.Bold = true;
        }
    }
}
