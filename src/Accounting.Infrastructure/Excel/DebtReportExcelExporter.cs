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

        int estimatedRows = ledger.Entries.Sum(e =>
            e.Items is { Count: > 0 }
                ? e.Items.Count + (e.InvoiceDiscount > 0m ? 1 : 0) + (e.InvoiceExtraCost > 0m ? 1 : 0)
                : 1);
        ExcelExportGuard.EnsureRowLimit(estimatedRows, "Sổ chi tiết công nợ đối tác");

        const int totalCols = 13;
        using XLWorkbook workbook = new();
        IXLWorksheet ws = workbook.Worksheets.Add("DoiChieuCongNo");

        string docTitle = debtType == DebtType.Receivable
            ? "BẢNG ĐỐI CHIẾU CÔNG NỢ PHẢI THU KHÁCH HÀNG"
            : "BẢNG ĐỐI CHIẾU CÔNG NỢ PHẢI TRẢ NHÀ CUNG CẤP";

        ws.Cell(1, 1).Value = docTitle;
        ws.Range(1, 1, 1, totalCols).Merge();
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml("#0052CC");
        ws.Cell(1, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        ws.Cell(2, 1).Value = $"Đối tác: {ledger.PartnerCode} — {ledger.PartnerName}";
        ws.Range(2, 1, 2, totalCols).Merge();
        ws.Cell(2, 1).Style.Font.Bold = true;

        ws.Cell(3, 1).Value = $"SĐT: {ledger.Phone ?? "—"} · Địa chỉ: {ledger.Address ?? "—"}";
        ws.Range(3, 1, 3, totalCols).Merge();

        ws.Cell(4, 1).Value =
            $"Kỳ đối chiếu: {ledger.FromDate.ToVietnamTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} đến {ledger.ToDate.ToVietnamTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";
        ws.Range(4, 1, 4, totalCols).Merge();
        ws.Cell(4, 1).Style.Font.Italic = true;

        string increaseHeader = debtType == DebtType.Receivable ? "Phát sinh nợ" : "Phát sinh tăng";
        string decreaseHeader = debtType == DebtType.Receivable ? "Phát sinh có" : "Phát sinh giảm";

        string[] headers =
        [
            "STT",
            "Ngày",
            "Mã chứng từ",
            "Mã hàng",
            "Diễn giải",
            "Quy cách",
            "Chủng loại",
            "Số lượng",
            "Đơn giá",
            increaseHeader,
            decreaseHeader,
            "Số dư lũy kế",
            "Ghi chú"
        ];

        const int headerRow = 6;
        for (int c = 0; c < headers.Length; c++)
        {
            IXLCell cell = ws.Cell(headerRow, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0070F4");
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Alignment.Horizontal = c switch
            {
                0 or 1 or 6 => XLAlignmentHorizontalValues.Center,
                >= 7 and <= 11 => XLAlignmentHorizontalValues.Right,
                _ => XLAlignmentHorizontalValues.Left
            };
        }

        ws.Row(headerRow).Height = 22;

        // Dòng số dư đầu kỳ
        int row = headerRow + 1;
        ws.Cell(row, 5).Value = "Nợ đầu kỳ";
        ws.Cell(row, 5).Style.Font.Bold = true;
        ws.Cell(row, 5).Style.Font.Italic = true;
        ws.Cell(row, 5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        WriteMoneyCell(ws.Cell(row, 12), ledger.OpeningDebt, bold: true);
        ws.Range(row, 1, row, totalCols).Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
        row++;

        XLColor altGroupFill = XLColor.FromHtml("#EDF2F7");
        XLColor whiteFill = XLColor.White;
        XLColor groupBorderColor = XLColor.FromHtml("#94A3B8");
        XLColor innerBorderColor = XLColor.FromHtml("#CBD5E1");

        for (int i = 0; i < ledger.Entries.Count; i++)
        {
            DebtLedgerEntryDto entry = ledger.Entries[i];
            int groupStartRow = row;
            XLColor bgColor = i % 2 == 1 ? altGroupFill : whiteFill;
            bool isIncreaseEntry = entry.IncreaseAmount > 0m;
            bool hasItems = entry.Items is { Count: > 0 };

            if (hasItems)
            {
                foreach (DebtLedgerInvoiceItemDto item in entry.Items!)
                {
                    bool isFirst = row == groupStartRow;
                    if (isFirst)
                    {
                        WriteEntryGroupLeadCells(ws, row, i + 1, entry);
                    }

                    string description = item.DiscountAmount > 0m
                        ? $"{item.ProductName} (CK dòng: {item.DiscountAmount.ToString("#,##0", CultureInfo.InvariantCulture)})"
                        : item.ProductName;

                    ws.Cell(row, 4).Value = item.ProductSku;
                    ws.Cell(row, 5).Value = description;
                    ws.Cell(row, 6).Value = item.Specification?.Trim() ?? string.Empty;
                    ws.Cell(row, 6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    ws.Cell(row, 7).Value = item.UnitName;
                    ws.Cell(row, 7).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                    IXLCell qtyCell = ws.Cell(row, 8);
                    qtyCell.Value = item.Quantity;
                    qtyCell.Style.NumberFormat.Format = item.Quantity == decimal.Truncate(item.Quantity)
                        ? "#,##0"
                        : "#,##0.####";
                    qtyCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;

                    WriteMoneyCell(ws.Cell(row, 9), item.UnitPrice);

                    if (isIncreaseEntry)
                    {
                        WriteMoneyCell(ws.Cell(row, 10), item.TotalLineAmount);
                    }
                    else if (entry.DecreaseAmount > 0m)
                    {
                        WriteMoneyCell(ws.Cell(row, 11), item.TotalLineAmount);
                    }

                    ws.Cell(row, 13).Value = item.Notes?.Trim() ?? string.Empty;

                    row++;
                }

                if (entry.InvoiceDiscount > 0m)
                {
                    ws.Cell(row, 5).Value = "Chiết khấu hóa đơn";
                    ws.Cell(row, 5).Style.Font.Italic = true;
                    ws.Cell(row, 5).Style.Font.FontColor = XLColor.FromHtml("#475569");
                    int amountCol = isIncreaseEntry ? 10 : 11;
                    WriteMoneyCell(ws.Cell(row, amountCol), -entry.InvoiceDiscount);
                    row++;
                }

                if (entry.InvoiceExtraCost > 0m)
                {
                    ws.Cell(row, 5).Value = "Chi phí nhập thêm";
                    ws.Cell(row, 5).Style.Font.Italic = true;
                    ws.Cell(row, 5).Style.Font.FontColor = XLColor.FromHtml("#475569");
                    int amountCol = isIncreaseEntry ? 10 : 11;
                    WriteMoneyCell(ws.Cell(row, amountCol), entry.InvoiceExtraCost);
                    row++;
                }
            }
            else
            {
                WriteEntryGroupLeadCells(ws, row, i + 1, entry);
                ws.Cell(row, 5).Value = !string.IsNullOrWhiteSpace(entry.Notes)
                    ? entry.Notes
                    : entry.RefTypeLabel;

                if (entry.IncreaseAmount > 0m)
                {
                    WriteMoneyCell(ws.Cell(row, 10), entry.IncreaseAmount);
                }
                if (entry.DecreaseAmount > 0m)
                {
                    WriteMoneyCell(ws.Cell(row, 11), entry.DecreaseAmount);
                }

                row++;
            }

            int groupEndRow = row - 1;
            IXLRange groupRange = ws.Range(groupStartRow, 1, groupEndRow, totalCols);
            groupRange.Style.Fill.BackgroundColor = bgColor;
            groupRange.Style.Border.TopBorder = XLBorderStyleValues.Thin;
            groupRange.Style.Border.TopBorderColor = groupBorderColor;
            groupRange.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            groupRange.Style.Border.BottomBorderColor = groupBorderColor;
            groupRange.Style.Border.InsideBorder = XLBorderStyleValues.Hair;
            groupRange.Style.Border.InsideBorderColor = innerBorderColor;
        }

        ws.Cell(row, 1).Value = "CỘNG PHÁT SINH & SỐ DƯ CUỐI KỲ";
        ws.Range(row, 1, row, 9).Merge();
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        WriteMoneyCell(ws.Cell(row, 10), ledger.PeriodIncrease, bold: true);
        WriteMoneyCell(ws.Cell(row, 11), ledger.PeriodDecrease, bold: true);
        WriteMoneyCell(ws.Cell(row, 12), ledger.ClosingDebt, bold: true);
        ws.Range(row, 1, row, totalCols).Style.Fill.BackgroundColor = XLColor.FromHtml("#EFF6FF");

        IXLRange tableRange = ws.Range(headerRow, 1, row, totalCols);
        tableRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        tableRange.Style.Border.OutsideBorderColor = groupBorderColor;
        for (int c = 1; c < totalCols; c++)
        {
            IXLRange colRange = ws.Range(headerRow, c, row, c);
            colRange.Style.Border.RightBorder = XLBorderStyleValues.Thin;
            colRange.Style.Border.RightBorderColor = innerBorderColor;
        }

        int sigRow = row + 2;
        ws.Cell(sigRow, 1).Value = "ĐẠI DIỆN ĐƠN VỊ (Ký, ghi rõ họ tên)";
        ws.Range(sigRow, 1, sigRow, 5).Merge();
        ws.Cell(sigRow, 1).Style.Font.Bold = true;
        ws.Cell(sigRow, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        ws.Cell(sigRow, 9).Value = "XÁC NHẬN CỦA ĐỐI TÁC (Ký, ghi rõ họ tên)";
        ws.Range(sigRow, 9, sigRow, totalCols).Merge();
        ws.Cell(sigRow, 9).Style.Font.Bold = true;
        ws.Cell(sigRow, 9).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        ExcelExportGuard.AutoAdjustColumnsIfSafe(ws, estimatedRows, totalCols, 8.0, 48.0);
        ws.Column(1).Width = Math.Max(ws.Column(1).Width, 6.0);
        ws.Column(2).Width = Math.Max(ws.Column(2).Width, 12.0);
        ws.Column(3).Width = Math.Max(ws.Column(3).Width, 16.0);
        ws.Column(4).Width = Math.Max(ws.Column(4).Width, 14.0);
        ws.Column(5).Width = Math.Max(ws.Column(5).Width, 34.0);
        ws.Column(6).Width = Math.Max(ws.Column(6).Width, 14.0);
        ws.Column(7).Width = Math.Max(ws.Column(7).Width, 10.0);
        ws.Column(13).Width = Math.Max(ws.Column(13).Width, 18.0);

        using MemoryStream ms = new();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    private static void WriteEntryGroupLeadCells(
        IXLWorksheet ws,
        int row,
        int stt,
        DebtLedgerEntryDto entry)
    {
        IXLCell sttCell = ws.Cell(row, 1);
        sttCell.Value = stt;
        sttCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        IXLCell dateCell = ws.Cell(row, 2);
        dateCell.Value = entry.TransactionDate.ToVietnamTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        dateCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        IXLCell refCell = ws.Cell(row, 3);
        refCell.Value = entry.RefCode;
        refCell.Style.Font.FontColor = XLColor.FromHtml("#0052CC");
        refCell.Style.Font.Bold = true;

        WriteMoneyCell(ws.Cell(row, 12), entry.RunningBalance, bold: true);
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
