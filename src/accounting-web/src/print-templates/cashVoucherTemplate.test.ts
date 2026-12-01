import { describe, expect, it } from 'vitest';
import { renderCashVoucherDocumentHtml } from './CashVoucherTemplate';
import type { PrintCompanyInfo } from './printTypes';
import type { CashVoucherDto } from '../types/api';

const company: PrintCompanyInfo = {
  name: 'Công ty VLXD Minh Phát',
  address: '123 Quốc lộ 1A, Bình Chánh',
  phone: '0909 111 222',
  bankBin: '',
  bankName: '',
  bankAccount: '',
  bankAccountName: '',
  invoiceFooterNote: '',
  deliveryFooterNote: '',
};

describe('CashVoucherTemplate (A5)', () => {
  it('renders Receipt voucher with allocations and Vietnamese money-in-words on A5Landscape', () => {
    const voucher: CashVoucherDto = {
      id: 'v-1',
      code: 'PT-202612-0001',
      voucherType: 'Receipt',
      voucherTypeLabel: 'Phiếu thu',
      category: 'CustomerDebtCollection',
      categoryLabel: 'Thu nợ khách hàng',
      partnerId: 'p-1',
      partnerCode: 'KH-0001',
      partnerName: 'Xây dựng An Khang',
      referenceInvoiceId: null,
      referenceInvoiceCode: 'HD-202612-0001 (+1)',
      amount: 900_000,
      paymentMethod: 'Cash',
      paymentMethodLabel: 'Tiền mặt',
      voucherDate: '2026-12-01T04:00:00Z',
      description: 'Thu nợ theo FIFO 2 hóa đơn',
      status: 'Completed',
      cancelReason: null,
      cancelledAt: null,
      cancelledBy: null,
      createdAt: '2026-12-01T04:00:00Z',
      createdBy: 'ketoan01',
      allocations: [
        {
          id: 'a-1',
          invoiceId: 'inv-1',
          invoiceCode: 'HD-202612-0001',
          invoiceType: 'SalesInvoice',
          allocatedAmount: 500_000,
        },
        {
          id: 'a-2',
          invoiceId: 'inv-2',
          invoiceCode: 'HD-202612-0002',
          invoiceType: 'SalesInvoice',
          allocatedAmount: 400_000,
        },
      ],
    };

    const html = renderCashVoucherDocumentHtml(voucher, company, 'A5Landscape');
    expect(html).toContain('size: A5 landscape');
    expect(html).toContain('PHIẾU THU');
    expect(html).toContain('PT-202612-0001');
    expect(html).toContain('900.000 ₫');
    expect(html).toContain('Chín trăm nghìn đồng');
    expect(html).toContain('HD-202612-0001 (500.000 ₫)');
    expect(html).toContain('HD-202612-0002 (400.000 ₫)');
  });
});
