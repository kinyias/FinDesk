using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Accounting.Application.Features.Auth;
using Accounting.Application.Features.Cashbook;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Partners;
using Accounting.Application.Features.Users;
using Accounting.Domain.Enums;
using Accounting.Infrastructure.Excel;
using ClosedXML.Excel;
using Xunit;
using Xunit.Abstractions;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class CatalogAndBenchmarkTests(
    FinDeskWebApplicationFactory factory,
    ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
    [Fact]
    public async Task CategoriesUnitsProductsPartnersAndCashbook_CrudAndInvariants_WorkEndToEnd()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        // 1. Cây nhóm hàng 3 cấp (tối đa 3 cấp, cấp 4 bị chặn)
        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        CategoryDto rootCat = await PostJsonAsync<CategoryDto>(client, "/api/categories", new CreateCategoryRequest($"Vật tư {tag}", null, null));
        CategoryDto level2 = await PostJsonAsync<CategoryDto>(client, "/api/categories", new CreateCategoryRequest($"Ống thép {tag}", rootCat.Id, null));
        CategoryDto level3 = await PostJsonAsync<CategoryDto>(client, "/api/categories", new CreateCategoryRequest($"Thép hộp {tag}", level2.Id, null));

        HttpResponseMessage level4Resp = await client.PostAsJsonAsync("/api/categories", new CreateCategoryRequest($"Quá sâu {tag}", level3.Id, null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, level4Resp.StatusCode);

        // 2. Lấy đơn vị tính & tạo sản phẩm tự sinh SKU + nhập tồn đầu kỳ + soft delete
        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Assert.NotNull(units);
        Guid unitId = units[0].Id;

        ProductSummaryDto autoSkuProduct = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            null,
            $"893{tag}01",
            $"Thép mạ kẽm {tag}",
            level3.Id,
            unitId,
            250_000m,
            10m,
            "40x40",
            "Ghi chú tạo mới",
            50m,
            195_000m));

        Assert.StartsWith("SP-", autoSkuProduct.Sku, StringComparison.Ordinal);
        Assert.Equal(50m, autoSkuProduct.CurrentStock);
        Assert.Equal(195_000m, autoSkuProduct.CurrentAvgCost);
        Assert.Equal("Ghi chú tạo mới", autoSkuProduct.Notes);

        // Sửa hàng hóa và xác minh Notes được trả về qua GET và lưu đúng
        HttpResponseMessage updateResp = await client.PutAsJsonAsync(
            $"/api/products/{autoSkuProduct.Id}",
            new UpdateProductRequest(
                autoSkuProduct.Sku,
                autoSkuProduct.Barcode,
                autoSkuProduct.Name,
                autoSkuProduct.CategoryId,
                autoSkuProduct.UnitId,
                autoSkuProduct.DefaultSalePrice,
                autoSkuProduct.MinStock,
                autoSkuProduct.Specification,
                "Ghi chú sau cập nhật",
                true),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        ProductSummaryDto? updatedProduct = await updateResp.Content.ReadFromJsonAsync<ProductSummaryDto>(WebJsonOptions);
        Assert.Equal("Ghi chú sau cập nhật", updatedProduct?.Notes);

        ProductSummaryDto? fetchedProduct = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{autoSkuProduct.Id}", WebJsonOptions);
        Assert.Equal("Ghi chú sau cập nhật", fetchedProduct?.Notes);

        // Soft delete sản phẩm đã có giao dịch tồn đầu kỳ -> IsActive = false
        HttpResponseMessage softDelResp = await client.DeleteAsync($"/api/products/{autoSkuProduct.Id}");
        Assert.Equal(HttpStatusCode.OK, softDelResp.StatusCode);
        DeleteProductResult? softDelBody = await softDelResp.Content.ReadFromJsonAsync<DeleteProductResult>(WebJsonOptions);
        Assert.NotNull(softDelBody);
        Assert.True(softDelBody.SoftDeleted);

        ProductSummaryDto? deactivated = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{autoSkuProduct.Id}", WebJsonOptions);
        Assert.NotNull(deactivated);
        Assert.False(deactivated.IsActive);

        // 3. Đối tác + Công nợ đầu kỳ + Sổ quỹ Thu nợ + Hủy phiếu thu đảo công nợ
        PartnerDto customer = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null,
            $"Công ty Minh Phát {tag}",
            PartnerType.Customer,
            $"0909{tag}",
            "TP.HCM",
            null,
            null,
            null,
            0m,
            0m));
        Assert.StartsWith("KH-", customer.Code, StringComparison.Ordinal);

        HttpResponseMessage openingDebtResp = await client.PostAsJsonAsync(
            $"/api/partners/{customer.Id}/opening-balance",
            new SetOpeningDebtRequest(DebtType.Receivable, 10_000_000m, null, "Nợ đầu kỳ 2026"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.OK, openingDebtResp.StatusCode);
        PartnerDto? afterOpening = await openingDebtResp.Content.ReadFromJsonAsync<PartnerDto>(WebJsonOptions);
        Assert.Equal(10_000_000m, afterOpening?.CurrentReceivable);

        CashVoucherDto receipt = await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers", new CreateCashVoucherRequest(
            VoucherType.Receipt,
            VoucherCategory.CustomerDebtCollection,
            customer.Id,
            3_000_000m,
            PaymentMethod.BankTransfer,
            DateTimeOffset.UtcNow,
            "Thu nợ đợt 1"));
        Assert.StartsWith("PT-", receipt.Code, StringComparison.Ordinal);

        PartnerDto? afterReceipt = await client.GetFromJsonAsync<PartnerDto>($"/api/partners/{customer.Id}", WebJsonOptions);
        Assert.Equal(7_000_000m, afterReceipt?.CurrentReceivable);

        HttpResponseMessage cancelResp = await client.PostAsJsonAsync(
            $"/api/cash-vouchers/{receipt.Id}/cancel",
            new CancelCashVoucherRequest("Khách báo chuyển nhầm tài khoản"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);

        PartnerDto? afterCancel = await client.GetFromJsonAsync<PartnerDto>($"/api/partners/{customer.Id}", WebJsonOptions);
        Assert.Equal(10_000_000m, afterCancel?.CurrentReceivable);
    }

    [Fact]
    public async Task ExcelImport1000Products_CompletesUnder3Seconds_AndQuickSearchOn10000ProductsCompletesUnder150ms()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        // 1. Tạo file Excel lỗi để kiểm tra Preview báo lỗi chi tiết theo từng dòng
        byte[] invalidWorkbook = BuildProductWorkbook(
        [
            ("ERR-01", "893ERR01", "", "Nhóm A", "Cái", 10000m, 8000m, 5m, 1m),
            ("ERR-02", "893ERR02", "Sản phẩm âm giá", "Nhóm A", "Cái", -500m, 8000m, 5m, 1m)
        ]);
        using (MultipartFormDataContent badForm = CreateExcelMultipart(invalidWorkbook, "bad.xlsx"))
        {
            HttpResponseMessage previewBadResp = await client.PostAsync("/api/products/import/preview", badForm);
            Assert.Equal(HttpStatusCode.OK, previewBadResp.StatusCode);
            string badJson = await previewBadResp.Content.ReadAsStringAsync();
            ProductImportPreviewResponse? badPreview = JsonSerializer.Deserialize<ProductImportPreviewResponse>(badJson, WebJsonOptions);
            Assert.NotNull(badPreview);
            Assert.True(badPreview.ErrorCount == 2, $"Expected ErrorCount=2, got {badPreview.ErrorCount}. Payload: {badJson}");
            Assert.Contains("Thiếu Tên hàng hóa", badPreview.Rows[0].ErrorMessage);
        }

        // 2. Benchmark Import 1.000 mã hàng + tồn đầu kỳ (< 3.000 ms)
        string batchTag = Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
        byte[] excel1000 = BuildGeneratedWorkbook(batchTag, startIndex: 1, count: 1000);

        using (MultipartFormDataContent previewForm = CreateExcelMultipart(excel1000, "1000.xlsx"))
        {
            HttpResponseMessage prevResp = await client.PostAsync("/api/products/import/preview", previewForm);
            prevResp.EnsureSuccessStatusCode();
            ProductImportPreviewResponse? prev = await prevResp.Content.ReadFromJsonAsync<ProductImportPreviewResponse>(WebJsonOptions);
            Assert.NotNull(prev);
            Assert.Equal(1000, prev.ValidCount);
            Assert.Equal(0, prev.ErrorCount);
        }

        Stopwatch importSw = Stopwatch.StartNew();
        using (MultipartFormDataContent confirmForm = CreateExcelMultipart(excel1000, "1000.xlsx"))
        {
            HttpResponseMessage confirmResp = await client.PostAsync("/api/products/import/confirm", confirmForm);
            confirmResp.EnsureSuccessStatusCode();
            importSw.Stop();

            ProductImportConfirmResponse? confirm = await confirmResp.Content.ReadFromJsonAsync<ProductImportConfirmResponse>(WebJsonOptions);
            Assert.NotNull(confirm);
            Assert.Equal(1000, confirm.ImportedCount);
            output.WriteLine($"Import 1,000 products: server={confirm.ElapsedMilliseconds}ms, e2e-http={importSw.ElapsedMilliseconds}ms");
            Assert.True(importSw.ElapsedMilliseconds < 3000, $"Import 1,000 products took {importSw.ElapsedMilliseconds}ms (>= 3000ms).");
        }

        // 3. Nạp thêm 9.000 mã hàng nữa để đạt 10.000+ sản phẩm cho benchmark Quick Search (< 150ms)
        for (int chunk = 0; chunk < 3; chunk++)
        {
            byte[] excel3000 = BuildGeneratedWorkbook(batchTag, startIndex: 1001 + (chunk * 3000), count: 3000);
            using MultipartFormDataContent form3k = CreateExcelMultipart(excel3000, $"chunk_{chunk}.xlsx");
            HttpResponseMessage resp3k = await client.PostAsync("/api/products/import/confirm", form3k);
            resp3k.EnsureSuccessStatusCode();
        }

        // Thêm 1 sản phẩm đặc trưng tiếng Việt có dấu để test tìm kiếm không dấu
        string specialSku = $"VN-{batchTag}-9999";
        string specialBarcode = $"893{batchTag}9999";
        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            specialSku,
            specialBarcode,
            $"Ống thép mạ kẽm Hòa Phát đặc biệt {batchTag}",
            null,
            units![0].Id,
            320_000m,
            5m,
            "Phi 42",
            null,
            25m,
            270_000m));

        // Warm-up 1 query để JIT & connection pool ổn định (tương đương thực tế desktop đang chạy)
        _ = await client.GetStringAsync($"/api/products/quick-search?q={Uri.EscapeDataString(specialBarcode)}");

        // 3a. Benchmark Barcode exact match
        Stopwatch barcodeSw = Stopwatch.StartNew();
        string barcodeJson = await client.GetStringAsync($"/api/products/quick-search?q={Uri.EscapeDataString(specialBarcode)}");
        barcodeSw.Stop();
        output.WriteLine($"QuickSearch Barcode (10k+ products): {barcodeSw.ElapsedMilliseconds}ms");
        Assert.Contains(specialSku, barcodeJson);
        Assert.True(barcodeSw.ElapsedMilliseconds < 150, $"Barcode quick-search took {barcodeSw.ElapsedMilliseconds}ms (>= 150ms).");

        // 3b. Benchmark Prefix SKU match
        Stopwatch skuSw = Stopwatch.StartNew();
        string skuJson = await client.GetStringAsync($"/api/products/quick-search?q={Uri.EscapeDataString($"IMP-{batchTag}-0050")}");
        skuSw.Stop();
        output.WriteLine($"QuickSearch SKU Prefix (10k+ products): {skuSw.ElapsedMilliseconds}ms");
        Assert.Contains($"IMP-{batchTag}-00500", skuJson);
        Assert.True(skuSw.ElapsedMilliseconds < 150, $"SKU quick-search took {skuSw.ElapsedMilliseconds}ms (>= 150ms).");

        // 3c. Benchmark Unaccented Vietnamese query + kiểm tra RBAC ẩn giá vốn với SalesStaff
        List<RoleDto>? roles = await client.GetFromJsonAsync<List<RoleDto>>("/api/roles", WebJsonOptions);
        Guid salesRoleId = roles!.First(r => r.Name == "SalesStaff").Id;
        string salesUser = $"qs_sales_{batchTag}";
        await PostJsonAsync<UserDto>(client, "/api/users", new CreateUserRequest(
            salesUser, "Sales@123", "NV POS", null, null, salesRoleId, true));
        AuthResponse salesAuth = await LoginAsync(client, salesUser, "Sales@123");

        using HttpClient salesClient = factory.CreateClient();
        salesClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", salesAuth.AccessToken);

        // Warm-up auth pipeline
        _ = await salesClient.GetStringAsync($"/api/products/quick-search?q={Uri.EscapeDataString(specialBarcode)}");

        Stopwatch viSw = Stopwatch.StartNew();
        string viJson = await salesClient.GetStringAsync(
            $"/api/products/quick-search?q={Uri.EscapeDataString($"ong thep ma kem hoa phat dac biet {batchTag}")}");
        viSw.Stop();
        output.WriteLine($"QuickSearch Vietnamese Unaccented (10k+ products): {viSw.ElapsedMilliseconds}ms");
        Assert.Contains(specialSku, viJson);
        Assert.DoesNotContain("currentAvgCost", viJson, StringComparison.OrdinalIgnoreCase);
        Assert.True(viSw.ElapsedMilliseconds < 150, $"Vietnamese unaccented quick-search took {viSw.ElapsedMilliseconds}ms (>= 150ms).");

        // 4. Kiểm tra Export Excel sản phẩm: SalesStaff không có cột "Giá vốn TB"
        byte[] salesExportBytes = await salesClient.GetByteArrayAsync($"/api/products/export?search={Uri.EscapeDataString(specialSku)}");
        using MemoryStream salesExportStream = new(salesExportBytes);
        using XLWorkbook exportedWb = new(salesExportStream);
        IXLWorksheet sheet = exportedWb.Worksheets.First();
        List<string> exportedHeaders = Enumerable.Range(1, 12)
            .Select(c => sheet.Cell(1, c).GetString())
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .ToList();
        Assert.DoesNotContain("Giá vốn TB", exportedHeaders);
        Assert.Contains("Giá bán", exportedHeaders);
    }

    [Fact]
    public async Task ExcelImport_ParsesVietnameseAndInvariantDecimalFormatsAccurately()
    {
        Assert.True(ProductExcelService.TryParseExcelDecimal("150.000", out decimal d1) && d1 == 150_000m);
        Assert.True(ProductExcelService.TryParseExcelDecimal("1.250.000", out decimal d2) && d2 == 1_250_000m);
        Assert.True(ProductExcelService.TryParseExcelDecimal("1.250.000,5", out decimal d3) && d3 == 1_250_000.5m);
        Assert.True(ProductExcelService.TryParseExcelDecimal("2,5", out decimal d4) && d4 == 2.5m);
        Assert.True(ProductExcelService.TryParseExcelDecimal("12.5", out decimal d5) && d5 == 12.5m);
        Assert.True(ProductExcelService.TryParseExcelDecimal("1,250,000.50", out decimal d6) && d6 == 1_250_000.5m);
        Assert.True(ProductExcelService.TryParseExcelDecimal("12.3456", out decimal d7) && d7 == 12.3456m);
        Assert.True(ProductExcelService.TryParseExcelDecimal("150.000 đ", out decimal d8) && d8 == 150_000m);
        Assert.False(ProductExcelService.TryParseExcelDecimal("abc", out _));

        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        using XLWorkbook wb = new();
        IXLWorksheet sheet = wb.Worksheets.Add("HangHoa");
        // Row 2: Text cells định dạng Việt Nam ("150.000", "100.000,5", "2,5", "0,5")
        sheet.Cell(2, 1).Value = $"VN-{tag}-1";
        sheet.Cell(2, 2).Value = string.Empty;
        sheet.Cell(2, 3).Value = $"Sản phẩm text VN {tag}";
        sheet.Cell(2, 4).Value = "Nhóm VN";
        sheet.Cell(2, 5).Value = "Cái";
        sheet.Cell(2, 6).SetValue("150.000");
        sheet.Cell(2, 7).SetValue("100.000,5");
        sheet.Cell(2, 8).SetValue("2,5");
        sheet.Cell(2, 9).SetValue("0,5");

        // Row 3: Text cells định dạng dấu chấm thập phân ("12.5", "1,250,000.50")
        sheet.Cell(3, 1).Value = $"VN-{tag}-2";
        sheet.Cell(3, 2).Value = string.Empty;
        sheet.Cell(3, 3).Value = $"Sản phẩm text EN {tag}";
        sheet.Cell(3, 4).Value = "Nhóm VN";
        sheet.Cell(3, 5).Value = "Cái";
        sheet.Cell(3, 6).SetValue("1,250,000.50");
        sheet.Cell(3, 7).SetValue("1.250.000");
        sheet.Cell(3, 8).SetValue("12.3456");
        sheet.Cell(3, 9).SetValue("1.5");

        using MemoryStream ms = new();
        wb.SaveAs(ms);

        using MultipartFormDataContent previewForm = CreateExcelMultipart(ms.ToArray(), "vn_formats.xlsx");
        HttpResponseMessage previewResp = await client.PostAsync("/api/products/import/preview", previewForm);
        previewResp.EnsureSuccessStatusCode();
        ProductImportPreviewResponse? preview = await previewResp.Content.ReadFromJsonAsync<ProductImportPreviewResponse>(WebJsonOptions);
        Assert.NotNull(preview);
        Assert.Equal(2, preview.ValidCount);
        Assert.Equal(0, preview.ErrorCount);

        Assert.Equal(150_000m, preview.Rows[0].DefaultSalePrice);
        Assert.Equal(100_000.5m, preview.Rows[0].OpeningCost);
        Assert.Equal(2.5m, preview.Rows[0].OpeningStock);
        Assert.Equal(0.5m, preview.Rows[0].MinStock);

        Assert.Equal(1_250_000.5m, preview.Rows[1].DefaultSalePrice);
        Assert.Equal(1_250_000m, preview.Rows[1].OpeningCost);
        Assert.Equal(12.3456m, preview.Rows[1].OpeningStock);
        Assert.Equal(1.5m, preview.Rows[1].MinStock);
    }

    private static byte[] BuildGeneratedWorkbook(string batchTag, int startIndex, int count)
    {
        using XLWorkbook wb = new();
        IXLWorksheet sheet = wb.Worksheets.Add("HangHoa");
        string[] headers =
        [
            "Mã hàng (SKU)", "Mã vạch", "Tên hàng hóa", "Nhóm hàng", "Đơn vị tính",
            "Giá bán", "Giá vốn đầu kỳ", "Tồn đầu kỳ", "Tồn tối thiểu", "Quy cách", "Ghi chú"
        ];
        for (int c = 1; c <= headers.Length; c++)
        {
            sheet.Cell(1, c).Value = headers[c - 1];
        }

        for (int i = 0; i < count; i++)
        {
            int idx = startIndex + i;
            int row = i + 2;
            sheet.Cell(row, 1).Value = $"IMP-{batchTag}-{idx:D5}";
            sheet.Cell(row, 2).Value = $"893{batchTag}{idx:D5}";
            sheet.Cell(row, 3).Value = $"Vật tư xây dựng mẫu số {idx} {batchTag}";
            sheet.Cell(row, 4).Value = idx % 2 == 0 ? $"Nhóm Vật Tư {batchTag}" : $"Nhóm Phụ Kiện {batchTag}";
            sheet.Cell(row, 5).Value = idx % 3 == 0 ? "Thùng" : "Cái";
            sheet.Cell(row, 6).Value = 120_000m + (idx % 50) * 1000m;
            sheet.Cell(row, 7).Value = 90_000m + (idx % 50) * 1000m;
            sheet.Cell(row, 8).Value = 10m;
            sheet.Cell(row, 9).Value = 2m;
            sheet.Cell(row, 10).Value = "Tiêu chuẩn";
            sheet.Cell(row, 11).Value = string.Empty;
        }

        using MemoryStream ms = new();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static byte[] BuildProductWorkbook(
        IEnumerable<(string Sku, string Barcode, string Name, string Category, string Unit, decimal SalePrice, decimal Cost, decimal Stock, decimal Min)> rows)
    {
        using XLWorkbook wb = new();
        IXLWorksheet sheet = wb.Worksheets.Add("HangHoa");
        int row = 2;
        foreach (var r in rows)
        {
            sheet.Cell(row, 1).Value = r.Sku;
            sheet.Cell(row, 2).Value = r.Barcode;
            sheet.Cell(row, 3).Value = r.Name;
            sheet.Cell(row, 4).Value = r.Category;
            sheet.Cell(row, 5).Value = r.Unit;
            sheet.Cell(row, 6).Value = r.SalePrice;
            sheet.Cell(row, 7).Value = r.Cost;
            sheet.Cell(row, 8).Value = r.Stock;
            sheet.Cell(row, 9).Value = r.Min;
            row++;
        }

        using MemoryStream ms = new();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static MultipartFormDataContent CreateExcelMultipart(byte[] bytes, string fileName)
    {
        MultipartFormDataContent form = new();
        ByteArrayContent content = new(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(content, "file", fileName);
        return form;
    }

    private static async Task<AuthResponse> LoginAsync(HttpClient client, string username, string password)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    private static async Task<T> PostJsonAsync<T>(HttpClient client, string url, object body)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync(url, body, WebJsonOptions);
        string text = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.IsSuccessStatusCode, $"POST {url} failed ({resp.StatusCode}): {text}");
        return JsonSerializer.Deserialize<T>(text, WebJsonOptions)!;
    }
}
