import { describe, expect, it } from 'vitest';
import type { PosOrderTab } from '../../stores/usePosStore';
import { buildQuotationInvoiceFromPosTab } from './posQuotation';

describe('buildQuotationInvoiceFromPosTab', () => {
  it('maps active POS cart items, discounts, and customer info into a pre-payment quotation DTO', () => {
    const tab: PosOrderTab = {
      tabId: 'tab-1',
      title: 'Đơn 1',
      draftInvoiceId: null,
      draftInvoiceCode: null,
      customerId: 'cust-1',
      customerCode: 'KH-0012',
      customerName: 'Công ty Xây Dựng Minh Phát',
      customerPhone: '0909 111 222',
      customerAddress: '100 Lê Lợi, Q.1',
      oldDebt: 500_000,
      invoiceDateIso: '2026-12-06T14:30:00Z',
      recipientName: 'Anh Minh',
      deliveryPhone: '0908 333 444',
      deliveryAddress: 'Công trình Bình Chánh',
      discountMode: 'percent',
      discountValue: 10,
      paidAmount: 0,
      paidAmountTouched: false,
      paymentMethod: 'Cash',
      notes: 'Báo giá giao trong ngày',
      items: [
        {
          lineKey: 'line-1',
          productId: 'prod-1',
          sku: 'TH-100',
          barcode: null,
          name: 'Thép hộp 40x80',
          unitName: 'Cây',
          specification: '6m',
          currentStock: 50,
          quantity: 4,
          unitPrice: 250_000,
          discountMode: 'vnd',
          discountValue: 40_000,
          notes: 'Cắt đôi',
        },
      ],
    };

    const quote = buildQuotationInvoiceFromPosTab(tab, {
      createdBy: 'Nguyễn Thu Ngân',
      nowIso: '2026-12-06T14:30:00Z',
    });

    expect(quote.code).toMatch(/^BG-\d{6}-\d{4}$/);
    expect(quote.customerCode).toBe('KH-0012');
    expect(quote.customerName).toBe('Công ty Xây Dựng Minh Phát');
    expect(quote.customerPhone).toBe('0909 111 222');
    expect(quote.subTotal).toBe(960_000);
    expect(quote.discount).toBe(96_000);
    expect(quote.totalAmount).toBe(864_000);
    expect(quote.paidAmount).toBe(0);
    expect(quote.status).toBe('Draft');
    expect(quote.createdBy).toBe('Nguyễn Thu Ngân');
    expect(quote.items).toHaveLength(1);
    expect(quote.items[0].discountAmount).toBe(40_000);
    expect(quote.items[0].totalLineAmount).toBe(960_000);
    expect(quote.items[0].notes).toBe('Cắt đôi');
  });

  it('reuses draftInvoiceCode when quoting from a saved draft order', () => {
    const tab: PosOrderTab = {
      tabId: 'tab-2',
      title: 'Đơn 2',
      draftInvoiceId: 'draft-99',
      draftInvoiceCode: 'HD-202612-0088',
      customerId: null,
      customerCode: 'KH-0000',
      customerName: 'Khách lẻ',
      customerPhone: null,
      customerAddress: null,
      oldDebt: 0,
      invoiceDateIso: '2026-12-06T14:30:00Z',
      recipientName: '',
      deliveryPhone: '',
      deliveryAddress: '',
      discountMode: 'vnd',
      discountValue: 0,
      paidAmount: 0,
      paidAmountTouched: false,
      paymentMethod: 'Cash',
      notes: '',
      items: [],
    };

    const quote = buildQuotationInvoiceFromPosTab(tab);
    expect(quote.code).toBe('HD-202612-0088');
  });

  it('uses current time instead of stale tab invoiceDateIso when invoiceDateTouched is false', () => {
    const baseTab: PosOrderTab = {
      tabId: 'tab-3',
      title: 'Đơn 3',
      draftInvoiceId: null,
      draftInvoiceCode: null,
      customerId: null,
      customerCode: 'KH-0000',
      customerName: 'Khách lẻ',
      customerPhone: null,
      customerAddress: null,
      oldDebt: 0,
      invoiceDateIso: '2026-12-06T14:30:00Z',
      invoiceDateTouched: false,
      recipientName: '',
      deliveryPhone: '',
      deliveryAddress: '',
      discountMode: 'vnd',
      discountValue: 0,
      paidAmount: 0,
      paidAmountTouched: false,
      paymentMethod: 'Cash',
      notes: '',
      items: [],
    };

    const nextDayQuote = buildQuotationInvoiceFromPosTab(baseTab, {
      nowIso: '2026-12-07T08:15:00Z',
    });
    expect(nextDayQuote.invoiceDate).toBe('2026-12-07T08:15:00Z');

    const touchedQuote = buildQuotationInvoiceFromPosTab(
      { ...baseTab, invoiceDateTouched: true },
      { nowIso: '2026-12-07T08:15:00Z' },
    );
    expect(touchedQuote.invoiceDate).toBe('2026-12-06T14:30:00Z');
  });
});
