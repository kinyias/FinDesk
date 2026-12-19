import { describe, expect, it } from 'vitest';
import {
  buildCompanyInfoFromSettings,
  renderDeliveryNoteDocumentHtml,
  renderSalesInvoiceDocumentHtml,
  renderSalesQuotationDocumentHtml,
} from './printRenderer';
import type { PaperSize, PrintCompanyInfo } from './printTypes';
import { normalizePaperSize } from '../stores/usePrintSettingsStore';
import type { SalesInvoiceDetailDto } from '../types/api';
import { readVietnameseMoney } from '../utils/vietnameseNumberToWords';
import { buildVietQrPayload, computeEmvCrc16, createVietQrSvgData } from '../utils/vietQr';

const sampleCompany: PrintCompanyInfo = {
  name: 'Công ty VLXD Hoàng Long',
  address: '456 Kinh Dương Vương, Bình Tân, TP.HCM',
  phone: '0909 888 777',
  bankBin: '970436',
  bankName: 'Vietcombank',
  bankAccount: '1012345678',
  bankAccountName: 'CONG TY HOANG LONG',
  invoiceFooterNote: 'Cảm ơn Quý khách đã mua hàng!',
  deliveryFooterNote: 'Vui lòng kiểm tra đủ hàng trước khi ký nhận.',
};

function makeSensitiveInvoice(itemCount = 2): SalesInvoiceDetailDto {
  const items = Array.from({ length: itemCount }, (_, i) => ({
    id: `item-${i + 1}`,
    productId: `prod-${i + 1}`,
    productSku: `SKU-DEL-${String(i + 1).padStart(3, '0')}`,
    productName: `Thép hình H${100 + i} chính phẩm`,
    unitName: 'Cây',
    specification: 'Dài 6m x 2.0ly',
    quantity: 3 + i,
    unitPrice: 432_198,
    discountAmount: 19_876,
    totalLineAmount: 844_520,
    unitCostSnapshot: 311_222,
    profit: 412_345,
    notes: `Giao tầng ${i + 1}`,
  }));

  return {
    id: 'inv-sentinel-1',
    code: 'HD-202612-0042',
    customerId: 'cust-1',
    customerCode: 'KH-0099',
    customerName: 'Công ty Cơ Khí An Phú',
    customerPhone: '0911 222 333',
    invoiceDate: '2026-12-01T03:30:00Z',
    recipientName: 'Anh Bảo (Thủ kho)',
    deliveryPhone: '0988 777 666',
    deliveryAddress: 'KCN Tân Bình, TP.HCM',
    subTotal: 1_234_567,
    discount: 54_321,
    totalAmount: 1_180_246,
    paidAmount: 650_111,
    oldDebt: 987_654,
    newDebt: 1_517_789,
    status: 'Completed',
    profit: 412_345,
    notes: 'Giao giờ hành chính',
    cancelReason: null,
    cancelledAt: null,
    cancelledBy: null,
    createdAt: '2026-12-01T03:30:00Z',
    createdBy: 'Trần Thu Ngân',
    items,
    paymentVouchers: [],
  };
}

describe('Dual Print HTML/CSS, Delivery Note isolation, VietQR & Money-to-words', () => {
  it('reads Vietnamese currency amounts accurately across edge cases', () => {
    expect(readVietnameseMoney(0)).toBe('Không đồng');
    expect(readVietnameseMoney(15)).toBe('Mười lăm đồng');
    expect(readVietnameseMoney(21)).toBe('Hai mươi mốt đồng');
    expect(readVietnameseMoney(105)).toBe('Một trăm linh năm đồng');
    expect(readVietnameseMoney(900_000)).toBe('Chín trăm nghìn đồng');
    expect(readVietnameseMoney(1_005_000)).toBe('Một triệu không trăm linh năm nghìn đồng');
    expect(readVietnameseMoney(1_250_000)).toBe('Một triệu hai trăm năm mươi nghìn đồng');
    expect(readVietnameseMoney(1_000_000_000)).toBe('Một tỷ đồng');
    expect(readVietnameseMoney(-50_000)).toBe('Âm năm mươi nghìn đồng');
  });

  it('builds valid EMVCo NAPAS VietQR payload with CRC-16 and synchronous inline SVG vector', () => {
    const payload = buildVietQrPayload({
      bankBin: '970436',
      accountNumber: '1012345678',
      amount: 1_517_789,
      description: 'TT HD-202612-0042',
    });

    expect(payload.startsWith('000201010212')).toBe(true);
    expect(payload).toContain('A000000727');
    expect(payload).toContain('970436');
    expect(payload).toContain('1012345678');
    expect(payload).toContain('5303704');
    expect(payload).toContain('54071517789');
    expect(payload).toContain('5802VN');

    const bodyWithoutCrc = payload.slice(0, -4);
    const actualCrc = payload.slice(-4);
    expect(actualCrc).toBe(computeEmvCrc16(bodyWithoutCrc));

    const svg = createVietQrSvgData({
      bankBin: '970436',
      accountNumber: '1012345678',
      amount: 1_517_789,
      description: 'TT HD-202612-0042',
    });
    expect(svg).not.toBeNull();
    expect(svg!.viewBoxSize).toBeGreaterThan(21);
    expect(svg!.rectsPath.startsWith('M')).toBe(true);
  });

  it.each<PaperSize>(['A4', 'A5', 'A5Landscape', 'K80'])(
    'DeliveryNoteTemplate (%s) strips ALL financial values, discounts, prices, costs and debts',
    (paperSize) => {
      const invoice = makeSensitiveInvoice(3);
      const html = renderDeliveryNoteDocumentHtml(invoice, sampleCompany, paperSize);

      // Delivery details & item metadata MUST appear
      expect(html).toContain('PHIẾU GIAO HÀNG');
      expect(html).toContain('HD-202612-0042');
      expect(html).toContain('Anh Bảo (Thủ kho)');
      expect(html).toContain('0988 777 666');
      expect(html).toContain('KCN Tân Bình, TP.HCM');
      expect(html).not.toContain('SKU-DEL-001');
      expect(html).not.toContain('SKU-DEL-003');
      expect(html).toContain('Dài 6m x 2.0ly');

      // ALL financial numbers & money labels MUST be completely absent from rendered HTML
      const forbiddenTokens = [
        '432.198',
        '432198',
        '19.876',
        '19876',
        '844.520',
        '844520',
        '1.234.567',
        '1234567',
        '54.321',
        '54321',
        '1.180.246',
        '1180246',
        '650.111',
        '650111',
        '987.654',
        '987654',
        '1.517.789',
        '1517789',
        '311.222',
        '311222',
        '412.345',
        '412345',
        'Đơn giá',
        'Thành tiền',
        'Chiết khấu',
        'Tổng tiền hàng',
        'Nợ cũ',
        'Tổng nợ',
        'QUÉT MÃ VIETQR',
      ];

      for (const token of forbiddenTokens) {
        expect(html).not.toContain(token);
      }
    },
  );

  it.each<PaperSize>(['A4', 'A5', 'A5Landscape', 'K80'])(
    'renders long 28-line invoices cleanly on %s with repeating thead, page-break guards, VietQR, and exact @page rules',
    (paperSize) => {
      const longInvoice = makeSensitiveInvoice(28);
      const deliveryHtml = renderDeliveryNoteDocumentHtml(longInvoice, sampleCompany, paperSize);
      const invoiceHtml = renderSalesInvoiceDocumentHtml(longInvoice, sampleCompany, paperSize);

      const expectedPageRule =
        paperSize === 'K80'
          ? 'size: 80mm auto'
          : paperSize === 'A5'
            ? 'size: A5 portrait'
            : paperSize === 'A5Landscape'
              ? 'size: A5 landscape'
              : 'size: A4 portrait';

      for (const docHtml of [deliveryHtml, invoiceHtml]) {
        expect(docHtml).toContain(expectedPageRule);
        expect(docHtml).toContain('thead {');
        expect(docHtml).toContain('display: table-header-group;');
        expect(docHtml).toContain('break-inside: avoid;');
        expect(docHtml).not.toContain('SKU-DEL-001');
        expect(docHtml).not.toContain('SKU-DEL-028');
        expect(docHtml).toContain('Thép hình H100 chính phẩm');
        expect(docHtml).toContain('Thép hình H127 chính phẩm');
      }

      // Invoice HTML contains full financials, Vietnamese words, and VietQR SVG
      expect(invoiceHtml).toContain('HÓA ĐƠN BÁN HÀNG');
      expect(invoiceHtml).toContain('1.180.246 ₫');
      expect(invoiceHtml).toContain('987.654 ₫');
      expect(invoiceHtml).toContain('1.517.789 ₫');
      expect(invoiceHtml).toContain('Một triệu một trăm tám mươi nghìn hai trăm bốn mươi sáu đồng');
      expect(invoiceHtml).toContain('<svg');
      expect(invoiceHtml).toContain('1012345678');
      // Cost/profit snapshot must NOT leak onto customer receipt either!
      expect(invoiceHtml).not.toContain('311.222');
      expect(invoiceHtml).not.toContain('412.345');
    },
  );

  it('normalizes paper size identifiers and resolves SystemSettings company/bank info safely', () => {
    expect(normalizePaperSize('a5_landscape')).toBe('A5Landscape');
    expect(normalizePaperSize('80mm')).toBe('K80');
    expect(normalizePaperSize('a5')).toBe('A5');
    expect(normalizePaperSize('unknown', 'A4')).toBe('A4');

    const info = buildCompanyInfoFromSettings([
      {
        id: '1',
        key: 'Company.Name',
        value: 'Kho Thép Miền Nam',
        dataType: 'string',
        description: null,
        updatedAt: '2026-01-01T00:00:00Z',
        updatedBy: 'admin',
      },
      {
        id: '2',
        key: 'Company.BankBin',
        value: '970422',
        dataType: 'string',
        description: null,
        updatedAt: '2026-01-01T00:00:00Z',
        updatedBy: 'admin',
      },
      {
        id: '3',
        key: 'Company.BankAccount',
        value: '88889999',
        dataType: 'string',
        description: null,
        updatedAt: '2026-01-01T00:00:00Z',
        updatedBy: 'admin',
      },
    ]);

    expect(info.name).toBe('Kho Thép Miền Nam');
    expect(info.bankBin).toBe('970422');
    expect(info.bankAccount).toBe('88889999');
  });

  it('omits VietQR on settled or credit-balance invoices and renders return credit deduction row', () => {
    const settled = makeSensitiveInvoice(1);
    settled.paidAmount = settled.totalAmount;
    settled.oldDebt = 0;
    settled.newDebt = 0;
    const settledHtml = renderSalesInvoiceDocumentHtml(settled, sampleCompany, 'A4');
    expect(settledHtml).not.toContain('QUÉT MÃ VIETQR');
    expect(settledHtml).not.toContain('<svg');

    const creditBalance = makeSensitiveInvoice(1);
    creditBalance.paidAmount = 0;
    creditBalance.oldDebt = -2_000_000;
    creditBalance.newDebt = -819_754;
    const creditHtml = renderSalesInvoiceDocumentHtml(creditBalance, sampleCompany, 'K80');
    expect(creditHtml).not.toContain('QUÉT MÃ VIETQR');
    expect(creditHtml).not.toContain('<svg');

    const withReturn = makeSensitiveInvoice(1);
    withReturn.returnCreditAmount = 200_000;
    const returnHtml = renderSalesInvoiceDocumentHtml(withReturn, sampleCompany, 'A4');
    expect(returnHtml).toContain('Trừ trả hàng:');
    expect(returnHtml).toContain('-200.000 ₫');
  });

  it.each<PaperSize>(['A4', 'A5', 'A5Landscape', 'K80'])(
    'SalesQuotation (%s) renders BẢNG BÁO GIÁ without SKU, with trailing Ghi chú column, and without payment/debt/QR lines',
    (paperSize) => {
      const invoice = makeSensitiveInvoice(2);
      invoice.code = 'BG-261206-1200';
      const quotationHtml = renderSalesQuotationDocumentHtml(invoice, sampleCompany, paperSize);

      expect(quotationHtml).toContain('BẢNG BÁO GIÁ');
      expect(quotationHtml).toContain('BG-261206-1200');
      expect(quotationHtml).not.toContain('SKU-DEL-001');
      expect(quotationHtml).not.toContain('SKU-DEL-002');
      expect(quotationHtml).not.toContain('Mã SKU');
      expect(quotationHtml).toMatch(/<th[^>]*>Ghi chú<\/th><\/tr>/);
      expect(quotationHtml).toMatch(/<td[^>]*>Giao tầng 1<\/td><\/tr>/);
      expect(quotationHtml).toMatch(/<td[^>]*>Giao tầng 2<\/td><\/tr>/);
      expect(quotationHtml).toContain('1.180.246 ₫');
      expect(quotationHtml).toContain('Một triệu một trăm tám mươi nghìn hai trăm bốn mươi sáu đồng');
      expect(quotationHtml).toContain('Người báo giá: Tr');

      expect(quotationHtml).not.toContain('HÓA ĐƠN BÁN HÀNG');
      expect(quotationHtml).not.toContain('Khách đã trả:');
      expect(quotationHtml).not.toContain('Tổng nợ hiện tại:');
      expect(quotationHtml).not.toContain('QUÉT MÃ VIETQR');
      expect(quotationHtml).not.toContain('<svg');
    },
  );
});
