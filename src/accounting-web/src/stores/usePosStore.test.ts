import { beforeEach, describe, expect, it } from 'vitest';
import {
  computeCartQuantityByProductId,
  computeLineDiscountVnd,
  computeLineTotal,
  computeOrderTotals,
  usePosStore,
} from './usePosStore';
import type { PartnerDto, ProductQuickSearchDto } from '../types/api';

const sampleProduct: ProductQuickSearchDto = {
  id: 'prod-1',
  sku: 'SP-001',
  barcode: '8931234567890',
  name: 'Thép hộp 40x80',
  unitName: 'Cây',
  defaultSalePrice: 250_000,
  currentStock: 10,
  specification: '6m x 1.4ly',
};

const vipCustomer: PartnerDto = {
  id: 'cust-vip',
  code: 'KH-0001',
  name: 'Công ty Xây dựng Minh Phát',
  partnerType: 'Customer',
  partnerTypeLabel: 'Khách hàng',
  phone: '0901234567',
  address: 'Quận 7, TP.HCM',
  taxCode: null,
  email: null,
  notes: null,
  currentReceivable: 1_500_000,
  currentPayable: 0,
  isActive: true,
  createdAt: '2026-01-01T00:00:00Z',
};

describe('usePosStore & POS calculations', () => {
  beforeEach(() => {
    const store = usePosStore.getState();
    store.resetTab(store.activeTabId);
    while (usePosStore.getState().tabs.length > 1) {
      const extra = usePosStore.getState().tabs[1];
      usePosStore.getState().closeTab(extra.tabId);
    }
    usePosStore.setState({ liveStockByProductId: {}, recentRemoteSale: null });
  });

  it('auto-increments quantity on repeated scan/add and calculates percent/VND discounts accurately', () => {
    const store = usePosStore.getState();
    const tabId = store.activeTabId;

    store.addOrIncrementProduct(tabId, sampleProduct, 1);
    store.addOrIncrementProduct(tabId, sampleProduct, 1);

    let tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    expect(tab.items).toHaveLength(1);
    expect(tab.items[0].quantity).toBe(2);

    // 10% discount on 2 * 250,000 = 500,000 -> 50,000 discount, 450,000 total
    store.updateCartItem(tabId, tab.items[0].lineKey, {
      discountMode: 'percent',
      discountValue: 10,
    });

    tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    expect(computeLineDiscountVnd(tab.items[0])).toBe(50_000);
    expect(computeLineTotal(tab.items[0])).toBe(450_000);

    // Select VIP customer with OldDebt = 1,500,000 and pay 200,000 -> NewDebt = 1,500,000 + 250,000 = 1,750,000
    store.setTabCustomer(tabId, vipCustomer);
    store.updateTabFields(tabId, { paidAmount: 200_000, paidAmountTouched: true });

    tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    const totals = computeOrderTotals(tab);
    expect(totals.subTotal).toBe(450_000);
    expect(totals.totalAmount).toBe(450_000);
    expect(totals.invoiceRemaining).toBe(250_000);
    expect(totals.newDebt).toBe(1_750_000);
    expect(totals.changeAmount).toBe(0);
  });

  it('supports parallel multi-tabs and updates live stock across all tabs from SignalR', () => {
    const store = usePosStore.getState();
    const tab1Id = store.activeTabId;
    store.addOrIncrementProduct(tab1Id, sampleProduct, 2);

    const tab2Id = store.addTab();
    store.addOrIncrementProduct(tab2Id, sampleProduct, 1);

    usePosStore.getState().syncStocks([
      {
        productId: sampleProduct.id,
        sku: sampleProduct.sku,
        name: sampleProduct.name,
        currentStock: 0,
      },
    ]);

    const state = usePosStore.getState();
    expect(state.tabs).toHaveLength(2);
    expect(state.liveStockByProductId[sampleProduct.id]).toBe(0);
    expect(state.tabs[0].items[0].currentStock).toBe(0);
    expect(state.tabs[1].items[0].currentStock).toBe(0);
  });

  it('preserves 2-decimal money rounding for fractional quantities and prices matching backend NUMERIC(18,2)', () => {
    const store = usePosStore.getState();
    const tabId = store.activeTabId;
    store.resetTab(tabId);

    store.addOrIncrementProduct(
      tabId,
      { ...sampleProduct, id: 'prod-frac', defaultSalePrice: 10_001 },
      0.5,
    );

    let tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    // 0.5 * 10001 = 5000.5 (not rounded to 5001)
    expect(computeLineTotal(tab.items[0])).toBe(5000.5);

    store.updateCartItem(tabId, tab.items[0].lineKey, {
      quantity: 1.5,
      unitPrice: 33.33,
    });
    tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    // 1.5 * 33.33 = 49.995 -> 50.00
    expect(computeLineTotal(tab.items[0])).toBe(50);

    const totals = computeOrderTotals(tab);
    expect(totals.totalAmount).toBe(50);
    expect(totals.effectivePaid).toBe(50);
  });

  it('restores item.currentStock from draft DTO when liveStockByProductId cache is empty', () => {
    const store = usePosStore.getState();
    store.loadDraftIntoTab({
      id: 'draft-1',
      code: 'HD-DRAFT-001',
      customerId: vipCustomer.id,
      customerCode: vipCustomer.code,
      customerName: vipCustomer.name,
      customerPhone: vipCustomer.phone,
      invoiceDate: '2026-12-01T09:00:00Z',
      recipientName: null,
      deliveryPhone: null,
      deliveryAddress: null,
      subTotal: 500_000,
      discount: 0,
      totalAmount: 500_000,
      paidAmount: 0,
      oldDebt: 1_500_000,
      newDebt: 2_000_000,
      status: 'Draft',
      notes: null,
      cancelReason: null,
      cancelledAt: null,
      cancelledBy: null,
      createdAt: '2026-12-01T09:00:00Z',
      createdBy: 'sales',
      items: [
        {
          id: 'line-1',
          productId: 'prod-draft-stock',
          productSku: 'SP-DRAFT',
          productName: 'Thép ống 60',
          unitName: 'Cây',
          specification: null,
          quantity: 2,
          unitPrice: 250_000,
          discountAmount: 0,
          totalLineAmount: 500_000,
          notes: null,
          currentStock: 18,
        },
      ],
      paymentVouchers: [],
    });

    const active = usePosStore.getState().tabs.find((t) => t.draftInvoiceId === 'draft-1')!;
    expect(active.items[0].currentStock).toBe(18);
  });

  it('replaces delivery info when switching to another customer but preserves manual edits for the same customer', () => {
    const store = usePosStore.getState();
    const tabId = store.activeTabId;

    const secondCustomer: PartnerDto = {
      ...vipCustomer,
      id: 'cust-2',
      code: 'KH-0002',
      name: 'Cửa hàng VLXD Hoàng Long',
      phone: '0988777666',
      address: 'Biên Hòa, Đồng Nai',
      currentReceivable: 250_000,
    };

    const walkIn: PartnerDto = {
      ...vipCustomer,
      id: 'cust-walkin',
      code: 'KH-0000',
      name: 'Khách lẻ',
      phone: null,
      address: null,
      currentReceivable: 0,
    };

    store.setTabCustomer(tabId, vipCustomer);
    let tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    expect(tab.recipientName).toBe(vipCustomer.name);
    expect(tab.deliveryPhone).toBe(vipCustomer.phone);
    expect(tab.deliveryAddress).toBe(vipCustomer.address);

    // Manual edit on the same customer is preserved on refetch/sync
    store.updateTabFields(tabId, { recipientName: 'Anh Minh (giao công trình)' });
    store.setTabCustomer(tabId, { ...vipCustomer, currentReceivable: 2_000_000 });
    tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    expect(tab.oldDebt).toBe(2_000_000);
    expect(tab.recipientName).toBe('Anh Minh (giao công trình)');

    // Switching to another customer replaces previous customer's delivery info
    store.setTabCustomer(tabId, secondCustomer);
    tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    expect(tab.customerId).toBe(secondCustomer.id);
    expect(tab.recipientName).toBe(secondCustomer.name);
    expect(tab.deliveryPhone).toBe(secondCustomer.phone);
    expect(tab.deliveryAddress).toBe(secondCustomer.address);

    // Switching to walk-in customer clears delivery info
    store.setTabCustomer(tabId, walkIn);
    tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    expect(tab.recipientName).toBe('');
    expect(tab.deliveryPhone).toBe('');
    expect(tab.deliveryAddress).toBe('');
  });

  it('aggregates cart quantities by productId and refreshes stale persisted stock via syncStocks', () => {
    const qtyByProduct = computeCartQuantityByProductId([
      { productId: 'p1', quantity: 1.5 },
      { productId: 'p2', quantity: 2 },
      { productId: 'p1', quantity: 2.25 },
    ]);
    expect(qtyByProduct).toEqual({ p1: 3.75, p2: 2 });

    const store = usePosStore.getState();
    const tabId = store.activeTabId;
    store.addOrIncrementProduct(tabId, { ...sampleProduct, currentStock: 0 }, 2);

    let tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    expect(tab.items[0].currentStock).toBe(0);

    // Simulate backend stock sync after missed SignalR update
    store.syncStocks([
      {
        productId: sampleProduct.id,
        sku: sampleProduct.sku,
        name: sampleProduct.name,
        currentStock: 11,
      },
    ]);

    tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    expect(tab.items[0].currentStock).toBe(11);
    expect(usePosStore.getState().liveStockByProductId[sampleProduct.id]).toBe(11);
  });

  it('closeTab removes active tab when multiple exist and replaces the last tab with a fresh order', () => {
    const store = usePosStore.getState();
    const tab1Id = store.activeTabId;
    const tab2Id = store.addTab();
    store.addOrIncrementProduct(tab2Id, sampleProduct, 1);

    // Closing tab2 when 2 tabs exist removes tab2 and activates tab1
    store.closeTab(tab2Id, vipCustomer);
    let state = usePosStore.getState();
    expect(state.tabs).toHaveLength(1);
    expect(state.activeTabId).toBe(tab1Id);

    // Closing the last remaining tab replaces it with a new empty tab with defaultCustomer
    const prevCounter = state.nextTabCounter;
    store.closeTab(tab1Id, vipCustomer);
    state = usePosStore.getState();
    expect(state.tabs).toHaveLength(1);
    expect(state.tabs[0].tabId).not.toBe(tab1Id);
    expect(state.tabs[0].items).toHaveLength(0);
    expect(state.tabs[0].customerId).toBe(vipCustomer.id);
    expect(state.nextTabCounter).toBe(prevCounter + 1);
  });

  it('tracks original draft quantities and debt when loading a posted draft into POS', () => {
    const store = usePosStore.getState();
    store.loadDraftIntoTab(
      {
        id: 'draft-posted-1',
        code: 'HD-POSTED-001',
        customerId: vipCustomer.id,
        customerCode: vipCustomer.code,
        customerName: vipCustomer.name,
        customerPhone: vipCustomer.phone,
        invoiceDate: '2026-12-01T09:00:00Z',
        recipientName: null,
        deliveryPhone: null,
        deliveryAddress: null,
        subTotal: 500_000,
        discount: 0,
        totalAmount: 500_000,
        paidAmount: 0,
        oldDebt: 1_500_000,
        newDebt: 2_000_000,
        status: 'Draft',
        notes: null,
        cancelReason: null,
        cancelledAt: null,
        cancelledBy: null,
        createdAt: '2026-12-01T09:00:00Z',
        createdBy: 'sales',
        items: [
          {
            id: 'line-1',
            productId: sampleProduct.id,
            productSku: sampleProduct.sku,
            productName: sampleProduct.name,
            unitName: sampleProduct.unitName,
            specification: null,
            quantity: 5,
            unitPrice: 100_000,
            discountAmount: 0,
            totalLineAmount: 500_000,
            notes: null,
            currentStock: 0,
          },
        ],
        paymentVouchers: [],
      },
      { ...vipCustomer, currentReceivable: 2_000_000 },
    );

    let tab = usePosStore.getState().tabs.find((t) => t.draftInvoiceId === 'draft-posted-1')!;
    expect(tab.oldDebt).toBe(1_500_000);
    expect(tab.draftOriginalDebtAmount).toBe(500_000);
    expect(tab.draftOriginalQtyByProductId).toEqual({ [sampleProduct.id]: 5 });

    // Refetching the same customer keeps oldDebt excluding this draft's posted amount
    store.setTabCustomer(tab.tabId, { ...vipCustomer, currentReceivable: 2_000_000 });
    tab = usePosStore.getState().tabs.find((t) => t.draftInvoiceId === 'draft-posted-1')!;
    expect(tab.oldDebt).toBe(1_500_000);

    // Switching to another customer uses that customer's full currentReceivable
    const otherCustomer: PartnerDto = { ...vipCustomer, id: 'cust-other', code: 'KH-0099', currentReceivable: 300_000 };
    store.setTabCustomer(tab.tabId, otherCustomer);
    tab = usePosStore.getState().tabs.find((t) => t.draftInvoiceId === 'draft-posted-1')!;
    expect(tab.oldDebt).toBe(300_000);
  });

  it('prefers explicit isLedgerPosted flag over customer balance heuristic', () => {
    const store = usePosStore.getState();

    // Posted draft where customer later paid off the same amount (currentReceivable === oldDebt)
    store.loadDraftIntoTab(
      {
        id: 'draft-explicit-posted',
        code: 'HD-EXPL-001',
        customerId: vipCustomer.id,
        customerCode: vipCustomer.code,
        customerName: vipCustomer.name,
        customerPhone: vipCustomer.phone,
        invoiceDate: '2026-12-01T09:00:00Z',
        recipientName: null,
        deliveryPhone: null,
        deliveryAddress: null,
        subTotal: 500_000,
        discount: 0,
        totalAmount: 500_000,
        paidAmount: 0,
        oldDebt: 1_500_000,
        newDebt: 2_000_000,
        status: 'Draft',
        notes: null,
        cancelReason: null,
        cancelledAt: null,
        cancelledBy: null,
        createdAt: '2026-12-01T09:00:00Z',
        createdBy: 'sales',
        isLedgerPosted: true,
        items: [
          {
            id: 'line-1',
            productId: sampleProduct.id,
            productSku: sampleProduct.sku,
            productName: sampleProduct.name,
            unitName: sampleProduct.unitName,
            specification: null,
            quantity: 3,
            unitPrice: 100_000,
            discountAmount: 0,
            totalLineAmount: 300_000,
            notes: null,
            currentStock: 0,
          },
        ],
        paymentVouchers: [],
      },
      { ...vipCustomer, currentReceivable: 1_500_000 },
    );

    const postedTab = usePosStore.getState().tabs.find((t) => t.draftInvoiceId === 'draft-explicit-posted')!;
    expect(postedTab.draftOriginalDebtAmount).toBe(500_000);
    expect(postedTab.draftOriginalQtyByProductId).toEqual({ [sampleProduct.id]: 3 });

    // Unposted legacy draft where customer receivable changed for another reason
    store.loadDraftIntoTab(
      {
        id: 'draft-explicit-unposted',
        code: 'HD-EXPL-002',
        customerId: vipCustomer.id,
        customerCode: vipCustomer.code,
        customerName: vipCustomer.name,
        customerPhone: vipCustomer.phone,
        invoiceDate: '2026-12-01T09:00:00Z',
        recipientName: null,
        deliveryPhone: null,
        deliveryAddress: null,
        subTotal: 400_000,
        discount: 0,
        totalAmount: 400_000,
        paidAmount: 0,
        oldDebt: 1_500_000,
        newDebt: 1_900_000,
        status: 'Draft',
        notes: null,
        cancelReason: null,
        cancelledAt: null,
        cancelledBy: null,
        createdAt: '2026-12-01T09:00:00Z',
        createdBy: 'sales',
        isLedgerPosted: false,
        items: [
          {
            id: 'line-2',
            productId: sampleProduct.id,
            productSku: sampleProduct.sku,
            productName: sampleProduct.name,
            unitName: sampleProduct.unitName,
            specification: null,
            quantity: 4,
            unitPrice: 100_000,
            discountAmount: 0,
            totalLineAmount: 400_000,
            notes: null,
            currentStock: 10,
          },
        ],
        paymentVouchers: [],
      },
      { ...vipCustomer, currentReceivable: 2_300_000 },
    );

    const unpostedTab = usePosStore.getState().tabs.find((t) => t.draftInvoiceId === 'draft-explicit-unposted')!;
    expect(unpostedTab.draftOriginalDebtAmount).toBe(0);
    expect(unpostedTab.draftOriginalQtyByProductId).toEqual({});
  });

  it('duplicates a cart line right below the source with reset qty/discount/notes and aggregates totals and stock per SKU', () => {
    const store = usePosStore.getState();
    const tabId = store.activeTabId;

    const otherProduct: ProductQuickSearchDto = {
      ...sampleProduct,
      id: 'prod-2',
      sku: 'SP-002',
      name: 'Bột trét ngoại thất',
    };

    store.addOrIncrementProduct(tabId, sampleProduct, 4);
    store.addOrIncrementProduct(tabId, otherProduct, 1);

    let tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    const sourceLine = tab.items[0];
    store.updateCartItem(tabId, sourceLine.lineKey, {
      unitPrice: 1_205_000,
      discountMode: 'vnd',
      discountValue: 5_000,
      notes: '8792 (02/11)',
    });

    const newLineKey = store.duplicateCartItem(tabId, sourceLine.lineKey);
    expect(newLineKey).toBeTruthy();

    tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    expect(tab.items).toHaveLength(3);
    // Inserted right after the source line
    expect(tab.items[0].lineKey).toBe(sourceLine.lineKey);
    expect(tab.items[1].lineKey).toBe(newLineKey);
    expect(tab.items[2].productId).toBe(otherProduct.id);

    const duplicated = tab.items[1];
    expect(duplicated.productId).toBe(sampleProduct.id);
    expect(duplicated.sku).toBe(sampleProduct.sku);
    expect(duplicated.quantity).toBe(1);
    expect(duplicated.unitPrice).toBe(1_205_000);
    expect(duplicated.discountMode).toBe('vnd');
    expect(duplicated.discountValue).toBe(0);
    expect(duplicated.notes).toBe('');

    // Editing duplicated line independently does not affect source line
    store.updateCartItem(tabId, duplicated.lineKey, {
      unitPrice: 1_162_000,
      notes: '',
    });

    tab = usePosStore.getState().tabs.find((t) => t.tabId === tabId)!;
    expect(tab.items[0].notes).toBe('8792 (02/11)');
    expect(tab.items[0].unitPrice).toBe(1_205_000);
    expect(tab.items[1].unitPrice).toBe(1_162_000);
    expect(computeCartQuantityByProductId(tab.items)).toEqual({
      'prod-1': 5,
      'prod-2': 1,
    });
    expect(store.duplicateCartItem(tabId, 'non-existent-line-key')).toBeNull();
  });
});
