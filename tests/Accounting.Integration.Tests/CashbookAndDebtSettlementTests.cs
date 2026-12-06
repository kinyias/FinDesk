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
using Accounting.Domain.Enums;
using ClosedXML.Excel;
using Xunit;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class CashbookAndDebtSettlementTests(FinDeskWebApplicationFactory factory)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task DebtCollectionAndPayment_FifoAndManualAllocation_CancelReversal_OperatingExpenses_AndExcelExport_Balanced()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset d1 = new(2026, 7, 1, 9, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset d2 = d1.AddDays(1);
        DateTimeOffset d3 = d1.AddDays(2);

        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Công Nợ {tag}", PartnerType.Supplier, $"0981{tag}", null, null, null, null, 0m, 0m));

        PartnerDto customer = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"KH Công Nợ {tag}", PartnerType.Customer, $"0982{tag}", null, null, null, null, 0m, 0m));

        ProductSummaryDto product = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            $"CB-{tag}", null, $"Thép tấm Sổ Quỹ {tag}", null, unitId, 200_000m, 1m, null, null, 0m, 0m));

        // 1. Tạo 2 hóa đơn nhập ghi nợ 100%: PN-1 = 1.000.000 (d1), PN-2 = 800.000 (d2) -> Tổng nợ phải trả = 1.800.000
        PurchaseInvoiceDetailDto pn1 = await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, d1, 0m, 0m, 0m, PaymentMethod.Cash, "PN 1",
                [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 100_000m, 0m)]));

        PurchaseInvoiceDetailDto pn2 = await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, d2, 0m, 0m, 0m, PaymentMethod.Cash, "PN 2",
                [new SavePurchaseInvoiceItemRequest(product.Id, 8m, 100_000m, 0m)]));

        // 2. Tạo 2 hóa đơn bán ghi nợ 100%: HD-1 = 500.000 (d1), HD-2 = 700.000 (d2) -> Tổng nợ phải thu = 1.200.000
        SalesInvoiceDetailDto hd1 = await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, d1, null, null, null, 0m, 0m, PaymentMethod.Cash, "HD 1",
                [new SaveSalesInvoiceItemRequest(product.Id, 2.5m, 200_000m, 0m)]));

        SalesInvoiceDetailDto hd2 = await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, d2, null, null, null, 0m, 0m, PaymentMethod.Cash, "HD 2",
                [new SaveSalesInvoiceItemRequest(product.Id, 3.5m, 200_000m, 0m)]));

        // Kiểm tra danh sách hóa đơn còn nợ của KH
        PartnerOpenDebtResponse? openSalesBefore = await client.GetFromJsonAsync<PartnerOpenDebtResponse>(
            $"/api/cash-vouchers/open-invoices/{customer.Id}?debtType=Receivable", WebJsonOptions);
        Assert.NotNull(openSalesBefore);
        Assert.Equal(1_200_000m, openSalesBefore.CurrentPartnerDebt);
        Assert.Equal(2, openSalesBefore.OpenInvoices.Count);

        // 3. Thu nợ KH theo cơ chế tự phân bổ FIFO (900.000 d2): HD-1 hết 500k, HD-2 trả 400k (còn 300k)
        CashVoucherDto receiptFifo = await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Receipt,
                VoucherCategory.CustomerDebtCollection,
                customer.Id,
                900_000m,
                PaymentMethod.Cash,
                d2.AddHours(2),
                $"Thu nợ FIFO {tag}",
                AutoAllocateFifo: true));

        Assert.Equal(2, receiptFifo.Allocations.Count);
        Assert.Contains(receiptFifo.Allocations, a => a.InvoiceId == hd1.Id && a.AllocatedAmount == 500_000m);
        Assert.Contains(receiptFifo.Allocations, a => a.InvoiceId == hd2.Id && a.AllocatedAmount == 400_000m);

        PartnerDto? custMid = await client.GetFromJsonAsync<PartnerDto>($"/api/partners/{customer.Id}", WebJsonOptions);
        Assert.Equal(300_000m, custMid!.CurrentReceivable);

        PartnerOpenDebtResponse? openSalesMid = await client.GetFromJsonAsync<PartnerOpenDebtResponse>(
            $"/api/cash-vouchers/open-invoices/{customer.Id}?debtType=Receivable", WebJsonOptions);
        Assert.Single(openSalesMid!.OpenInvoices);
        Assert.Equal(hd2.Id, openSalesMid.OpenInvoices[0].InvoiceId);
        Assert.Equal(300_000m, openSalesMid.OpenInvoices[0].RemainingAmount);

        // Kiểm tra lịch sử thanh toán trên HD-2 hiển thị đúng khoản phân bổ 400.000 từ phiếu thu FIFO
        SalesInvoiceDetailDto? hd2Detail = await client.GetFromJsonAsync<SalesInvoiceDetailDto>($"/api/sales-invoices/{hd2.Id}", WebJsonOptions);
        Assert.Single(hd2Detail!.PaymentVouchers);
        Assert.Equal(receiptFifo.Code, hd2Detail.PaymentVouchers[0].Code);
        Assert.Equal(400_000m, hd2Detail.PaymentVouchers[0].Amount);

        // Chặn hủy HD-2 nếu đang gắn phiếu thu chưa hủy
        HttpResponseMessage blockedCancelHd2 = await client.PostAsJsonAsync(
            $"/api/sales-invoices/{hd2.Id}/cancel",
            new CancelSalesInvoiceRequest("Thử hủy khi còn phiếu thu"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blockedCancelHd2.StatusCode);

        // 4. Trả nợ NCC chọn đích danh PN-2 (600.000 Chuyển khoản ở d2)
        CashVoucherDto paySupplier = await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Payment,
                VoucherCategory.SupplierDebtPayment,
                supplier.Id,
                600_000m,
                PaymentMethod.BankTransfer,
                d2.AddHours(3),
                $"Trả riêng PN-2 {tag}",
                AutoAllocateFifo: false,
                InvoiceAllocations: [new CashVoucherInvoiceAllocationInput(pn2.Id, 600_000m)]));

        Assert.Single(paySupplier.Allocations);
        Assert.Equal(pn2.Id, paySupplier.Allocations[0].InvoiceId);

        PartnerDto? supMid = await client.GetFromJsonAsync<PartnerDto>($"/api/partners/{supplier.Id}", WebJsonOptions);
        Assert.Equal(1_200_000m, supMid!.CurrentPayable!.Value);

        PartnerOpenDebtResponse? openPurchases = await client.GetFromJsonAsync<PartnerOpenDebtResponse>(
            $"/api/cash-vouchers/open-invoices/{supplier.Id}?debtType=Payable", WebJsonOptions);
        Assert.Equal(2, openPurchases!.OpenInvoices.Count);
        Assert.Equal(1_000_000m, openPurchases.OpenInvoices.Single(x => x.InvoiceId == pn1.Id).RemainingAmount);
        Assert.Equal(200_000m, openPurchases.OpenInvoices.Single(x => x.InvoiceId == pn2.Id).RemainingAmount);

        // 5. Ghi nhận Chi phí hoạt động (OperatingExpense) ngày d3: 250.000 Tiền mặt
        CashVoucherDto opExpense = await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Payment,
                VoucherCategory.OperatingExpense,
                null,
                250_000m,
                PaymentMethod.Cash,
                d3.AddHours(1),
                $"Tiền điện kho {tag}"));

        Assert.Equal(VoucherCategory.OperatingExpense, opExpense.Category);

        // Kiểm tra cân bằng Sổ quỹ trong kỳ [d3..d3+12h]: OpeningBalance + TotalReceipt - TotalPayment == ClosingBalance
        CashVoucherListResponse? periodList = await client.GetFromJsonAsync<CashVoucherListResponse>(
            $"/api/cash-vouchers?fromDate={Uri.EscapeDataString(d3.ToString("O"))}&toDate={Uri.EscapeDataString(d3.AddHours(12).ToString("O"))}&search={Uri.EscapeDataString(tag)}",
            WebJsonOptions);
        Assert.NotNull(periodList);
        Assert.Equal(250_000m, periodList.TotalPayment);
        Assert.Equal(0m, periodList.TotalReceipt);
        Assert.Equal(
            Accounting.Domain.Common.AccountingMath.RoundMoney(periodList.OpeningBalance + periodList.TotalReceipt - periodList.TotalPayment),
            periodList.ClosingBalance);

        // Kiểm tra Xuất Excel Sổ quỹ
        HttpResponseMessage exportResp = await client.GetAsync(
            $"/api/cash-vouchers/export?search={Uri.EscapeDataString(tag)}");
        exportResp.EnsureSuccessStatusCode();
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            exportResp.Content.Headers.ContentType?.MediaType);
        byte[] xlsxBytes = await exportResp.Content.ReadAsByteArrayAsync();
        Assert.True(xlsxBytes.Length > 2000);
        Assert.Equal((byte)'P', xlsxBytes[0]);
        Assert.Equal((byte)'K', xlsxBytes[1]);

        // 6. Hủy phiếu thu FIFO -> hoàn lại PaidAmount trên HD-1 (0) & HD-2 (0), phục hồi CurrentReceivable = 1.200.000
        CashVoucherDto cancelledReceipt = await PostJsonAsync<CashVoucherDto>(
            client,
            $"/api/cash-vouchers/{receiptFifo.Id}/cancel",
            new CancelCashVoucherRequest("Khách báo chuyển nhầm khoản"));
        Assert.Equal(InvoiceStatus.Cancelled, cancelledReceipt.Status);

        PartnerDto? custAfterCancel = await client.GetFromJsonAsync<PartnerDto>($"/api/partners/{customer.Id}", WebJsonOptions);
        Assert.Equal(1_200_000m, custAfterCancel!.CurrentReceivable);

        PartnerOpenDebtResponse? openSalesRestored = await client.GetFromJsonAsync<PartnerOpenDebtResponse>(
            $"/api/cash-vouchers/open-invoices/{customer.Id}?debtType=Receivable", WebJsonOptions);
        Assert.Equal(2, openSalesRestored!.OpenInvoices.Count);
        Assert.Equal(500_000m, openSalesRestored.OpenInvoices.Single(x => x.InvoiceId == hd1.Id).RemainingAmount);
        Assert.Equal(700_000m, openSalesRestored.OpenInvoices.Single(x => x.InvoiceId == hd2.Id).RemainingAmount);

        HttpResponseMessage dupCancel = await client.PostAsJsonAsync(
            $"/api/cash-vouchers/{receiptFifo.Id}/cancel",
            new CancelCashVoucherRequest("Hủy lại"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, dupCancel.StatusCode);
    }

    [Fact]
    public async Task OpenInvoicesAndFifoAllocation_DeductsUnrefundedSalesAndPurchaseReturns()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset d1 = new(2026, 7, 10, 9, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset d2 = d1.AddDays(1);

        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Trả Hàng {tag}", PartnerType.Supplier, $"0971{tag}", null, null, null, null, 0m, 0m));

        PartnerDto customer = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"KH Trả Hàng {tag}", PartnerType.Customer, $"0972{tag}", null, null, null, null, 0m, 0m));

        ProductSummaryDto product = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            $"RT-{tag}", null, $"Sơn công trình {tag}", null, unitId, 200_000m, 1m, null, null, 0m, 0m));

        // 1. Nhập kho 10 đơn vị (1.000.000 đ, ghi nợ NCC 100%)
        PurchaseInvoiceDetailDto pn1 = await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, d1, 0m, 0m, 0m, PaymentMethod.Cash, "PN trả hàng",
                [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 100_000m, 0m)]));

        // 2. Bán 2 hóa đơn ghi nợ: HD-1 = 1.000.000 (trả trước 400.000 -> còn 600.000), HD-2 = 400.000 -> tổng nợ 1.000.000
        SalesInvoiceDetailDto hd1 = await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, d1.AddHours(1), null, null, null, 0m, 400_000m, PaymentMethod.Cash, "HD 1",
                [new SaveSalesInvoiceItemRequest(product.Id, 5m, 200_000m, 0m)]));

        SalesInvoiceDetailDto hd2 = await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, d2, null, null, null, 0m, 0m, PaymentMethod.Cash, "HD 2",
                [new SaveSalesInvoiceItemRequest(product.Id, 2m, 200_000m, 0m)]));

        // 3. Khách trả 1 sản phẩm từ HD-1 (200.000 đ), không hoàn tiền mặt (trừ công nợ) -> CurrentReceivable = 800.000
        SalesReturnDetailDto salesReturn = await PostJsonAsync<SalesReturnDetailDto>(client, "/api/sales-returns",
            new CreateSalesReturnRequest(
                customer.Id,
                hd1.Id,
                d2.AddHours(1),
                RefundedAmount: 0m,
                PaymentMethod.Cash,
                $"Khách trả 1 đơn vị {tag}",
                [new CreateSalesReturnItemRequest(product.Id, hd1.Items[0].Id, 1m)]));
        Assert.Equal(200_000m, salesReturn.TotalAmount);

        PartnerOpenDebtResponse? openSales = await client.GetFromJsonAsync<PartnerOpenDebtResponse>(
            $"/api/cash-vouchers/open-invoices/{customer.Id}?debtType=Receivable", WebJsonOptions);
        Assert.NotNull(openSales);
        Assert.Equal(800_000m, openSales.CurrentPartnerDebt);
        Assert.Equal(2, openSales.OpenInvoices.Count);

        OpenDebtInvoiceDto openHd1 = openSales.OpenInvoices.Single(x => x.InvoiceId == hd1.Id);
        OpenDebtInvoiceDto openHd2 = openSales.OpenInvoices.Single(x => x.InvoiceId == hd2.Id);
        Assert.Equal(200_000m, openHd1.ReturnCreditAmount);
        Assert.Equal(400_000m, openHd1.RemainingAmount);
        Assert.Equal(0m, openHd2.ReturnCreditAmount);
        Assert.Equal(400_000m, openHd2.RemainingAmount);

        SalesInvoiceDetailDto? hd1Detail = await client.GetFromJsonAsync<SalesInvoiceDetailDto>($"/api/sales-invoices/{hd1.Id}", WebJsonOptions);
        Assert.Equal(200_000m, hd1Detail!.ReturnCreditAmount);

        // Không cho phép phân bổ vượt quá RemainingAmount mới (400.000) trên HD-1
        HttpResponseMessage overAllocResp = await client.PostAsJsonAsync("/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Receipt,
                VoucherCategory.CustomerDebtCollection,
                customer.Id,
                500_000m,
                PaymentMethod.Cash,
                d2.AddHours(2),
                "Thu vượt số còn nợ sau trả hàng",
                AutoAllocateFifo: false,
                InvoiceAllocations: [new CashVoucherInvoiceAllocationInput(hd1.Id, 500_000m)]),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, overAllocResp.StatusCode);

        // Thu nợ FIFO đúng bằng CurrentPartnerDebt (800.000) -> tất toán sạch cả HD-1 (400k) và HD-2 (400k)
        CashVoucherDto settleAllSales = await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Receipt,
                VoucherCategory.CustomerDebtCollection,
                customer.Id,
                800_000m,
                PaymentMethod.Cash,
                d2.AddHours(3),
                $"Thu hết nợ {tag}",
                AutoAllocateFifo: true));

        Assert.Equal(2, settleAllSales.Allocations.Count);
        Assert.Contains(settleAllSales.Allocations, a => a.InvoiceId == hd1.Id && a.AllocatedAmount == 400_000m);
        Assert.Contains(settleAllSales.Allocations, a => a.InvoiceId == hd2.Id && a.AllocatedAmount == 400_000m);

        PartnerOpenDebtResponse? openSalesAfter = await client.GetFromJsonAsync<PartnerOpenDebtResponse>(
            $"/api/cash-vouchers/open-invoices/{customer.Id}?debtType=Receivable", WebJsonOptions);
        Assert.Equal(0m, openSalesAfter!.CurrentPartnerDebt);
        Assert.Empty(openSalesAfter.OpenInvoices);

        // 4. Trả hàng nhập NCC 2 đơn vị từ PN-1 (200.000 đ), không hoàn tiền mặt -> CurrentPayable = 800.000
        PurchaseReturnDetailDto purchaseReturn = await PostJsonAsync<PurchaseReturnDetailDto>(client, "/api/purchase-returns",
            new CreatePurchaseReturnRequest(
                supplier.Id,
                pn1.Id,
                d2.AddHours(4),
                RefundedAmount: 0m,
                PaymentMethod.Cash,
                $"Trả NCC 2 đơn vị {tag}",
                [new CreatePurchaseReturnItemRequest(product.Id, pn1.Items[0].Id, 2m)]));
        Assert.Equal(200_000m, purchaseReturn.TotalAmount);

        PartnerOpenDebtResponse? openPurchases = await client.GetFromJsonAsync<PartnerOpenDebtResponse>(
            $"/api/cash-vouchers/open-invoices/{supplier.Id}?debtType=Payable", WebJsonOptions);
        Assert.NotNull(openPurchases);
        Assert.Equal(800_000m, openPurchases.CurrentPartnerDebt);
        OpenDebtInvoiceDto openPn1 = Assert.Single(openPurchases.OpenInvoices);
        Assert.Equal(200_000m, openPn1.ReturnCreditAmount);
        Assert.Equal(800_000m, openPn1.RemainingAmount);

        // Trả nợ FIFO 800.000 -> tất toán sạch PN-1
        CashVoucherDto settlePurchase = await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Payment,
                VoucherCategory.SupplierDebtPayment,
                supplier.Id,
                800_000m,
                PaymentMethod.Cash,
                d2.AddHours(5),
                $"Trả hết nợ NCC {tag}",
                AutoAllocateFifo: true));

        Assert.Single(settlePurchase.Allocations);
        Assert.Equal(800_000m, settlePurchase.Allocations[0].AllocatedAmount);

        PartnerOpenDebtResponse? openPurchasesAfter = await client.GetFromJsonAsync<PartnerOpenDebtResponse>(
            $"/api/cash-vouchers/open-invoices/{supplier.Id}?debtType=Payable", WebJsonOptions);
        Assert.Equal(0m, openPurchasesAfter!.CurrentPartnerDebt);
        Assert.Empty(openPurchasesAfter.OpenInvoices);
    }

    [Fact]
    public async Task ManualRefundVoucher_IsBlocked_AndCancellingSystemRefundVoucherReversesReturnAndDebt()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset d1 = new(2026, 7, 15, 9, 0, 0, TimeSpan.FromHours(7));

        // 1. Chặn lập thủ công phiếu thu/chi thuộc hạng mục SalesRefund hoặc PurchaseRefund
        HttpResponseMessage manualSalesRefundResp = await client.PostAsJsonAsync("/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Payment,
                VoucherCategory.SalesRefund,
                null,
                50_000m,
                PaymentMethod.Cash,
                d1,
                "Thử lập SalesRefund thủ công"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, manualSalesRefundResp.StatusCode);

        HttpResponseMessage manualPurchaseRefundResp = await client.PostAsJsonAsync("/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Receipt,
                VoucherCategory.PurchaseRefund,
                null,
                50_000m,
                PaymentMethod.Cash,
                d1,
                "Thử lập PurchaseRefund thủ công"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, manualPurchaseRefundResp.StatusCode);

        // 2. Tạo dữ liệu Nhập + Bán + Trả hàng bán hoàn 120k + Trả hàng nhập hoàn 80k
        List<UnitDto>? units = await client.GetFromJsonAsync<List<UnitDto>>("/api/units", WebJsonOptions);
        Guid unitId = units![0].Id;

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Hoàn {tag}", PartnerType.Supplier, $"0981{tag}", null, null, null, null, 0m, 0m));

        PartnerDto customer = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"KH Hoàn {tag}", PartnerType.Customer, $"0982{tag}", null, null, null, null, 0m, 0m));

        ProductSummaryDto product = await PostJsonAsync<ProductSummaryDto>(client, "/api/products", new CreateProductRequest(
            $"RF-{tag}", null, $"Sản phẩm hoàn trả {tag}", null, unitId, 200_000m, 1m, null, null, 0m, 0m));

        PurchaseInvoiceDetailDto pn = await PostJsonAsync<PurchaseInvoiceDetailDto>(client, "/api/purchase-invoices/complete",
            new SavePurchaseInvoiceRequest(
                supplier.Id, d1, 0m, 0m, 0m, PaymentMethod.Cash, "PN test refund",
                [new SavePurchaseInvoiceItemRequest(product.Id, 10m, 100_000m, 0m)])); // Payable = 1.000.000

        SalesInvoiceDetailDto hd = await PostJsonAsync<SalesInvoiceDetailDto>(client, "/api/sales-invoices/complete",
            new SaveSalesInvoiceRequest(
                customer.Id, d1.AddHours(1), null, null, null, 0m, 0m, PaymentMethod.Cash, "HD test refund",
                [new SaveSalesInvoiceItemRequest(product.Id, 5m, 200_000m, 0m)])); // Receivable = 1.000.000

        // Khách trả 1 cái (200k), hoàn tiền 120k -> Nợ KH giảm 200k rồi +120k = 920.000
        SalesReturnDetailDto sr = await PostJsonAsync<SalesReturnDetailDto>(client, "/api/sales-returns",
            new CreateSalesReturnRequest(
                customer.Id, hd.Id, d1.AddHours(2), RefundedAmount: 120_000m, PaymentMethod.Cash, "Trả bán có hoàn tiền",
                [new CreateSalesReturnItemRequest(product.Id, hd.Items[0].Id, 1m)]));

        Guid salesRefundVoucherId = Assert.Single(sr.RefundVouchers).Id;

        // Trả NCC 2 cái (200k), NCC hoàn tiền 80k -> Nợ NCC giảm 200k rồi +80k = 880.000
        PurchaseReturnDetailDto pr = await PostJsonAsync<PurchaseReturnDetailDto>(client, "/api/purchase-returns",
            new CreatePurchaseReturnRequest(
                supplier.Id, pn.Id, d1.AddHours(3), RefundedAmount: 80_000m, PaymentMethod.Cash, "Trả nhập có hoàn tiền",
                [new CreatePurchaseReturnItemRequest(product.Id, pn.Items[0].Id, 2m)]));

        Guid purchaseRefundVoucherId = Assert.Single(pr.RefundVouchers).Id;

        // 3. Hủy cả 2 phiếu thu/chi hoàn tiền -> hoàn tác RefundedAmount về 0 và đưa công nợ về 800.000
        CashVoucherDto cancelledSrVoucher = await PostJsonAsync<CashVoucherDto>(
            client, $"/api/cash-vouchers/{salesRefundVoucherId}/cancel", new CancelCashVoucherRequest("Hủy chi hoàn tiền khách"));
        Assert.Equal(InvoiceStatus.Cancelled, cancelledSrVoucher.Status);

        CashVoucherDto cancelledPrVoucher = await PostJsonAsync<CashVoucherDto>(
            client, $"/api/cash-vouchers/{purchaseRefundVoucherId}/cancel", new CancelCashVoucherRequest("Hủy thu NCC hoàn tiền"));
        Assert.Equal(InvoiceStatus.Cancelled, cancelledPrVoucher.Status);

        SalesReturnDetailDto? srAfter = await client.GetFromJsonAsync<SalesReturnDetailDto>($"/api/sales-returns/{sr.Id}", WebJsonOptions);
        PurchaseReturnDetailDto? prAfter = await client.GetFromJsonAsync<PurchaseReturnDetailDto>($"/api/purchase-returns/{pr.Id}", WebJsonOptions);
        Assert.Equal(0m, srAfter!.RefundedAmount);
        Assert.Equal(0m, prAfter!.RefundedAmount);

        PartnerDto? customerAfter = await client.GetFromJsonAsync<PartnerDto>($"/api/partners/{customer.Id}", WebJsonOptions);
        PartnerDto? supplierAfter = await client.GetFromJsonAsync<PartnerDto>($"/api/partners/{supplier.Id}", WebJsonOptions);
        Assert.Equal(800_000m, customerAfter!.CurrentReceivable);
        Assert.Equal(800_000m, supplierAfter!.CurrentPayable!.Value);
    }

    [Fact]
    public async Task PartnerTypeConstraints_AndConcurrentVoucherCancelSerialization_HoldUnderConcurrency()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset d1 = new(2026, 7, 20, 9, 0, 0, TimeSpan.FromHours(7));

        PartnerDto supplier = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"NCC Type {tag}", PartnerType.Supplier, $"0983{tag}", null, null, null, null, 0m, 500_000m));

        PartnerDto customer = await PostJsonAsync<PartnerDto>(client, "/api/partners", new CreatePartnerRequest(
            null, $"KH Type {tag}", PartnerType.Customer, $"0984{tag}", null, null, null, null, 300_000m, 0m));

        // 1. Chặn lập phiếu Thu nợ KH cho đối tác chỉ là NCC và phiếu Trả nợ NCC cho đối tác chỉ là KH
        HttpResponseMessage recOnSup = await client.PostAsJsonAsync("/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Receipt,
                VoucherCategory.CustomerDebtCollection,
                supplier.Id,
                100_000m,
                PaymentMethod.Cash,
                d1,
                "Thu nợ sai NCC"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, recOnSup.StatusCode);
        Assert.Contains("PARTNER_TYPE_MISMATCH", await recOnSup.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        HttpResponseMessage payOnCust = await client.PostAsJsonAsync("/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Payment,
                VoucherCategory.SupplierDebtPayment,
                customer.Id,
                100_000m,
                PaymentMethod.Cash,
                d1,
                "Trả nợ sai KH"),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, payOnCust.StatusCode);
        Assert.Contains("PARTNER_TYPE_MISMATCH", await payOnCust.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // 2. Chặn chuyển Customer còn nợ sang Supplier và ngược lại
        HttpResponseMessage switchCust = await client.PutAsJsonAsync($"/api/partners/{customer.Id}",
            new UpdatePartnerRequest(customer.Code, customer.Name, PartnerType.Supplier, customer.Phone, null, null, null, null, true),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, switchCust.StatusCode);
        Assert.Contains("PARTNER_TYPE_HAS_ACTIVE_DEBT", await switchCust.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        HttpResponseMessage switchSup = await client.PutAsJsonAsync($"/api/partners/{supplier.Id}",
            new UpdatePartnerRequest(supplier.Code, supplier.Name, PartnerType.Customer, supplier.Phone, null, null, null, null, true),
            WebJsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, switchSup.StatusCode);
        Assert.Contains("PARTNER_TYPE_HAS_ACTIVE_DEBT", await switchSup.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // 3. Hủy đồng thời cùng 1 phiếu thu công nợ -> chỉ 1 request thành công (200), request còn lại bị chặn (422), công nợ hoàn tác đúng 1 lần
        CashVoucherDto voucher = await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Receipt,
                VoucherCategory.CustomerDebtCollection,
                customer.Id,
                200_000m,
                PaymentMethod.Cash,
                d1,
                "Thu nợ chuẩn bị hủy đồng thời"));

        Task<HttpResponseMessage> cancel1 = client.PostAsJsonAsync(
            $"/api/cash-vouchers/{voucher.Id}/cancel",
            new CancelCashVoucherRequest("Hủy đồng thời 1"),
            WebJsonOptions);
        Task<HttpResponseMessage> cancel2 = client.PostAsJsonAsync(
            $"/api/cash-vouchers/{voucher.Id}/cancel",
            new CancelCashVoucherRequest("Hủy đồng thời 2"),
            WebJsonOptions);

        HttpResponseMessage[] responses = await Task.WhenAll(cancel1, cancel2);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.UnprocessableEntity);

        PartnerDto? customerAfterConcurrentCancel = await client.GetFromJsonAsync<PartnerDto>($"/api/partners/{customer.Id}", WebJsonOptions);
        Assert.Equal(300_000m, customerAfterConcurrentCancel!.CurrentReceivable);
    }

    [Fact]
    public async Task FilteredCashbook_AppliesNarrowFiltersToOpeningBalance_AndExcelZerosCancelledAmounts()
    {
        using HttpClient client = factory.CreateClient();
        AuthResponse adminAuth = await LoginAsync(client, "admin", "Admin@123");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        string tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        DateTimeOffset d1 = new(2026, 7, 25, 9, 0, 0, TimeSpan.FromHours(7));
        DateTimeOffset d2 = d1.AddDays(1);

        // Trước kỳ d2: thu khác +1.000.000 (OtherIncome) và chi vận hành -300.000 (OperatingExpense)
        await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Receipt, VoucherCategory.OtherIncome, null, 1_000_000m, PaymentMethod.Cash, d1, $"Thu khác {tag}"));

        await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Payment, VoucherCategory.OperatingExpense, null, 300_000m, PaymentMethod.Cash, d1.AddHours(1), $"Chi VH trước kỳ {tag}"));

        // Trong kỳ d2: 1 chi vận hành hoàn thành (-100k) và 1 chi vận hành đã hủy (200k)
        await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Payment, VoucherCategory.OperatingExpense, null, 100_000m, PaymentMethod.Cash, d2, $"Chi VH trong kỳ {tag}"));

        CashVoucherDto cancelledOpEx = await PostJsonAsync<CashVoucherDto>(client, "/api/cash-vouchers",
            new CreateCashVoucherRequest(
                VoucherType.Payment, VoucherCategory.OperatingExpense, null, 200_000m, PaymentMethod.Cash, d2.AddHours(1), $"Chi VH sẽ hủy {tag}"));

        await PostJsonAsync<CashVoucherDto>(client, $"/api/cash-vouchers/{cancelledOpEx.Id}/cancel",
            new CancelCashVoucherRequest("Nhập nhầm chứng từ"));

        // Lọc từ d2 với category=OperatingExpense & search=tag -> OpeningBalance phải chỉ tính -300.000 (không dính +1.000.000 OtherIncome)!
        CashVoucherListResponse? filtered = await client.GetFromJsonAsync<CashVoucherListResponse>(
            $"/api/cash-vouchers?fromDate={Uri.EscapeDataString(d2.AddMinutes(-1).ToString("O"))}&toDate={Uri.EscapeDataString(d2.AddHours(5).ToString("O"))}&category=OperatingExpense&search={Uri.EscapeDataString(tag)}",
            WebJsonOptions);
        Assert.NotNull(filtered);
        Assert.Equal(-300_000m, filtered.OpeningBalance);
        Assert.Equal(0m, filtered.TotalReceipt);
        Assert.Equal(100_000m, filtered.TotalPayment);
        Assert.Equal(-400_000m, filtered.ClosingBalance);

        // Xuất Excel bao gồm cả phiếu Đã hủy -> cột Thu (+)/Chi (-) cho phiếu đã hủy phải ghi 0 để tổng cột khớp KPI (100.000)
        byte[] xlsxBytes = await client.GetByteArrayAsync(
            $"/api/cash-vouchers/export?fromDate={Uri.EscapeDataString(d2.AddMinutes(-1).ToString("O"))}&toDate={Uri.EscapeDataString(d2.AddHours(5).ToString("O"))}&category=OperatingExpense&search={Uri.EscapeDataString(tag)}");
        using XLWorkbook wb = new(new MemoryStream(xlsxBytes));
        IXLWorksheet ws = wb.Worksheet("SoQuy");
        List<int> dataRows = Enumerable.Range(8, 2).Where(r => !string.IsNullOrWhiteSpace(ws.Cell(r, 1).GetString())).ToList();
        Assert.Equal(2, dataRows.Count);
        decimal excelPaymentSum = dataRows.Sum(r => ws.Cell(r, 8).GetValue<decimal>());
        Assert.Equal(100_000m, excelPaymentSum);
        int cancelledRow = dataRows.Single(r => ws.Cell(r, 1).GetString() == cancelledOpEx.Code);
        Assert.Equal(0m, ws.Cell(cancelledRow, 8).GetValue<decimal>());
        Assert.Contains("Đã hủy", ws.Cell(cancelledRow, 10).GetString(), StringComparison.Ordinal);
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
