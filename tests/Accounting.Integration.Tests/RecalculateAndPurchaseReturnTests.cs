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

    [Fact]
    public async Task ClampedPurchaseReturn_ZeroStockAndNegativePool_RestoresOriginalBatchCostOnBackdatedPurchaseReplay()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        await client.PutAsJsonAsync(
            "/api/system-settings/AllowNegativeStock",
            new UpsertSystemSettingRequest("false", "bool", null));

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Clamp {tag}", PartnerType.Supplier, $"0936{tag}", null, null, null, null, 0m, 0m));

        PartnerDto customer = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"KH Clamp {tag}", PartnerType.Customer, $"0946{tag}", null, null, null, null, 0m, 0m));

        // === Case A: Trả hàng nhập làm tồn về 0 (InventoryTransaction bị clamp từ -1.000.000 -> -750.000),
        // sau đó nhập lùi ngày phía trước -> Replay phải khôi phục lại giá vốn gốc -1.000.000 của PurchaseReturnItem ===
        DateTimeOffset tA = new(2026, 7, 1, 9, 0, 0, TimeSpan.FromHours(7));
        ProductSummaryDto prodA = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            $"CLPA-{tag}", null, $"Hàng Clamp Zero {tag}", null, unitId, 250_000m, 1m, null, null, 0m, 0m));

        await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tA, 0m, 0m, 0m, PaymentMethod.Cash, null,
                [new SavePurchaseInvoiceItemRequest(prodA.Id, 10m, 100_000m, 0m)]));

        PurchaseInvoiceDetailDto pnA2 = await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tA.AddDays(1), 0m, 0m, 0m, PaymentMethod.Cash, null,
                [new SavePurchaseInvoiceItemRequest(prodA.Id, 10m, 200_000m, 0m)]));

        await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, tA.AddDays(2), null, null, null, 0m, 0m, PaymentMethod.Cash, null,
                [new SaveSalesInvoiceItemRequest(prodA.Id, 15m, 250_000m, 0m)]));

        ReturnablePurchaseInfoDto? retInfoA = await client.GetFromJsonAsync<ReturnablePurchaseInfoDto>(
            $"/api/purchase-returns/from-purchase/{pnA2.Id}", WebJsonOptions);
        PurchaseReturnDetailDto thnA = await PostJsonAsync<PurchaseReturnDetailDto>(client, "/api/purchase-returns",
            new CreatePurchaseReturnRequest(
                supplier.Id, pnA2.Id, tA.AddDays(3), 0m, PaymentMethod.Cash, "Trả hết 5 cái còn lại về tồn 0",
                [new CreatePurchaseReturnItemRequest(prodA.Id, retInfoA!.Items[0].PurchaseInvoiceItemId, 5m)]));

        ProductSummaryDto? prodABeforeBackdate = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{prodA.Id}", WebJsonOptions);
        Assert.Equal(0m, prodABeforeBackdate!.CurrentStock);
        Assert.Equal(0m, prodABeforeBackdate.CurrentAvgCost);

        // Nhập lùi ngày 01/07 + 2h: +10 @ 100.000
        // Replay kỳ vọng:
        //   01/07: +10 @ 100k, +10 @ 100k -> 20 @ 100k
        //   02/07: +10 @ 200k -> 30, pool = 4.000.000, MAC = 133.333,3333
        //   03/07: -15 @ 133.333,3333 = -2.000.000 -> 15, pool = 2.000.000
        //   04/07: THN -5 @ 200.000 = -1.000.000 -> 10, pool = 1.000.000, MAC = 100.000!
        await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tA.AddHours(2), 0m, 0m, 0m, PaymentMethod.Cash, "Nhập lùi ngày khôi phục pool",
                [new SavePurchaseInvoiceItemRequest(prodA.Id, 10m, 100_000m, 0m)]));

        ProductSummaryDto? prodAAfter = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{prodA.Id}", WebJsonOptions);
        Assert.Equal(10m, prodAAfter!.CurrentStock);
        Assert.Equal(100_000m, prodAAfter.CurrentAvgCost);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
            var thnTx = await db.InventoryTransactions.AsNoTracking()
                .FirstAsync(t => t.RefType == InventoryRefType.PurchaseReturn && t.RefId == thnA.Id && t.ProductId == prodA.Id);
            Assert.Equal(200_000m, thnTx.UnitCost);
            Assert.Equal(-1_000_000m, thnTx.TotalCostChange);
            Assert.Equal(100_000m, thnTx.AvgCostAfter);
        }

        // === Case B: Trả hàng nhập làm âm pool khi tồn > 0 (clamp về -25.000), sau đó nhập lùi ngày phía trước -> khôi phục -100.000 ===
        DateTimeOffset tB = new(2026, 7, 10, 9, 0, 0, TimeSpan.FromHours(7));
        ProductSummaryDto prodB = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            $"CLPB-{tag}", null, $"Hàng Clamp NegPool {tag}", null, unitId, 150_000m, 1m, null, null, 0m, 0m));

        await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tB, 0m, 0m, 0m, PaymentMethod.Cash, null,
                [new SavePurchaseInvoiceItemRequest(prodB.Id, 10m, 10_000m, 0m)]));

        PurchaseInvoiceDetailDto pnB2 = await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tB.AddDays(1), 0m, 0m, 0m, PaymentMethod.Cash, null,
                [new SavePurchaseInvoiceItemRequest(prodB.Id, 2m, 100_000m, 0m)]));

        await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, tB.AddDays(2), null, null, null, 0m, 0m, PaymentMethod.Cash, null,
                [new SaveSalesInvoiceItemRequest(prodB.Id, 10m, 150_000m, 0m)]));

        ReturnablePurchaseInfoDto? retInfoB = await client.GetFromJsonAsync<ReturnablePurchaseInfoDto>(
            $"/api/purchase-returns/from-purchase/{pnB2.Id}", WebJsonOptions);
        PurchaseReturnDetailDto thnB = await PostJsonAsync<PurchaseReturnDetailDto>(client, "/api/purchase-returns",
            new CreatePurchaseReturnRequest(
                supplier.Id, pnB2.Id, tB.AddDays(3), 0m, PaymentMethod.Cash, "Trả 1 cái lô 100k khi pool còn 50k",
                [new CreatePurchaseReturnItemRequest(prodB.Id, retInfoB!.Items[0].PurchaseInvoiceItemId, 1m)]));

        // Nhập lùi ngày 10/07 + 2h: +10 @ 100.000
        // Replay kỳ vọng:
        //   10/07: 20 cái, pool = 1.100.000
        //   11/07: +2 @ 100k -> 22 cái, pool = 1.300.000, MAC = 59.090,9091
        //   12/07: -10 @ 59.090,9091 = -590.909,09 -> 12 cái, pool = 709.090,91
        //   13/07: THN -1 @ 100.000 = -100.000 -> 11 cái, pool = 609.090,91, MAC = 55.371,9009
        await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tB.AddHours(2), 0m, 0m, 0m, PaymentMethod.Cash, "Nhập lùi ngày khôi phục negPool",
                [new SavePurchaseInvoiceItemRequest(prodB.Id, 10m, 100_000m, 0m)]));

        ProductSummaryDto? prodBAfter = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{prodB.Id}", WebJsonOptions);
        Assert.Equal(11m, prodBAfter!.CurrentStock);
        Assert.Equal(55_371.9009m, prodBAfter.CurrentAvgCost);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
            var thnTx = await db.InventoryTransactions.AsNoTracking()
                .FirstAsync(t => t.RefType == InventoryRefType.PurchaseReturn && t.RefId == thnB.Id && t.ProductId == prodB.Id);
            Assert.Equal(100_000m, thnTx.UnitCost);
            Assert.Equal(-100_000m, thnTx.TotalCostChange);
            Assert.Equal(55_371.9009m, thnTx.AvgCostAfter);
        }
    }

    [Fact]
    public async Task ClampedCancelPurchase_WithExtraCostAndBackdatedPurchase_PreservesExactInvoiceCostOnReplay()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        await client.PutAsJsonAsync(
            "/api/system-settings/AllowNegativeStock",
            new UpsertSystemSettingRequest("false", "bool", null));

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset tBase = new(2026, 7, 20, 9, 0, 0, TimeSpan.FromHours(7));

        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"NCC CancelClamp {tag}", PartnerType.Supplier, $"0937{tag}", null, null, null, null, 0m, 0m));

        PartnerDto customer = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"KH CancelClamp {tag}", PartnerType.Customer, $"0947{tag}", null, null, null, null, 0m, 0m));

        ProductSummaryDto product = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            $"CLPC-{tag}", null, $"Hàng Cancel Clamp {tag}", null, unitId, 150_000m, 1m, null, null, 0m, 0m));

        // 1. 20/07: Nhập 10 @ 100.000
        await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tBase, 0m, 0m, 0m, PaymentMethod.Cash, null,
                [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 100_000m, 0m)]));

        // 2. 21/07: Nhập 2 @ 180.000 + chi phí 40.000 => NetUnitCost = 200.000, EffectiveTotal = 400.000
        PurchaseInvoiceDetailDto pn2 = await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tBase.AddDays(1), 0m, 40_000m, 0m, PaymentMethod.Cash, null,
                [new SavePurchaseInvoiceItemRequest(product.Id, 2m, 180_000m, 0m)]));

        // 3. 22/07: Bán 10 cái -> tồn còn 2
        await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, tBase.AddDays(2), null, null, null, 0m, 0m, PaymentMethod.Cash, null,
                [new SaveSalesInvoiceItemRequest(product.Id, 10m, 150_000m, 0m)]));

        // 4. Hủy PN-2 (tại 21/07 tồn trước PN-2 = 10 -> sau bán 22/07 tồn về 0)
        HttpResponseMessage cancelPn2Resp = await client.PostAsJsonAsync(
            $"/api/purchase-invoices/{pn2.Id}/cancel",
            new CancelPurchaseInvoiceRequest("Hủy PN-2 có chi phí phân bổ"),
            WebJsonOptions);
        cancelPn2Resp.EnsureSuccessStatusCode();

        ProductSummaryDto? afterCancel = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
        Assert.Equal(0m, afterCancel!.CurrentStock);

        // 5. Nhập lùi ngày 20/07 + 2h: +10 @ 50.000 -> Replay từ 20/07:
        //   20/07: 10 @ 100k + 10 @ 50k -> 20 @ 75.000
        //   21/07: PN-2 (+2 @ 200k) & Cancel PN-2 (-2 @ 200k = -400.000) -> 20 @ 75.000
        //   22/07: Bán 10 -> tồn 10, MAC = 75.000
        await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, tBase.AddHours(2), 0m, 0m, 0m, PaymentMethod.Cash, "Nhập lùi ngày",
                [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 50_000m, 0m)]));

        ProductSummaryDto? afterReplay = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{product.Id}", WebJsonOptions);
        Assert.Equal(10m, afterReplay!.CurrentStock);
        Assert.Equal(75_000m, afterReplay.CurrentAvgCost);

        using IServiceScope scope = factory.Services.CreateScope();
        AccountingDbContext db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
        var cancelTx = await db.InventoryTransactions.AsNoTracking()
            .FirstAsync(t => t.RefType == InventoryRefType.CancelPurchase && t.RefId == pn2.Id && t.ProductId == product.Id);
        Assert.Equal(200_000m, cancelTx.UnitCost);
        Assert.Equal(-400_000m, cancelTx.TotalCostChange);
    }

    [Fact]
    public async Task DuplicateProductLinesInSameDocument_PreserveDeterministicSnapshotOrderOnSubsequentReplay()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        await client.PutAsJsonAsync(
            "/api/system-settings/AllowNegativeStock",
            new UpsertSystemSettingRequest("false", "bool", null));

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"NCC DupLine {tag}", PartnerType.Supplier, $"0938{tag}", null, null, null, null, 0m, 0m));

        PartnerDto customer = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"KH DupLine {tag}", PartnerType.Customer, $"0948{tag}", null, null, null, null, 0m, 0m));

        // Lặp nhiều sản phẩm để loại trừ hoàn toàn yếu tố ngẫu nhiên thứ tự Guid.CreateVersion7() trong cùng 1ms
        for (int iter = 0; iter < 6; iter++)
        {
            DateTimeOffset t0 = new(2026, 8, 1 + iter, 9, 0, 0, TimeSpan.FromHours(7));
            ProductSummaryDto prod = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
                $"DUP-{tag}-{iter}", null, $"Hàng trùng dòng {tag} #{iter}", null, unitId, 300_000m, 1m, null, null, 0m, 0m));

            // 1. Phiếu nhập PN-1 có 2 dòng cùng ProductId (10 @ 100k, sau đó 10 @ 200k) -> cuối phiếu: Tồn = 20, MAC = 150.000
            PurchaseInvoiceDetailDto pn1 = await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
                new SavePurchaseInvoiceRequest(
                    supplier.Id, t0, 0m, 0m, 0m, PaymentMethod.Cash, null,
                    [
                        new SavePurchaseInvoiceItemRequest(prod.Id, 10m, 100_000m, 0m, "Dòng 1"),
                        new SavePurchaseInvoiceItemRequest(prod.Id, 10m, 200_000m, 0m, "Dòng 2")
                    ]));

            // 2. Hóa đơn bán HD-1 (t0 + 1d) có 2 dòng cùng ProductId (bán 4 + bán 6 = 10) -> cuối phiếu: Tồn = 10, MAC = 150.000
            await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
                new SaveSalesInvoiceRequest(
                    customer.Id, t0.AddDays(1), null, null, null, 0m, 0m, PaymentMethod.Cash, null,
                    [
                        new SaveSalesInvoiceItemRequest(prod.Id, 4m, 300_000m, 0m, "Dòng bán 1"),
                        new SaveSalesInvoiceItemRequest(prod.Id, 6m, 280_000m, 0m, "Dòng bán 2")
                    ]));

            // 3. Phiếu trả hàng nhập THN-1 (t0 + 2d) trả 2 dòng của PN-1 (2 @ 100k, 3 @ 200k):
            //    Trước trả: 10 @ 150k (pool = 1.500.000)
            //    Sau trả 5 cái (tổng -800.000): còn 5 cái, pool = 700.000, MAC = 140.000
            ReturnablePurchaseInfoDto? retInfo = await client.GetFromJsonAsync<ReturnablePurchaseInfoDto>(
                $"/api/purchase-returns/from-purchase/{pn1.Id}", WebJsonOptions);
            ReturnablePurchaseItemDto line100k = retInfo!.Items.Single(i => i.NetUnitCost == 100_000m);
            ReturnablePurchaseItemDto line200k = retInfo.Items.Single(i => i.NetUnitCost == 200_000m);
            await PostJsonAsync<PurchaseReturnDetailDto>(client, "/api/purchase-returns",
                new CreatePurchaseReturnRequest(
                    supplier.Id, pn1.Id, t0.AddDays(2), 0m, PaymentMethod.Cash, null,
                    [
                        new CreatePurchaseReturnItemRequest(prod.Id, line100k.PurchaseInvoiceItemId, 2m),
                        new CreatePurchaseReturnItemRequest(prod.Id, line200k.PurchaseInvoiceItemId, 3m)
                    ]));

            // 4. Phiếu nhập sau cùng ở t0 + 4d (+5 @ 200k), sau đó chèn bán lùi ngày ở t0 + 3d (-1)
            //    để ép RecalculateCostEngine đọc opening snapshot ngay sau THN-1 (t0 + 2d) qua GetOpeningInventorySnapshotsBeforeAsync!
            await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
                new SavePurchaseInvoiceRequest(
                    supplier.Id, t0.AddDays(4), 0m, 0m, 0m, PaymentMethod.Cash, null,
                    [new SavePurchaseInvoiceItemRequest(prod.Id, 5m, 200_000m, 0m)]));

            SalesInvoiceDetailDto hdBack = await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
                new SaveSalesInvoiceRequest(
                    customer.Id, t0.AddDays(3), null, null, null, 0m, 0m, PaymentMethod.Cash, "Bán lùi ngày sau THN-1",
                    [new SaveSalesInvoiceItemRequest(prod.Id, 1m, 300_000m, 0m)]));

            // Nếu GetOpeningInventorySnapshotsBeforeAsync lấy nhầm dòng trung gian của THN-1, kết quả tại t0+3d & t0+4d sẽ sai!
            // Kỳ vọng đúng tại t0+3d: opening = (5, 140.000) -> bán 1 @ 140.000 -> còn 4 @ 140.000 (pool = 560.000)
            // Tại t0+4d: nhập 5 @ 200.000 (1.000.000) -> còn 9, pool = 1.560.000, MAC = 173.333,3333
            Assert.Equal(140_000m, hdBack.Items[0].UnitCostSnapshot);

            ProductSummaryDto? finalProd = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{prod.Id}", WebJsonOptions);
            Assert.Equal(9m, finalProd!.CurrentStock);
            Assert.Equal(AccountingMath.RoundUnitPrice(1_560_000m / 9m), finalProd.CurrentAvgCost);

            // Đồng thời kiểm tra khi replay từ trước PN-1 (chèn thêm nhập lùi ngày ở t0 - 1h: +10 @ 100k)
            await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
                new SavePurchaseInvoiceRequest(
                    supplier.Id, t0.AddHours(-1), 0m, 0m, 0m, PaymentMethod.Cash, "Nhập lùi đầu chuỗi",
                    [new SavePurchaseInvoiceItemRequest(prod.Id, 10m, 100_000m, 0m)]));

            // Kiểm tra lại với phép tính tay:
            //   t0-1h: +10 @ 100k -> 10 @ 100k
            //   t0 PN-1 dòng 1: +10 @ 100k -> 20 @ 100k; dòng 2: +10 @ 200k -> 30, pool = 4.000.000, MAC = 133.333,3333
            //   t0+1d HD-1: -4 & -6 = -10 @ 133.333,3333 -> 20, pool = 2.666.666,67
            //   t0+2d THN-1: -2 @ 100k (-200k) và -3 @ 200k (-600k) -> 15, pool = 1.866.666,67, MAC = 124.444,4447
            //   t0+3d HD-BACK: -1 @ 124.444,4447 -> 14, MAC = 124.444,4447
            //   t0+4d PN-2: +5 @ 200k -> 19
            ProductSummaryDto? afterFullReplay = await client.GetFromJsonAsync<ProductSummaryDto>($"/api/products/{prod.Id}", WebJsonOptions);
            Assert.Equal(19m, afterFullReplay!.CurrentStock);
        }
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
