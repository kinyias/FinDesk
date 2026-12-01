using Accounting.Application.Features.Partners;

namespace Accounting.Application.Features.Catalog;

public sealed record ProductImportRowPreviewDto(
    int RowNumber,
    string? Sku,
    string? Barcode,
    string Name,
    string? CategoryName,
    string UnitName,
    decimal DefaultSalePrice,
    decimal OpeningCost,
    decimal OpeningStock,
    decimal MinStock,
    string? Specification,
    string? Notes,
    bool IsValid,
    string? ErrorMessage);

public sealed record ProductImportPreviewResponse(
    int TotalRows,
    int ValidCount,
    int ErrorCount,
    IReadOnlyList<ProductImportRowPreviewDto> Rows);

public sealed record ProductImportConfirmResponse(
    int ImportedCount,
    int CreatedCategoriesCount,
    int CreatedUnitsCount,
    long ElapsedMilliseconds);

public interface IProductExcelService
{
    byte[] GenerateImportTemplate();
    Task<ProductImportPreviewResponse> PreviewImportAsync(Stream excelStream, CancellationToken cancellationToken = default);
    Task<ProductImportConfirmResponse> ConfirmImportAsync(Stream excelStream, CancellationToken cancellationToken = default);
    Task<byte[]> ExportProductsAsync(ProductFilterRequest filter, bool includeCost, CancellationToken cancellationToken = default);
    Task<byte[]> ExportPartnersAsync(PartnerFilterRequest filter, CancellationToken cancellationToken = default);
}
