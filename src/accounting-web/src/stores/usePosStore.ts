import { create } from 'zustand';
import { createJSONStorage, persist, type StateStorage } from 'zustand/middleware';
import type {
  PartnerDto,
  PaymentMethod,
  ProductQuickSearchDto,
  ProductStockDto,
  SalesInvoiceCreatedEventDto,
  SalesInvoiceDetailDto,
} from '../types/api';
import { roundMoney } from '../utils/formatters';

const memoryStorage: StateStorage = {
  getItem: () => null,
  setItem: () => undefined,
  removeItem: () => undefined,
};

function getSafeStorage(): StateStorage {
  if (typeof window !== 'undefined' && typeof window.localStorage !== 'undefined') {
    return window.localStorage;
  }
  return memoryStorage;
}

export type DiscountMode = 'vnd' | 'percent';

export interface PosCartItem {
  lineKey: string;
  productId: string;
  sku: string;
  barcode: string | null;
  name: string;
  unitName: string;
  specification: string | null;
  currentStock: number;
  quantity: number;
  unitPrice: number;
  discountMode: DiscountMode;
  discountValue: number;
  notes: string;
}

export interface PosOrderTab {
  tabId: string;
  title: string;
  draftInvoiceId: string | null;
  draftInvoiceCode: string | null;
  draftOriginalQtyByProductId?: Record<string, number>;
  draftOriginalCustomerId?: string | null;
  draftOriginalDebtAmount?: number;
  customerId: string | null;
  customerCode: string;
  customerName: string;
  customerPhone: string | null;
  customerAddress: string | null;
  oldDebt: number;
  invoiceDateIso: string;
  invoiceDateTouched?: boolean;
  recipientName: string;
  deliveryPhone: string;
  deliveryAddress: string;
  discountMode: DiscountMode;
  discountValue: number;
  paidAmount: number;
  paidAmountTouched: boolean;
  paymentMethod: PaymentMethod;
  notes: string;
  items: PosCartItem[];
}

export function computeLineGross(item: Pick<PosCartItem, 'quantity' | 'unitPrice'>): number {
  return roundMoney(item.quantity * item.unitPrice);
}

export function computeLineDiscountVnd(
  item: Pick<PosCartItem, 'quantity' | 'unitPrice' | 'discountMode' | 'discountValue'>,
): number {
  const gross = computeLineGross(item);
  if (gross <= 0 || item.discountValue <= 0) {
    return 0;
  }
  const raw =
    item.discountMode === 'percent'
      ? roundMoney((gross * Math.min(100, item.discountValue)) / 100)
      : roundMoney(item.discountValue);
  return Math.max(0, Math.min(gross, raw));
}

export function computeLineTotal(item: PosCartItem): number {
  return Math.max(0, roundMoney(computeLineGross(item) - computeLineDiscountVnd(item)));
}

export function computeOrderTotals(tab: PosOrderTab) {
  const subTotal = roundMoney(tab.items.reduce((acc, item) => acc + computeLineTotal(item), 0));
  const rawInvoiceDiscount =
    tab.discountValue <= 0
      ? 0
      : tab.discountMode === 'percent'
        ? roundMoney((subTotal * Math.min(100, tab.discountValue)) / 100)
        : roundMoney(tab.discountValue);
  const invoiceDiscount = Math.max(0, Math.min(subTotal, rawInvoiceDiscount));
  const totalAmount = Math.max(0, roundMoney(subTotal - invoiceDiscount));
  const effectivePaid = tab.paidAmountTouched ? roundMoney(tab.paidAmount) : totalAmount;
  const appliedToInvoice = Math.min(totalAmount, Math.max(0, effectivePaid));
  const changeAmount = Math.max(0, roundMoney(effectivePaid - totalAmount));
  const invoiceRemaining = Math.max(0, roundMoney(totalAmount - appliedToInvoice));
  const newDebt = roundMoney(tab.oldDebt + invoiceRemaining);
  const totalQuantity = tab.items.reduce((acc, item) => acc + item.quantity, 0);

  return {
    subTotal,
    invoiceDiscount,
    totalAmount,
    effectivePaid,
    appliedToInvoice,
    changeAmount,
    invoiceRemaining,
    newDebt,
    totalQuantity,
  };
}

export function computeCartQuantityByProductId(
  items: ReadonlyArray<Pick<PosCartItem, 'productId' | 'quantity'>>,
): Record<string, number> {
  const totals: Record<string, number> = {};
  for (const item of items) {
    totals[item.productId] = Number(((totals[item.productId] ?? 0) + item.quantity).toFixed(4));
  }
  return totals;
}

function createTabId(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  return `pos-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`;
}

function createEmptyOrderTab(indexNumber: number): PosOrderTab {
  return {
    tabId: createTabId(),
    title: `Đơn ${indexNumber}`,
    draftInvoiceId: null,
    draftInvoiceCode: null,
    customerId: null,
    customerCode: 'KH-0000',
    customerName: 'Khách lẻ',
    customerPhone: null,
    customerAddress: null,
    oldDebt: 0,
    invoiceDateIso: new Date().toISOString(),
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
}

interface PosStoreState {
  tabs: PosOrderTab[];
  activeTabId: string;
  nextTabCounter: number;
  liveStockByProductId: Record<string, number>;
  recentRemoteSale: SalesInvoiceCreatedEventDto | null;

  addTab: () => string;
  closeTab: (tabId: string, defaultCustomer?: PartnerDto | null) => void;
  setActiveTab: (tabId: string) => void;
  resetTab: (tabId: string, defaultCustomer?: PartnerDto | null) => void;

  setDefaultCustomerIfEmpty: (customer: PartnerDto) => void;
  setTabCustomer: (tabId: string, customer: PartnerDto) => void;
  updateTabFields: (
    tabId: string,
    patch: Partial<
      Pick<
        PosOrderTab,
        | 'invoiceDateIso'
        | 'invoiceDateTouched'
        | 'recipientName'
        | 'deliveryPhone'
        | 'deliveryAddress'
        | 'discountMode'
        | 'discountValue'
        | 'paidAmount'
        | 'paidAmountTouched'
        | 'paymentMethod'
        | 'notes'
      >
    >,
  ) => void;

  addOrIncrementProduct: (tabId: string, product: ProductQuickSearchDto, quantityToAdd?: number) => void;
  duplicateCartItem: (tabId: string, lineKey: string) => string | null;
  updateCartItem: (
    tabId: string,
    lineKey: string,
    patch: Partial<Pick<PosCartItem, 'quantity' | 'unitPrice' | 'discountMode' | 'discountValue' | 'notes'>>,
  ) => void;
  removeCartItem: (tabId: string, lineKey: string) => void;

  loadDraftIntoTab: (detail: SalesInvoiceDetailDto, partner?: PartnerDto | null) => void;
  syncStocks: (stocks: ProductStockDto[]) => void;
  recordRemoteSale: (evt: SalesInvoiceCreatedEventDto | null) => void;
}

const initialTab = createEmptyOrderTab(1);

export const usePosStore = create<PosStoreState>()(
  persist(
    (set, get) => ({
      tabs: [initialTab],
      activeTabId: initialTab.tabId,
      nextTabCounter: 2,
      liveStockByProductId: {},
      recentRemoteSale: null,

      addTab: () => {
        const { tabs, nextTabCounter } = get();
        const created = createEmptyOrderTab(nextTabCounter);
        const firstCustomerTab = tabs.find((t) => t.customerId && t.customerCode === 'KH-0000');
        if (firstCustomerTab) {
          created.customerId = firstCustomerTab.customerId;
          created.customerCode = firstCustomerTab.customerCode;
          created.customerName = firstCustomerTab.customerName;
          created.oldDebt = firstCustomerTab.oldDebt;
        }
        set({
          tabs: [...tabs, created],
          activeTabId: created.tabId,
          nextTabCounter: nextTabCounter + 1,
        });
        return created.tabId;
      },

      closeTab: (tabId, defaultCustomer) => {
        const { tabs, activeTabId, nextTabCounter } = get();
        if (tabs.length <= 1) {
          const fresh = createEmptyOrderTab(nextTabCounter);
          if (defaultCustomer) {
            fresh.customerId = defaultCustomer.id;
            fresh.customerCode = defaultCustomer.code;
            fresh.customerName = defaultCustomer.name;
            fresh.customerPhone = defaultCustomer.phone;
            fresh.customerAddress = defaultCustomer.address;
            fresh.oldDebt = defaultCustomer.currentReceivable;
          }
          set({
            tabs: [fresh],
            activeTabId: fresh.tabId,
            nextTabCounter: nextTabCounter + 1,
          });
          return;
        }
        const idx = tabs.findIndex((t) => t.tabId === tabId);
        const remaining = tabs.filter((t) => t.tabId !== tabId);
        const nextActive =
          activeTabId === tabId
            ? remaining[Math.max(0, idx - 1)]?.tabId ?? remaining[0].tabId
            : activeTabId;
        set({ tabs: remaining, activeTabId: nextActive });
      },

      setActiveTab: (tabId) => set({ activeTabId: tabId }),

      resetTab: (tabId, defaultCustomer) => {
        set((state) => ({
          tabs: state.tabs.map((tab) => {
            if (tab.tabId !== tabId) {
              return tab;
            }
            const fresh = createEmptyOrderTab(1);
            return {
              ...fresh,
              tabId: tab.tabId,
              title: tab.title,
              customerId: defaultCustomer?.id ?? tab.customerId,
              customerCode: defaultCustomer?.code ?? tab.customerCode,
              customerName: defaultCustomer?.name ?? tab.customerName,
              customerPhone: defaultCustomer?.phone ?? null,
              customerAddress: defaultCustomer?.address ?? null,
              oldDebt: defaultCustomer?.currentReceivable ?? 0,
            };
          }),
        }));
      },

      setDefaultCustomerIfEmpty: (customer) => {
        set((state) => ({
          tabs: state.tabs.map((tab) =>
            tab.customerId
              ? tab
              : {
                  ...tab,
                  customerId: customer.id,
                  customerCode: customer.code,
                  customerName: customer.name,
                  customerPhone: customer.phone,
                  customerAddress: customer.address,
                  oldDebt: customer.currentReceivable,
                },
          ),
        }));
      },

      setTabCustomer: (tabId, customer) => {
        set((state) => ({
          tabs: state.tabs.map((tab) => {
            if (tab.tabId !== tabId) {
              return tab;
            }
            const isSameCustomer = tab.customerId === customer.id;
            const draftDebtCredit =
              tab.draftInvoiceId &&
              tab.draftOriginalCustomerId === customer.id &&
              (tab.draftOriginalDebtAmount ?? 0) > 0
                ? (tab.draftOriginalDebtAmount ?? 0)
                : 0;
            const effectiveOldDebt = roundMoney(customer.currentReceivable - draftDebtCredit);
            const defaultRecipient = customer.code === 'KH-0000' ? '' : customer.name;
            const defaultPhone = customer.phone || '';
            const defaultAddress = customer.address || '';

            return {
              ...tab,
              customerId: customer.id,
              customerCode: customer.code,
              customerName: customer.name,
              customerPhone: customer.phone,
              customerAddress: customer.address,
              oldDebt: effectiveOldDebt,
              recipientName: isSameCustomer
                ? tab.recipientName || defaultRecipient
                : defaultRecipient,
              deliveryPhone: isSameCustomer
                ? tab.deliveryPhone || defaultPhone
                : defaultPhone,
              deliveryAddress: isSameCustomer
                ? tab.deliveryAddress || defaultAddress
                : defaultAddress,
            };
          }),
        }));
      },

      updateTabFields: (tabId, patch) => {
        set((state) => ({
          tabs: state.tabs.map((tab) => {
            if (tab.tabId !== tabId) {
              return tab;
            }
            const updated: PosOrderTab = { ...tab, ...patch };
            if (!updated.paidAmountTouched && patch.discountMode === undefined && patch.discountValue === undefined) {
              return updated;
            }
            if (!updated.paidAmountTouched) {
              updated.paidAmount = computeOrderTotals(updated).totalAmount;
            }
            return updated;
          }),
        }));
      },

      addOrIncrementProduct: (tabId, product, quantityToAdd = 1) => {
        set((state) => {
          const syncedStock = state.liveStockByProductId[product.id] ?? product.currentStock;
          return {
            tabs: state.tabs.map((tab) => {
              if (tab.tabId !== tabId) {
                return tab;
              }
              const existingIdx = tab.items.findIndex((line) => line.productId === product.id);
              let nextItems: PosCartItem[];
              if (existingIdx >= 0) {
                nextItems = tab.items.map((line, i) =>
                  i === existingIdx
                    ? {
                        ...line,
                        currentStock: syncedStock,
                        quantity: Number((line.quantity + quantityToAdd).toFixed(4)),
                      }
                    : line,
                );
              } else {
                const newLine: PosCartItem = {
                  lineKey: createTabId(),
                  productId: product.id,
                  sku: product.sku,
                  barcode: product.barcode,
                  name: product.name,
                  unitName: product.unitName,
                  specification: product.specification,
                  currentStock: syncedStock,
                  quantity: quantityToAdd,
                  unitPrice: product.defaultSalePrice,
                  discountMode: 'vnd',
                  discountValue: 0,
                  notes: '',
                };
                nextItems = [...tab.items, newLine];
              }
              const updatedTab: PosOrderTab = { ...tab, items: nextItems };
              if (!updatedTab.paidAmountTouched) {
                updatedTab.paidAmount = computeOrderTotals(updatedTab).totalAmount;
              }
              return updatedTab;
            }),
          };
        });
      },

      duplicateCartItem: (tabId, lineKey) => {
        let createdLineKey: string | null = null;
        set((state) => ({
          tabs: state.tabs.map((tab) => {
            if (tab.tabId !== tabId) {
              return tab;
            }
            const sourceIdx = tab.items.findIndex((line) => line.lineKey === lineKey);
            if (sourceIdx < 0) {
              return tab;
            }
            const source = tab.items[sourceIdx];
            const syncedStock = state.liveStockByProductId[source.productId] ?? source.currentStock;
            createdLineKey = createTabId();
            const newLine: PosCartItem = {
              lineKey: createdLineKey,
              productId: source.productId,
              sku: source.sku,
              barcode: source.barcode,
              name: source.name,
              unitName: source.unitName,
              specification: source.specification,
              currentStock: syncedStock,
              quantity: 1,
              unitPrice: source.unitPrice,
              discountMode: 'vnd',
              discountValue: 0,
              notes: '',
            };
            const nextItems = [
              ...tab.items.slice(0, sourceIdx + 1),
              newLine,
              ...tab.items.slice(sourceIdx + 1),
            ];
            const updatedTab: PosOrderTab = { ...tab, items: nextItems };
            if (!updatedTab.paidAmountTouched) {
              updatedTab.paidAmount = computeOrderTotals(updatedTab).totalAmount;
            }
            return updatedTab;
          }),
        }));
        return createdLineKey;
      },

      updateCartItem: (tabId, lineKey, patch) => {
        set((state) => ({
          tabs: state.tabs.map((tab) => {
            if (tab.tabId !== tabId) {
              return tab;
            }
            const nextItems = tab.items.map((line) =>
              line.lineKey === lineKey ? { ...line, ...patch } : line,
            );
            const updatedTab: PosOrderTab = { ...tab, items: nextItems };
            if (!updatedTab.paidAmountTouched) {
              updatedTab.paidAmount = computeOrderTotals(updatedTab).totalAmount;
            }
            return updatedTab;
          }),
        }));
      },

      removeCartItem: (tabId, lineKey) => {
        set((state) => ({
          tabs: state.tabs.map((tab) => {
            if (tab.tabId !== tabId) {
              return tab;
            }
            const nextItems = tab.items.filter((line) => line.lineKey !== lineKey);
            const updatedTab: PosOrderTab = { ...tab, items: nextItems };
            if (!updatedTab.paidAmountTouched) {
              updatedTab.paidAmount = computeOrderTotals(updatedTab).totalAmount;
            }
            return updatedTab;
          }),
        }));
      },

      loadDraftIntoTab: (detail, partner) => {
        set((state) => {
          const existingTab = state.tabs.find((t) => t.draftInvoiceId === detail.id);
          if (existingTab) {
            return { activeTabId: existingTab.tabId };
          }
          const created = createEmptyOrderTab(state.nextTabCounter);
          created.title = detail.code;
          created.draftInvoiceId = detail.id;
          created.draftInvoiceCode = detail.code;
          created.customerId = detail.customerId;
          created.customerCode = detail.customerCode;
          created.customerName = detail.customerName;
          created.customerPhone = detail.customerPhone;
          created.customerAddress = partner?.address ?? detail.deliveryAddress;
          const draftDebt = roundMoney(Math.max(0, detail.totalAmount - detail.paidAmount));
          const isAlreadyPosted =
            typeof detail.isLedgerPosted === 'boolean'
              ? detail.isLedgerPosted
              : !partner ||
                draftDebt === 0 ||
                Math.abs(partner.currentReceivable - detail.oldDebt) > 0.005;
          created.draftOriginalCustomerId = detail.customerId;
          created.draftOriginalDebtAmount = isAlreadyPosted ? draftDebt : 0;
          created.oldDebt = detail.oldDebt;
          created.invoiceDateIso = detail.invoiceDate;
          created.invoiceDateTouched = true;
          created.recipientName = detail.recipientName ?? '';
          created.deliveryPhone = detail.deliveryPhone ?? detail.customerPhone ?? '';
          created.deliveryAddress = detail.deliveryAddress ?? '';
          created.discountMode = 'vnd';
          created.discountValue = detail.discount;
          created.paidAmount = detail.totalAmount;
          created.paidAmountTouched = false;
          created.notes = detail.notes ?? '';
          created.items = detail.items.map((item) => ({
            lineKey: createTabId(),
            productId: item.productId,
            sku: item.productSku,
            barcode: null,
            name: item.productName,
            unitName: item.unitName,
            specification: item.specification,
            currentStock: state.liveStockByProductId[item.productId] ?? item.currentStock ?? 0,
            quantity: item.quantity,
            unitPrice: item.unitPrice,
            discountMode: 'vnd',
            discountValue: item.discountAmount,
            notes: item.notes ?? '',
          }));
          created.draftOriginalQtyByProductId = isAlreadyPosted
            ? computeCartQuantityByProductId(created.items)
            : {};

          return {
            tabs: [...state.tabs, created],
            activeTabId: created.tabId,
            nextTabCounter: state.nextTabCounter + 1,
          };
        });
      },

      syncStocks: (stocks) => {
        if (!stocks || stocks.length === 0) {
          return;
        }
        set((state) => {
          const stockMap = { ...state.liveStockByProductId };
          const deltaMap = new Map<string, number>();
          for (const entry of stocks) {
            stockMap[entry.productId] = entry.currentStock;
            deltaMap.set(entry.productId, entry.currentStock);
          }

          return {
            liveStockByProductId: stockMap,
            tabs: state.tabs.map((tab) => {
              let changed = false;
              const nextItems = tab.items.map((item) => {
                const updatedStock = deltaMap.get(item.productId);
                if (updatedStock === undefined || updatedStock === item.currentStock) {
                  return item;
                }
                changed = true;
                return { ...item, currentStock: updatedStock };
              });
              return changed ? { ...tab, items: nextItems } : tab;
            }),
          };
        });
      },

      recordRemoteSale: (evt) => set({ recentRemoteSale: evt }),
    }),
    {
      name: 'findesk-pos-tabs-v1',
      storage: createJSONStorage(getSafeStorage),
      partialize: (state) => ({
        tabs: state.tabs,
        activeTabId: state.activeTabId,
        nextTabCounter: state.nextTabCounter,
      }),
    },
  ),
);
