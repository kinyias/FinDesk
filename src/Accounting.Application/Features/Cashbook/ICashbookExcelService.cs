namespace Accounting.Application.Features.Cashbook;

public interface ICashbookExcelService
{
    Task<byte[]> ExportCashbookAsync(CashVoucherFilterRequest filter, CancellationToken cancellationToken = default);
}
