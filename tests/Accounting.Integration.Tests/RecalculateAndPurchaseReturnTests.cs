using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Accounting.Application.Features.Auth;
using Accounting.Application.Features.Cashbook;
using Accounting.Application.Features.Catalog;
using Accounting.Application.Features.Partners;
using Accounting.Application.Features.Purchases;
using Accounting.Application.Features.Sales;
using Accounting.Application.Features.SystemSettings;
using Accounting.Domain.Common;
using Accounting.Domain.Entities.Documents;
using Accounting.Domain.Entities.Ledgers;
using Accounting.Domain.Enums;
using Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class RecalculateAndPurchaseReturnTests(FinDeskWebApplicationFactory factory)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task ExcelReconciliation_BackdatedPurchase_CancelPurchase_PurchaseReturn_AndNegativeStock_MatchExact()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset tBase = new(2026, 5, 1, 9, 0, 0, TimeSpan.FromHours(7));

        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Đối Soát {tag}", PartnerType.Supplier, $"0933{tag}", null, null, null, null, 0m, 0m));

        PartnerDto customer = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"KH Đối Soát {tag}", PartnerType.Customer, $"0944{tag}", null, null, null, null, 0m, 0m));

        ProductSummaryDto product = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            $"REC-{tag}", null, $"Thép chuẩn đối soát {tag}", null, unitId, 160_000m, 2m, null, null, 0m, 0m));

        // 1. Ngày 01/05 (PN-1): Nhập 10 cái @ 100.000 -> Tồn = 10, MAC = 100.000
        PurchaseInvoiceDetailDto pn1 = await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tBase, 0m, 0m, 0m, PaymentMethod.Cash, "Lô 1",
                [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 100_000m, 0m)]));

        // 2. Ngày 03/05 (PN-2): Nhập 10 cái @ 130.000 (trả trước 500.000 TM) -> Tồn = 20, MAC = 115.000
        PurchaseInvoiceDetailDto pn2 = await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tBase.AddDays(2), 0m, 0m, 500_000m, PaymentMethod.Cash, "Lô 2",
                [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 130_000m, 0m)]));

        ProductSummaryDto? afterPn2 = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
        Assert.Equal(20m, afterPn2!.CurrentStock);
        Assert.Equal(115_000m, afterPn2.CurrentAvgCost);

        // 3. Ngày 04/05 (HD-1): Ghi nhận hóa đơn bán 6 cái -> ban đầu chụp UnitCostSnapshot = 115.000, Tồn = 14
        Guid saleInvoiceId;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
            await db.LockProductsForUpdateAsync([product.Id]);
            var prodEntity = await db.Products.FirstAsync(p => p.Id == product.Id);

            SalesInvoice sale = new()
            {
                Code = $"HD-REC-{tag}-01",
                CustomerId = customer.Id,
                InvoiceDate = tBase.AddDays(3),
                SubTotal = 960_000m,
                TotalAmount = 960_000m,
                Status = InvoiceStatus.Completed,
                CreatedBy = "admin"
            };
            sale.Items.Add(new SalesInvoiceItem
            {
                SalesInvoiceId = sale.Id,
                ProductId = product.Id,
                Quantity = 6m,
                UnitPrice = 160_000m,
                UnitCostSnapshot = prodEntity.CurrentAvgCost,
                TotalLineAmount = 960_000m
            });
            db.SalesInvoices.Add(sale);
            db.InventoryTransactions.Add(new InventoryTransaction
            {
                ProductId = product.Id,
                TransactionDate = tBase.AddDays(3),
                RefType = InventoryRefType.Sale,
                RefId = sale.Id,
                RefCode = sale.Code,
                QtyChange = -6m,
                UnitCost = prodEntity.CurrentAvgCost,
                TotalCostChange = -AccountingMath.RoundMoney(6m * prodEntity.CurrentAvgCost),
                BalanceQtyAfter = 14m,
                AvgCostAfter = prodEntity.CurrentAvgCost,
                CreatedBy = "admin"
            });
            prodEntity.CurrentStock = 14m;
            await db.SaveChangesAsync();
            saleInvoiceId = sale.Id;
        }

        // 4. Nhập LÙI NGÀY 02/05 (PN-0): Nhập 20 cái @ 85.000!
        // Kỳ vọng Replay:
        //   01/05 PN-1 (+10 @ 100k) -> Tồn 10, MAC 100k
        //   02/05 PN-0 (+20 @ 85k)  -> Tồn 30, MAC 90k
        //   03/05 PN-2 (+10 @ 130k) -> Tồn 40, MAC 100k
        //   04/05 HD-1 (-6)         -> Tồn 34, UnitCostSnapshot = 100.000 (được tự động sửa từ 115k -> 100k!)
        PurchaseInvoiceDetailDto pn0 = await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tBase.AddDays(1), 0m, 0m, 0m, PaymentMethod.Cash, "Lô 0 nhập lùi ngày",
                [new SavePurchaseInvoiceItemRequest(product.Id, 20m, 85_000m, 0m)]));

        ProductSummaryDto? afterBackdated = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
        Assert.Equal(34m, afterBackdated!.CurrentStock);
        Assert.Equal(100_000m, afterBackdated.CurrentAvgCost);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
            decimal snapshot = await db.SalesInvoiceItems
                .Where(i => i.SalesInvoiceId == saleInvoiceId && i.ProductId == product.Id)
                .Select(i => i.UnitCostSnapshot)
                .FirstAsync();
            Assert.Equal(100_000m, snapshot);
        }

        // 5. Hủy phiếu nhập cũ PN-2 (ngày 03/05, tổng 1.300.000, đã trả 500.000):
        // Kỳ vọng Replay:
        //   01/05 PN-1 (+10 @ 100k) -> 10, 100k
        //   02/05 PN-0 (+20 @ 85k)  -> 30, 90k
        //   03/05 PN-2 (+10) & Hủy PN-2 (-10) -> 30, 90k
        //   04/05 HD-1 (-6)         -> Tồn 24, UnitCostSnapshot cập nhật thành 90.000!
        //   Phiếu chi 500.000 tự hủy; Nợ NCC = PN-1 (1.000.000) + PN-0 (1.700.000) = 2.700.000
        HttpResponseMessage cancelPn2Resp = await client.PostAsJsonAsync(
            $"/api/purchase-invoices/{pn2.Id}/cancel",
            new CancelPurchaseInvoiceRequest("Hủy lô 2 do sai hóa đơn NCC"),
            WebJsonOptions);
        cancelPn2Resp.EnsureSuccessStatusCode();
        PurchaseInvoiceDetailDto? cancelledPn2 = await cancelPn2Resp.Content.ReadFromJsonAsync<PurchaseInvoiceDetailDto>(WebJsonOptions);
        Assert.Equal(InvoiceStatus.Cancelled, cancelledPn2!.Status);
        Assert.Equal(InvoiceStatus.Cancelled, cancelledPn2.PaymentVouchers[0].Status);

        ProductSummaryDto? afterCancel = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
        Assert.Equal(24m, afterCancel!.CurrentStock);
        Assert.Equal(90_000m, afterCancel.CurrentAvgCost);

        PartnerDto? supplierAfterCancel = await client.GetFromJsonAsync<PartnerDto>($"/api/partners/{supplier.Id}", WebJsonOptions);
        Assert.Equal(2_700_000m, supplierAfterCancel!.CurrentPayable!.Value);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
            var saleTx = await db.InventoryTransactions.AsNoTracking()
                .FirstAsync(t => t.RefId == saleInvoiceId && t.ProductId == product.Id);
            Assert.Equal(90_000m, saleTx.UnitCost);
            Assert.Equal(-540_000m, saleTx.TotalCostChange);
            Assert.Equal(24m, saleTx.BalanceQtyAfter);
            Assert.Equal(90_000m, saleTx.AvgCostAfter);

            decimal snapshot = await db.SalesInvoiceItems
                .Where(i => i.SalesInvoiceId == saleInvoiceId && i.ProductId == product.Id)
                .Select(i => i.UnitCostSnapshot)
                .FirstAsync();
            Assert.Equal(90_000m, snapshot);
        }

        // 6. Trả hàng nhập (ngày 05/05): trả 4 cái từ PN-1 (NetUnitCost = 100.000), NCC hoàn 150.000 tiền mặt
        // Pool trước trả: 24 * 90.000 = 2.160.000
        // Trả 4 * 100.000 = 400.000 -> Tồn = 20, Pool = 1.760.000 -> CurrentAvgCost = 88.000
        // Nợ NCC giảm 400.000 + hoàn 150.000 = giảm ròng 250.000 -> còn 2.450.000
        ReturnablePurchaseInfoDto? returnable = await client.GetFromJsonAsync<ReturnablePurchaseInfoDto>(
            $"/api/purchase-returns/from-purchase/{pn1.Id}", WebJsonOptions);
        Assert.NotNull(returnable);
        Assert.Single(returnable.Items);
        Assert.Equal(10m, returnable.Items[0].RemainingQuantity);

        PurchaseReturnDetailDto retDoc = await PostJsonAsync<PurchaseReturnDetailDto>(client, "/api/purchase-returns",
            new CreatePurchaseReturnRequest(
                supplier.Id,
                pn1.Id,
                tBase.AddDays(4),
                150_000m,
                PaymentMethod.Cash,
                "Trả 4 cái lỗi từ PN-1",
                [new CreatePurchaseReturnItemRequest(product.Id, returnable.Items[0].PurchaseInvoiceItemId, 4m)]));

        Assert.StartsWith("THN-", retDoc.Code, StringComparison.Ordinal);
        Assert.Equal(400_000m, retDoc.TotalAmount);
        Assert.Equal(150_000m, retDoc.RefundedAmount);
        Assert.Single(retDoc.RefundVouchers);
        Assert.StartsWith("PT-", retDoc.RefundVouchers[0].Code, StringComparison.Ordinal);

        ProductSummaryDto? afterReturn = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
        Assert.Equal(20m, afterReturn!.CurrentStock);
        Assert.Equal(88_000m, afterReturn.CurrentAvgCost);

        PartnerDto? supplierAfterReturn = await client.GetFromJsonAsync<PartnerDto>($"/api/partners/{supplier.Id}", WebJsonOptions);
        Assert.Equal(2_450_000m, supplierAfterReturn!.CurrentPayable!.Value);

        // Chặn trả vượt số lượng còn lại (hoặc hủy PN-1 khi đã phát sinh THN)
        HttpResponseMessage cancelPn1Resp = await client.PostAsJsonAsync(
            $"/api/purchase-invoices/{pn1.Id}/cancel",
            new CancelPurchaseInvoiceRequest("Thử hủy sau khi đã trả hàng"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, cancelPn1Resp.StatusCode);

        // 7. Bán tiếp 5 cái ngày 06/05 (HD-2 -> tồn còn 15 với giá vốn 88.000).
        // Lúc này nếu hủy PN-0 (+20) sẽ khiến tồn bị âm -5 -> mặc định AllowNegativeStock=false phải CHẶN (422),
        // bật AllowNegativeStock=true sẽ cho phép âm (-5) và khi nhập bù lô mới PN-3 (+10 @ 125k) MAC tự reset về 125.000!
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
            await db.LockProductsForUpdateAsync([product.Id]);
            var prodEntity = await db.Products.FirstAsync(p => p.Id == product.Id);

            SalesInvoice sale2 = new()
            {
                Code = $"HD-REC-{tag}-02",
                CustomerId = customer.Id,
                InvoiceDate = tBase.AddDays(5),
                SubTotal = 800_000m,
                TotalAmount = 800_000m,
                Status = InvoiceStatus.Completed,
                CreatedBy = "admin"
            };
            sale2.Items.Add(new SalesInvoiceItem
            {
                SalesInvoiceId = sale2.Id,
                ProductId = product.Id,
                Quantity = 5m,
                UnitPrice = 160_000m,
                UnitCostSnapshot = prodEntity.CurrentAvgCost,
                TotalLineAmount = 800_000m
            });
            db.SalesInvoices.Add(sale2);
            db.InventoryTransactions.Add(new InventoryTransaction
            {
                ProductId = product.Id,
                TransactionDate = tBase.AddDays(5),
                RefType = InventoryRefType.Sale,
                RefId = sale2.Id,
                RefCode = sale2.Code,
                QtyChange = -5m,
                UnitCost = prodEntity.CurrentAvgCost,
                TotalCostChange = -AccountingMath.RoundMoney(5m * prodEntity.CurrentAvgCost),
                BalanceQtyAfter = 15m,
                AvgCostAfter = prodEntity.CurrentAvgCost,
                CreatedBy = "admin"
            });
            prodEntity.CurrentStock = 15m;
            await db.SaveChangesAsync();
        }

        HttpResponseMessage cancelPn0Blocked = await client.PostAsJsonAsync(
            $"/api/purchase-invoices/{pn0.Id}/cancel",
            new CancelPurchaseInvoiceRequest("Thử hủy khi không cho âm kho"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, cancelPn0Blocked.StatusCode);

        HttpResponseMessage toggleAllowNegResp = await client.PutAsJsonAsync(
            "/api/system-settings/AllowNegativeStock",
            new UpsertSystemSettingRequest("true", "bool", "Cho phép xuất âm kho test"));
        toggleAllowNegResp.EnsureSuccessStatusCode();

        HttpResponseMessage cancelPn0Allowed = await client.PostAsJsonAsync(
            $"/api/purchase-invoices/{pn0.Id}/cancel",
            new CancelPurchaseInvoiceRequest("Cho phép âm kho để hủy PN-0"),
            WebJsonOptions);
        cancelPn0Allowed.EnsureSuccessStatusCode();

        // Khi bật AllowNegativeStock = true: PN-1 (+10) - HD-1 (-6) - THN (-4) - HD-2 (-5) => Tồn = -5!
        ProductSummaryDto? afterNegCancel = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
        Assert.Equal(-5m, afterNegCancel!.CurrentStock);

        // Nhập bù lô mới PN-3 ngày 07/05 (+10 @ 125.000): vì Q_tồn_cũ = -5 <= 0 nên MAC thiết lập chuẩn = 125.000 và tồn = +5!
        await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tBase.AddDays(6), 0m, 0m, 0m, PaymentMethod.Cash, "Lô bù tồn âm",
                [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 125_000m, 0m)]));

        ProductSummaryDto? afterReplenish = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
        Assert.Equal(5m, afterReplenish!.CurrentStock);
        Assert.Equal(125_000m, afterReplenish.CurrentAvgCost);

        // Khôi phục AllowNegativeStock về false để không ảnh hưởng test khác trong Collection
        await client.PutAsJsonAsync(
            "/api/system-settings/AllowNegativeStock",
            new UpsertSystemSettingRequest("false", "bool", null));
    }

    [Fact]
    public async Task BackdatedPurchase_SyncsSalesReturnUnitCostSnapshot_AndSameDateCancelPurchaseMaintainsAccurateMac()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset tBase = new(2026, 5, 10, 9, 0, 0, TimeSpan.FromHours(7));

        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Sync {tag}", PartnerType.Supplier, $"0935{tag}", null, null, null, null, 0m, 0m));

        PartnerDto customer = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"KH Sync {tag}", PartnerType.Customer, $"0945{tag}", null, null, null, null, 0m, 0m));

        ProductSummaryDto product = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            $"SYN-{tag}", null, $"Hàng sync giá vốn {tag}", null, unitId, 180_000m, 1m, null, null, 0m, 0m));

        // 1. T0: Nhập 10 @ 100.000
        await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tBase, 0m, 0m, 0m, PaymentMethod.Cash, null,
                [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 100_000m, 0m)]));

        // 2. T0 + 2d: Bán 6 cái -> ban đầu MAC = 100.000
        SalesInvoiceDetailDto saleInvoice = await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, tBase.AddDays(2), null, null, null, 0m, 0m, PaymentMethod.Cash, null,
                [new SaveSalesInvoiceItemRequest(product.Id, 6m, 180_000m, 0m)]));

        // 3. T0 + 3d: Khách trả 2 cái -> ban đầu nhập lại kho với UnitCostSnapshot = 100.000
        ReturnableSalesInfoDto? returnable = await client.GetFromJsonAsync<ReturnableSalesInfoDto>(
            $"/api/sales-returns/from-sales/{saleInvoice.Id}", WebJsonOptions);
        SalesReturnDetailDto srDoc = await PostJsonAsync<SalesReturnDetailDto>(client, "/api/sales-returns",
            new CreateSalesReturnRequest(
                customer.Id, saleInvoice.Id, tBase.AddDays(3), 0m, PaymentMethod.Cash, "Trả 2 cái",
                [new CreateSalesReturnItemRequest(product.Id, returnable!.Items[0].SalesInvoiceItemId, 2m)]));

        // 4. Nhập lùi ngày tại T0 + 1d: 10 @ 60.000 -> MAC trước bán thành 80.000!
        // Kỳ vọng SalesInvoiceItem, SalesReturn InventoryTransaction và SalesReturnItem.UnitCostSnapshot đều đồng bộ thành 80.000!
        await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tBase.AddDays(1), 0m, 0m, 0m, PaymentMethod.Cash, "Nhập lùi ngày",
                [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 60_000m, 0m)]));

        ProductSummaryDto? afterBackdate = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
        Assert.Equal(16m, afterBackdate!.CurrentStock);
        Assert.Equal(80_000m, afterBackdate.CurrentAvgCost);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
            decimal srSnapshot = await db.SalesReturnItems
                .AsNoTracking()
                .Where(i => i.SalesReturnId == srDoc.Id && i.ProductId == product.Id)
                .Select(i => i.UnitCostSnapshot)
                .FirstAsync();
            Assert.Equal(80_000m, srSnapshot);

            var srTx = await db.InventoryTransactions
                .AsNoTracking()
                .FirstAsync(t => t.RefType == InventoryRefType.SalesReturn && t.RefId == srDoc.Id && t.ProductId == product.Id);
            Assert.Equal(80_000m, srTx.UnitCost);
            Assert.Equal(160_000m, srTx.TotalCostChange);
        }

        // 5. Tạo PN mới cùng mốc thời gian (T0 + 4d) + Hóa đơn bán cùng mốc thời gian (T0 + 4d), rồi HỦY PN đó
        DateTimeOffset tSame = tBase.AddDays(4);
        PurchaseInvoiceDetailDto pnSameCancelled = await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tSame, 0m, 0m, 0m, PaymentMethod.Cash, "Sẽ hủy cùng ngày",
                [new SavePurchaseInvoiceItemRequest(product.Id, 4m, 200_000m, 0m)]));

        await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, tSame, null, null, null, 0m, 0m, PaymentMethod.Cash, "Bán cùng ngày",
                [new SaveSalesInvoiceItemRequest(product.Id, 4m, 180_000m, 0m)]));

        HttpResponseMessage cancelSameResp = await client.PostAsJsonAsync(
            $"/api/purchase-invoices/{pnSameCancelled.Id}/cancel",
            new CancelPurchaseInvoiceRequest("Hủy phiếu nhập trùng ngày bán"),
            WebJsonOptions);
        cancelSameResp.EnsureSuccessStatusCode();

        ProductSummaryDto? afterSameCancel = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
        Assert.Equal(12m, afterSameCancel!.CurrentStock);
        Assert.Equal(80_000m, afterSameCancel.CurrentAvgCost);
    }

    private static async Task<AuthResponse> LoginAsync(HttpClient client, string username, string password)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<AuthResponse>(WebJsonOptions))!;
    }

    private static async Task<T> PostJsonAsync<T>(HttpClient client, string url, object body)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync(url, body, WebJsonOptions);
        string text = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.IsSuccessStatusCode, $"POST {url} failed ({resp.StatusCode}): {text}");
        return JsonSerializer.Deserialize<T>(text, WebJsonOptions)!;
    }
}
