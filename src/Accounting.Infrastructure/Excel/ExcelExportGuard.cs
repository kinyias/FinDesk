using Accounting.Application.Common.Exceptions;
using ClosedXML.Excel;

namespace Accounting.Infrastructure.Excel;

public static class ExcelExportGuard
{
    public const int MaxExportRows = 50_000;
    public const int MaxAutoAdjustRows = 2_000;

    public static void EnsureRowLimit(int rowCount, string reportLabel)
    {
        if (rowCount > MaxExportRows)
        {
            throw new BusinessRuleException(
                $"Báo cáo '{reportLabel}' có {rowCount:N0} dòng, vượt giới hạn xuất Excel tối đa ({MaxExportRows:N0} dòng). Vui lòng thu hẹp khoảng thời gian hoặc bộ lọc rồi thử lại.",
                "EXCEL_ROW_LIMIT_EXCEEDED");
        }
    }

    public static void AutoAdjustColumnsIfSafe(
        IXLWorksheet worksheet,
        int rowCount,
        int columnCount,
        double minWidth = 8.0,
        double maxWidth = 44.0,
        double fallbackWidth = 18.0)
    {
        if (columnCount <= 0)
        {
            return;
        }

        if (rowCount <= MaxAutoAdjustRows)
        {
            worksheet.Columns(1, columnCount).AdjustToContents(minWidth, maxWidth);
            return;
        }

        worksheet.Columns(1, columnCount).Width = fallbackWidth;
    }
}
