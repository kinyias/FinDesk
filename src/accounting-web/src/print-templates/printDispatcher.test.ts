import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { desktopBridge } from '../bridge/desktopBridge';
import { usePrintSettingsStore } from '../stores/usePrintSettingsStore';
import type { CashVoucherDto, SalesInvoiceDetailDto } from '../types/api';
import { printCashVoucherDocument } from './CashVoucherTemplate';
import {
  cleanupActivePrintSession,
  dispatchDualPrint,
  dispatchQuotationPrint,
  dispatchSinglePrint,
} from './printDispatcher';

interface MockElement {
  tagName: string;
  id: string;
  textContent: string;
  innerHTML: string;
  attributes: Record<string, string>;
  children: MockElement[];
  parent: MockElement | null;
  classList: {
    set: Set<string>;
    add: (cls: string) => void;
    remove: (cls: string) => void;
    contains: (cls: string) => boolean;
  };
  setAttribute: (name: string, value: string) => void;
  appendChild: (child: MockElement) => MockElement;
  removeChild: (child: MockElement) => void;
  remove: () => void;
}

function createMockElement(tagName: string): MockElement {
  const classSet = new Set<string>();
  const el: MockElement = {
    tagName,
    id: '',
    textContent: '',
    innerHTML: '',
    attributes: {},
    children: [],
    parent: null,
    classList: {
      set: classSet,
      add: (cls) => classSet.add(cls),
      remove: (cls) => classSet.delete(cls),
      contains: (cls) => classSet.has(cls),
    },
    setAttribute: (name, value) => {
      el.attributes[name] = value;
    },
    appendChild: (child) => {
      child.parent = el;
      el.children.push(child);
      return child;
    },
    removeChild: (child) => {
      const idx = el.children.indexOf(child);
      if (idx >= 0) {
        el.children.splice(idx, 1);
      }
      child.parent = null;
    },
    remove: () => {
      el.parent?.removeChild(el);
    },
  };
  return el;
}

function installMockDom() {
  const listeners = new Map<string, Set<(event: unknown) => void>>();
  const head = createMockElement('HEAD');
  const body = createMockElement('BODY');
  let titleValue = 'FinDesk App';

  const mockDocument = {
    head,
    body,
    get title() {
      return titleValue;
    },
    set title(next: string) {
      titleValue = next;
    },
    createElement: (tag: string) => createMockElement(tag.toUpperCase()),
  };

  const printSpy = vi.fn();

  const mockWindow = {
    setTimeout: globalThis.setTimeout.bind(globalThis),
    clearTimeout: globalThis.clearTimeout.bind(globalThis),
    addEventListener: (type: string, fn: (event: unknown) => void) => {
      if (!listeners.has(type)) {
        listeners.set(type, new Set());
      }
      listeners.get(type)!.add(fn);
    },
    removeEventListener: (type: string, fn: (event: unknown) => void) => {
      listeners.get(type)?.delete(fn);
    },
    dispatchEvent: (type: string) => {
      const set = listeners.get(type);
      if (!set) return;
      for (const fn of Array.from(set)) {
        fn({ type });
      }
    },
    print: printSpy,
    matchMedia: () => ({
      matches: false,
      addEventListener: vi.fn(),
      removeEventListener: vi.fn(),
    }),
  };

  vi.stubGlobal('document', mockDocument);
  vi.stubGlobal('window', mockWindow);

  return {
    head,
    body,
    listeners,
    printSpy,
    getTitle: () => titleValue,
    dispatchAfterPrint: () => mockWindow.dispatchEvent('afterprint'),
  };
}

function makeSampleInvoice(): SalesInvoiceDetailDto {
  return {
    id: 'inv-1',
    code: 'HD-202612-0001',
    customerId: 'cust-1',
    customerCode: 'KH-0001',
    customerName: 'Công ty Minh Long',
    customerPhone: '0909123456',
    invoiceDate: '2026-12-01T08:00:00Z',
    recipientName: 'Anh Long',
    deliveryPhone: '0909123456',
    deliveryAddress: '12 Nguyễn Trãi',
    subTotal: 500_000,
    discount: 0,
    totalAmount: 500_000,
    paidAmount: 500_000,
    oldDebt: 0,
    newDebt: 0,
    status: 'Completed',
    notes: null,
    cancelReason: null,
    cancelledAt: null,
    cancelledBy: null,
    createdAt: '2026-12-01T08:00:00Z',
    createdBy: 'Admin',
    items: [
      {
        id: 'line-1',
        productId: 'p-1',
        productSku: 'SP-01',
        productName: 'Thép hộp 40x80',
        unitName: 'Cây',
        specification: null,
        quantity: 2,
        unitPrice: 250_000,
        discountAmount: 0,
        totalLineAmount: 500_000,
        notes: null,
      },
    ],
    paymentVouchers: [],
  };
}

describe('printDispatcher & usePrintSettingsStore', () => {
  beforeEach(() => {
    usePrintSettingsStore.setState({
      deliveryPrinterName: 'KhoPrinter',
      deliveryPaperSize: 'A5',
      invoicePrinterName: 'CashierPrinter',
      invoicePaperSize: 'A4',
      autoPrintBothOnF9: true,
      silentPrint: true,
    });
  });

  afterEach(() => {
    cleanupActivePrintSession();
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it('hydrates and updates silentPrint locally without touching other printer settings', async () => {
    const saveSpy = vi
      .spyOn(desktopBridge, 'savePrinterConfig')
      .mockResolvedValue({
        ok: true,
        deliveryPrinterName: 'KhoPrinter',
        deliveryPaperSize: 'A5',
        invoicePrinterName: 'CashierPrinter',
        invoicePaperSize: 'A4',
        silentPrint: false,
      });

    usePrintSettingsStore.getState().hydrateFromDesktopConfig({
      isDesktopShell: true,
      deliveryPrinterName: 'KhoPrinter',
      deliveryPaperSize: 'A5',
      invoicePrinterName: 'CashierPrinter',
      invoicePaperSize: 'A4',
      silentPrint: false,
    });

    expect(usePrintSettingsStore.getState().silentPrint).toBe(false);

    await usePrintSettingsStore.getState().setSilentPrint(true);
    expect(usePrintSettingsStore.getState().silentPrint).toBe(true);
    expect(saveSpy).toHaveBeenCalledWith({
      deliveryPrinterName: 'KhoPrinter',
      deliveryPaperSize: 'A5',
      invoicePrinterName: 'CashierPrinter',
      invoicePaperSize: 'A4',
      silentPrint: true,
    });
  });

  it('uses C# sequential silentPrint when silentPrint=true and !forcePreview in DesktopShell', async () => {
    vi.spyOn(desktopBridge, 'isDesktopShell').mockReturnValue(true);
    const silentSpy = vi
      .spyOn(desktopBridge, 'silentPrint')
      .mockImplementation(async (templateType, _html, paperSize) => ({
        success: true,
        templateType,
        printerName: templateType === 'delivery' ? 'KhoPrinter' : 'CashierPrinter',
        paperSize,
        printStatus: 'Succeeded',
        message: `Printed ${templateType}`,
      }));
    const previewSpy = vi.spyOn(desktopBridge, 'showPrintPreview');

    const outcomes = await dispatchDualPrint(makeSampleInvoice(), 'both');

    expect(outcomes).toHaveLength(2);
    expect(outcomes.every((o) => o.mode === 'silent' && o.success)).toBe(true);
    expect(silentSpy).toHaveBeenCalledTimes(2);
    expect(silentSpy.mock.calls[0][0]).toBe('delivery');
    expect(silentSpy.mock.calls[0][2]).toBe('A5');
    expect(silentSpy.mock.calls[1][0]).toBe('invoice');
    expect(silentSpy.mock.calls[1][2]).toBe('A4');
    expect(previewSpy).not.toHaveBeenCalled();
  });

  it('opens Chromium Print Preview per template sequentially when silentPrint=false and cleans up DOM & listeners after afterprint', async () => {
    const dom = installMockDom();
    usePrintSettingsStore.setState({ silentPrint: false });
    vi.spyOn(desktopBridge, 'isDesktopShell').mockReturnValue(true);
    const silentSpy = vi.spyOn(desktopBridge, 'silentPrint');
    const seenSheets: string[] = [];
    const previewSpy = vi
      .spyOn(desktopBridge, 'showPrintPreview')
      .mockImplementation(async () => {
        const root = dom.body.children.find((c) => c.id === 'findesk-print-root');
        expect(root).toBeDefined();
        seenSheets.push(root!.innerHTML);
        expect(dom.body.classList.contains('findesk-printing')).toBe(true);
        const styleEl = dom.head.children.find((c) => c.id === 'findesk-print-style');
        expect(styleEl).toBeDefined();
        expect(styleEl!.textContent).toContain('size: auto;');
        expect(styleEl!.textContent).toContain('margin: 0;');

        setTimeout(() => dom.dispatchAfterPrint(), 10);
        return { ok: true };
      });

    const outcomes = await dispatchDualPrint(makeSampleInvoice(), 'both');

    expect(silentSpy).not.toHaveBeenCalled();
    expect(previewSpy).toHaveBeenCalledTimes(2);
    expect(seenSheets).toHaveLength(2);
    expect(seenSheets[0]).toContain('PHIẾU GIAO HÀNG');
    expect(seenSheets[0]).not.toContain('HÓA ĐƠN BÁN HÀNG');
    expect(seenSheets[1]).toContain('HÓA ĐƠN BÁN HÀNG');
    expect(seenSheets[1]).not.toContain('PHIẾU GIAO HÀNG');
    expect(outcomes).toHaveLength(2);
    expect(outcomes.every((o) => o.mode === 'browser' && o.success)).toBe(true);

    // Verify full cleanup after afterprint
    expect(dom.body.children.find((c) => c.id === 'findesk-print-root')).toBeUndefined();
    expect(dom.head.children.find((c) => c.id === 'findesk-print-style')).toBeUndefined();
    expect(dom.body.classList.contains('findesk-printing')).toBe(false);
    expect(dom.getTitle()).toBe('FinDesk App');
    expect(dom.listeners.get('afterprint')?.size ?? 0).toBe(0);
  });

  it('respects forcePreview=true without mutating silentPrint setting in store', async () => {
    const dom = installMockDom();
    usePrintSettingsStore.setState({ silentPrint: true });
    vi.spyOn(desktopBridge, 'isDesktopShell').mockReturnValue(true);
    const silentSpy = vi.spyOn(desktopBridge, 'silentPrint');
    const previewSpy = vi
      .spyOn(desktopBridge, 'showPrintPreview')
      .mockImplementation(async () => {
        setTimeout(() => dom.dispatchAfterPrint(), 5);
        return { ok: true };
      });

    const outcome = await dispatchSinglePrint(makeSampleInvoice(), 'invoice', {
      forcePreview: true,
    });

    expect(outcome.mode).toBe('browser');
    expect(outcome.success).toBe(true);
    expect(silentSpy).not.toHaveBeenCalled();
    expect(previewSpy).toHaveBeenCalledTimes(1);
    expect(usePrintSettingsStore.getState().silentPrint).toBe(true);
    expect(dom.body.children.find((c) => c.id === 'findesk-print-root')).toBeUndefined();
  });

  it('falls back to window.print in web browser mode and cleans up', async () => {
    const dom = installMockDom();
    vi.spyOn(desktopBridge, 'isDesktopShell').mockReturnValue(false);
    dom.printSpy.mockImplementation(() => {
      const root = dom.body.children.find((c) => c.id === 'findesk-print-root');
      expect(root?.innerHTML).toContain('HÓA ĐƠN BÁN HÀNG');
      dom.dispatchAfterPrint();
    });

    const outcome = await dispatchSinglePrint(makeSampleInvoice(), 'invoice');

    expect(dom.printSpy).toHaveBeenCalledTimes(1);
    expect(outcome.mode).toBe('browser');
    expect(outcome.success).toBe(true);
    expect(dom.body.children.find((c) => c.id === 'findesk-print-root')).toBeUndefined();
  });

  it('routes CashVoucher printing through shared dispatcher and honors forcePreview', async () => {
    const dom = installMockDom();
    usePrintSettingsStore.setState({ silentPrint: true });
    vi.spyOn(desktopBridge, 'isDesktopShell').mockReturnValue(true);
    const silentSpy = vi.spyOn(desktopBridge, 'silentPrint');
    const previewSpy = vi
      .spyOn(desktopBridge, 'showPrintPreview')
      .mockImplementation(async () => {
        setTimeout(() => dom.dispatchAfterPrint(), 5);
        return { ok: true };
      });

    const voucher: CashVoucherDto = {
      id: 'v-1',
      code: 'PT-001',
      voucherType: 'Receipt',
      voucherTypeLabel: 'Phiếu thu',
      category: 'CustomerDebtCollection',
      categoryLabel: 'Thu nợ khách hàng',
      partnerId: null,
      partnerCode: null,
      partnerName: null,
      referenceInvoiceId: null,
      referenceInvoiceCode: null,
      amount: 100_000,
      paymentMethod: 'Cash',
      paymentMethodLabel: 'Tiền mặt',
      voucherDate: '2026-12-01T08:00:00Z',
      description: 'Test',
      status: 'Completed',
      cancelReason: null,
      cancelledAt: null,
      cancelledBy: null,
      createdAt: '2026-12-01T08:00:00Z',
      createdBy: 'Admin',
      allocations: [],
    };

    const res = await printCashVoucherDocument(voucher, undefined, 'A5Landscape', {
      forcePreview: true,
    });

    expect(res.success).toBe(true);
    expect(silentSpy).not.toHaveBeenCalled();
    expect(previewSpy).toHaveBeenCalledTimes(1);
    expect(usePrintSettingsStore.getState().silentPrint).toBe(true);
  });

  it('routes dispatchQuotationPrint through invoice printer and renders BẢNG BÁO GIÁ', async () => {
    vi.spyOn(desktopBridge, 'isDesktopShell').mockReturnValue(true);
    const silentSpy = vi
      .spyOn(desktopBridge, 'silentPrint')
      .mockImplementation(async (templateType, _html, paperSize) => ({
        success: true,
        templateType,
        printerName: 'CashierPrinter',
        paperSize,
        printStatus: 'Succeeded',
        message: 'Printed quotation',
      }));

    const invoice = makeSampleInvoice();
    invoice.code = 'BG-261206-2146';
    const outcome = await dispatchQuotationPrint(invoice);

    expect(outcome.success).toBe(true);
    expect(outcome.mode).toBe('silent');
    expect(silentSpy).toHaveBeenCalledTimes(1);
    expect(silentSpy.mock.calls[0][0]).toBe('invoice');
    expect(silentSpy.mock.calls[0][1]).toContain('BẢNG BÁO GIÁ');
    expect(silentSpy.mock.calls[0][1]).not.toContain('HÓA ĐƠN BÁN HÀNG');
    expect(silentSpy.mock.calls[0][2]).toBe('A4');
  });
});
