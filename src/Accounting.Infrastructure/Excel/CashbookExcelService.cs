using System.Globalization;
using Accounting.Application.Features.Cashbook;
using Accounting.Domain.Common;
using Accounting.Domain.Enums;
using ClosedXML.Excel;

namespace Accounting.Infrastructure.Excel;

public sealed class CashbookExcelService(ICashVoucherService cashVoucherService) : ICashbookExcelService
{
    public async Task<byte[]> ExportCashbookAsync(
        CashVoucherFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        CashVoucherListResponse data = await cashVoucherService.GetListAsync(filter, cancellationToken);
        ExcelExportGuard.EnsureRowLimit(data.Items.Count, "Sổ quỹ tiền mặt & ngân hàng");

        using XLWorkbook workbook = new();
        IXLWorksheet ws = workbook.Worksheets.Add("SoQuy");

        ws.Cell(1, 1).Value = "SỔ QUỸ TIỀN MẶT & NGÂN HÀNG — FINDESK";
        ws.Range(1, 1, 1, 10).Merge();
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml("#0052CC");

        string periodText = filter.FromDate.HasValue || filter.ToDate.HasValue
            ? $"Kỳ lọc: {(filter.FromDate?.ToVietnamTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "Đầu")} đến {(filter.ToDate?.ToVietnamTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "Hiện tại")}"
            : "Kỳ lọc: Toàn thời gian";
        ws.Cell(2, 1).Value = periodText;
        ws.Range(2, 1, 2, 10).Merge();
        ws.Cell(2, 1).Style.Font.Italic = true;

        // 4 KPI Summary Cells
        (string Label, decimal Value, string HexColor)[] kpis =
        [
            ("Quỹ đầu kỳ", data.OpeningBalance, "#334155"),
            ("Tổng thu trong kỳ", data.TotalReceipt, "#047857"),
            ("Tổng chi trong kỳ", data.TotalPayment, "#DC2626"),
            ("Tồn quỹ cuối kỳ", data.ClosingBalance, "#0070F4")
        ];

        for (int i = 0; i < kpis.Length; i++)
        {
            int col = 1 + (i * 2);
            ws.Cell(4, col).Value = kpis[i].Label;
            ws.Cell(4, col).Style.Font.Bold = true;
            ws.Cell(4, col).Style.Fill.BackgroundColor = XLColor.FromHtml("#F1F5F9");

            IXLCell valCell = ws.Cell(5, col);
            valCell.Value = kpis[i].Value;
            valCell.Style.NumberFormat.Format = "#,##0";
            valCell.Style.Font.Bold = true;
            valCell.Style.Font.FontColor = XLColor.FromHtml(kpis[i].HexColor);
        }

        string[] headers =
        [
            "Mã phiếu",
            "Thời gian",
            "Loại phiếu",
            "Hạng mục",
            "Đối tác",
            "Phương thức",
            "Thu (+)",
            "Chi (-)",
            "Chứng từ tham chiếu",
            "Trạng thái / Diễn giải"
        ];

        const int headerRow = 7;
        for (int c = 0; c < headers.Length; c++)
        {
            IXLCell cell = ws.Cell(headerRow, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0070F4");
            cell.Style.Alignment.Horizontal = c is 6 or 7 ? XLAlignmentHorizontalValues.Right : XLAlignmentHorizontalValues.Left;
        }

        int row = headerRow + 1;
        foreach (CashVoucherDto item in data.Items)
        {
            ws.Cell(row, 1).Value = item.Code;
            ws.Cell(row, 2).Value = item.VoucherDate.ToVietnamTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            ws.Cell(row, 3).Value = item.VoucherTypeLabel;
            ws.Cell(row, 4).Value = item.CategoryLabel;
            ws.Cell(row, 5).Value = string.IsNullOrWhiteSpace(item.PartnerName)
                ? "—"
                : $"{item.PartnerCode} — {item.PartnerName}";
            ws.Cell(row, 6).Value = item.PaymentMethodLabel;

            bool isCancelled = item.Status == InvoiceStatus.Cancelled;

            IXLCell receiptCell = ws.Cell(row, 7);
            receiptCell.Value = !isCancelled && item.VoucherType == VoucherType.Receipt ? item.Amount : 0m;
            receiptCell.Style.NumberFormat.Format = "#,##0";

            IXLCell paymentCell = ws.Cell(row, 8);
            paymentCell.Value = !isCancelled && item.VoucherType == VoucherType.Payment ? item.Amount : 0m;
            paymentCell.Style.NumberFormat.Format = "#,##0";

            ws.Cell(row, 9).Value = string.IsNullOrWhiteSpace(item.ReferenceInvoiceCode)
                ? "—"
                : item.ReferenceInvoiceCode;

            string statusText = isCancelled
                ? $"[Đã hủy — {item.Amount.ToString("#,##0", CultureInfo.InvariantCulture)} đ: {item.CancelReason}] {item.Description}".Trim()
                : (item.Description ?? "Hoàn thành");
            ws.Cell(row, 10).Value = statusText;
            row++;
        }

        if (data.Items.Count > 0)
        {
            ws.Range(headerRow, 1, row - 1, 10).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            ws.Range(headerRow, 1, row - 1, 10).Style.Border.InsideBorder = XLBorderStyleValues.Hair;
        }

        ExcelExportGuard.AutoAdjustColumnsIfSafe(ws, data.Items.Count, 10, 8.0, 48.0);

        using MemoryStream ms = new();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }
}
