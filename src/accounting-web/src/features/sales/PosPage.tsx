import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  Button,
  DatePicker,
  Dropdown,
  Empty,
  Form,
  Input,
  InputNumber,
  Modal,
  Radio,
  Segmented,
  Select,
  Space,
  Tag,
  Tooltip,
  message,
} from 'antd';
import type { InputRef, SelectProps } from 'antd';
import {
  BarcodeOutlined,
  CheckCircleOutlined,
  CloseOutlined,
  CopyOutlined,
  DeleteOutlined,
  DownOutlined,
  EnvironmentOutlined,
  EyeOutlined,
  FileTextOutlined,
  PlusOutlined,
  PrinterOutlined,
  SaveOutlined,
  SearchOutlined,
  UserAddOutlined,
  WarningOutlined,
} from '@ant-design/icons';
import dayjs from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { CurrencyInput } from '../../components/CurrencyInput';
import { DualPrintPreviewModal } from '../../print-templates/DualPrintPreviewModal';
import {
  dispatchDualPrint,
  dispatchQuotationPrint,
  dispatchSinglePrint,
} from '../../print-templates/printDispatcher';
import { useAuthStore } from '../../stores/useAuthStore';
import { usePrintSettingsStore } from '../../stores/usePrintSettingsStore';
import { buildQuotationInvoiceFromPosTab } from './posQuotation';
import {
  computeCartQuantityByProductId,
  computeLineDiscountVnd,
  computeLineTotal,
  computeOrderTotals,
  usePosStore,
  type DiscountMode,
  type PosCartItem,
} from '../../stores/usePosStore';
import type {
  PartnerDto,
  PaymentMethod,
  ProductQuickSearchDto,
  SalesInvoiceDetailDto,
  SaveSalesInvoiceRequest,
} from '../../types/api';
import { formatQty, formatUnitPrice, formatVnd, roundMoney } from '../../utils/formatters';

interface QuickCustomerFormValues {
  name: string;
  phone?: string;
  address?: string;
}

export function PosPage() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();

  const searchInputRef = useRef<InputRef>(null);
  const customerSelectRef = useRef<any>(null);

  const tabs = usePosStore((s) => s.tabs);
  const activeTabId = usePosStore((s) => s.activeTabId);
  const liveStockByProductId = usePosStore((s) => s.liveStockByProductId);
  const recentRemoteSale = usePosStore((s) => s.recentRemoteSale);
  const addTab = usePosStore((s) => s.addTab);
  const closeTab = usePosStore((s) => s.closeTab);
  const setActiveTab = usePosStore((s) => s.setActiveTab);
  const resetTab = usePosStore((s) => s.resetTab);
  const setDefaultCustomerIfEmpty = usePosStore((s) => s.setDefaultCustomerIfEmpty);
  const setTabCustomer = usePosStore((s) => s.setTabCustomer);
  const updateTabFields = usePosStore((s) => s.updateTabFields);
  const addOrIncrementProduct = usePosStore((s) => s.addOrIncrementProduct);
  const duplicateCartItem = usePosStore((s) => s.duplicateCartItem);
  const updateCartItem = usePosStore((s) => s.updateCartItem);
  const removeCartItem = usePosStore((s) => s.removeCartItem);
  const syncStocks = usePosStore((s) => s.syncStocks);
  const recordRemoteSale = usePosStore((s) => s.recordRemoteSale);

  const activeTab = useMemo(
    () => tabs.find((t) => t.tabId === activeTabId) ?? tabs[0],
    [tabs, activeTabId],
  );

  const [searchText, setSearchText] = useState('');
  const [dropdownOpen, setDropdownOpen] = useState(false);
  const [highlightedIndex, setHighlightedIndex] = useState(0);
  const [showDeliverySection, setShowDeliverySection] = useState(false);
  const [selectedLineKey, setSelectedLineKey] = useState<string | null>(null);
  const [quickCustomerOpen, setQuickCustomerOpen] = useState(false);
  const [quickCustomerForm] = Form.useForm<QuickCustomerFormValues>();
  const [lastCompletedInvoice, setLastCompletedInvoice] = useState<SalesInvoiceDetailDto | null>(null);
  const [liveClockIso, setLiveClockIso] = useState(() => new Date().toISOString());

  useEffect(() => {
    const syncClock = () => setLiveClockIso(new Date().toISOString());
    const onVisibilityChange = () => {
      if (document.visibilityState === 'visible') {
        syncClock();
      }
    };
    const timer = window.setInterval(syncClock, 30_000);
    window.addEventListener('focus', syncClock);
    document.addEventListener('visibilitychange', onVisibilityChange);
    return () => {
      window.clearInterval(timer);
      window.removeEventListener('focus', syncClock);
      document.removeEventListener('visibilitychange', onVisibilityChange);
    };
  }, []);
  const [previewInvoice, setPreviewInvoice] = useState<{
    invoice: SalesInvoiceDetailDto;
    mode: 'delivery' | 'invoice';
    documentKind?: 'invoice' | 'quotation';
  } | null>(null);
  const requestedPrintModeRef = useRef<'both' | 'delivery' | 'invoice' | 'none'>('both');
  const autoPrintBothOnF9 = usePrintSettingsStore((s) => s.autoPrintBothOnF9);
  const currentUser = useAuthStore((s) => s.user);

  const customersQuery = useQuery({
    queryKey: ['partners', 'customers-pos'],
    queryFn: () => apiEndpoints.getPartners({ partnerType: 'Customer', isActive: true }),
    staleTime: 30_000,
  });

  const settingsQuery = useQuery({
    queryKey: ['system-settings'],
    queryFn: apiEndpoints.getSystemSettings,
    staleTime: 60_000,
  });

  const allowNegativeStock = useMemo(() => {
    const raw = settingsQuery.data?.find((s) => s.key === 'AllowNegativeStock')?.value;
    return String(raw ?? '').toLowerCase() === 'true';
  }, [settingsQuery.data]);

  const walkInCustomer = useMemo(
    () =>
      (customersQuery.data ?? []).find((c) => c.code === 'KH-0000') ??
      (customersQuery.data ?? [])[0] ??
      null,
    [customersQuery.data],
  );

  useEffect(() => {
    if (walkInCustomer) {
      setDefaultCustomerIfEmpty(walkInCustomer);
    }
  }, [walkInCustomer, setDefaultCustomerIfEmpty]);

  // Keep selected customer OldDebt synchronized after customer refetch
  useEffect(() => {
    if (!activeTab?.customerId || !customersQuery.data) {
      return;
    }
    const latest = customersQuery.data.find((c) => c.id === activeTab.customerId);
    if (!latest) {
      return;
    }
    const draftDebtCredit =
      activeTab.draftInvoiceId &&
      activeTab.draftOriginalCustomerId === latest.id &&
      (activeTab.draftOriginalDebtAmount ?? 0) > 0
        ? (activeTab.draftOriginalDebtAmount ?? 0)
        : 0;
    const expectedOldDebt = roundMoney(latest.currentReceivable - draftDebtCredit);
    if (expectedOldDebt !== activeTab.oldDebt) {
      setTabCustomer(activeTab.tabId, latest);
    }
  }, [
    customersQuery.data,
    activeTab?.tabId,
    activeTab?.customerId,
    activeTab?.oldDebt,
    activeTab?.draftInvoiceId,
    activeTab?.draftOriginalCustomerId,
    activeTab?.draftOriginalDebtAmount,
    setTabCustomer,
  ]);

  const searchQuery = useQuery({
    queryKey: ['products-quick-search', searchText.trim()],
    queryFn: () => apiEndpoints.quickSearchProducts(searchText.trim(), 15),
    staleTime: 10_000,
  });

  useEffect(() => {
    if (searchQuery.data && searchQuery.data.length > 0) {
      syncStocks(
        searchQuery.data.map((p) => ({
          productId: p.id,
          sku: p.sku,
          name: p.name,
          currentStock: p.currentStock,
        })),
      );
    }
  }, [searchQuery.data, syncStocks]);

  const cartProductIds = useMemo(() => {
    const ids = new Set<string>();
    for (const tab of tabs) {
      for (const item of tab.items) {
        ids.add(item.productId);
      }
    }
    return Array.from(ids).sort();
  }, [tabs]);

  const cartStocksQuery = useQuery({
    queryKey: ['pos-cart-stocks', cartProductIds],
    queryFn: () => apiEndpoints.getProductStocks(cartProductIds),
    enabled: cartProductIds.length > 0,
    staleTime: 0,
    refetchOnMount: 'always',
    refetchOnWindowFocus: true,
    refetchOnReconnect: true,
  });

  useEffect(() => {
    if (cartStocksQuery.data && cartStocksQuery.data.length > 0) {
      syncStocks(cartStocksQuery.data);
    }
  }, [cartStocksQuery.data, syncStocks]);

  const searchResults = searchQuery.data ?? [];

  const getEffectiveStock = useCallback(
    (productId: string, fallbackStock: number) => {
      const baseStock = liveStockByProductId[productId] ?? fallbackStock;
      const reservedByDraft = activeTab.draftInvoiceId
        ? (activeTab.draftOriginalQtyByProductId?.[productId] ?? 0)
        : 0;
      return Number((baseStock + reservedByDraft).toFixed(4));
    },
    [liveStockByProductId, activeTab.draftInvoiceId, activeTab.draftOriginalQtyByProductId],
  );

  const totals = useMemo(() => computeOrderTotals(activeTab), [activeTab]);

  const cartQtyByProductId = useMemo(
    () => computeCartQuantityByProductId(activeTab.items),
    [activeTab.items],
  );

  const stockWarnings = useMemo(() => {
    const seenProductIds = new Set<string>();
    return activeTab.items
      .filter((line) => {
        if (seenProductIds.has(line.productId)) {
          return false;
        }
        seenProductIds.add(line.productId);
        return true;
      })
      .map((line) => {
        const liveStock = getEffectiveStock(line.productId, line.currentStock);
        const totalCartQty = cartQtyByProductId[line.productId] ?? line.quantity;
        const isInsufficient = totalCartQty > liveStock;
        const isOutOfStock = liveStock <= 0;
        return {
          lineKey: line.lineKey,
          sku: line.sku,
          name: line.name,
          liveStock,
          cartQty: totalCartQty,
          isInsufficient,
          isOutOfStock,
        };
      })
      .filter((x) => x.isInsufficient || x.isOutOfStock);
  }, [activeTab.items, cartQtyByProductId, getEffectiveStock]);

  const hasBlockingStockError =
    !allowNegativeStock && stockWarnings.some((w) => w.isInsufficient);

  const buildPayload = useCallback((): SaveSalesInvoiceRequest | null => {
    const resolvedCustomerId = activeTab.customerId ?? walkInCustomer?.id;
    if (!resolvedCustomerId) {
      void message.error('Vui lòng chọn khách hàng trước khi lưu hóa đơn.');
      return null;
    }
    if (activeTab.items.length === 0) {
      void message.warning('Giỏ hàng chưa có sản phẩm nào.');
      return null;
    }

    return {
      customerId: resolvedCustomerId,
      invoiceDate: activeTab.invoiceDateTouched
        ? activeTab.invoiceDateIso || new Date().toISOString()
        : new Date().toISOString(),
      recipientName: activeTab.recipientName.trim() || null,
      deliveryPhone: activeTab.deliveryPhone.trim() || null,
      deliveryAddress: activeTab.deliveryAddress.trim() || null,
      discount: totals.invoiceDiscount,
      paidAmount: Math.max(0, totals.appliedToInvoice),
      paymentMethod: activeTab.paymentMethod,
      notes: activeTab.notes.trim() || null,
      items: activeTab.items.map((line) => ({
        productId: line.productId,
        quantity: line.quantity,
        unitPrice: line.unitPrice,
        discountAmount: computeLineDiscountVnd(line),
        notes: line.notes.trim() || null,
      })),
    };
  }, [activeTab, totals.appliedToInvoice, totals.invoiceDiscount, walkInCustomer?.id]);

  const invalidateAfterSale = useCallback(() => {
    void queryClient.invalidateQueries({ queryKey: ['sales-invoices'] });
    void queryClient.invalidateQueries({ queryKey: ['products'] });
    void queryClient.invalidateQueries({ queryKey: ['products-quick-search'] });
    void queryClient.invalidateQueries({ queryKey: ['pos-cart-stocks'] });
    void queryClient.invalidateQueries({ queryKey: ['partners'] });
    void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
  }, [queryClient]);

  const completeMutation = useMutation({
    mutationFn: async () => {
      const payload = buildPayload();
      if (!payload) {
        throw new Error('INVALID_PAYLOAD');
      }
      if (activeTab.draftInvoiceId) {
        return apiEndpoints.updateAndCompleteSalesInvoice(activeTab.draftInvoiceId, payload);
      }
      return apiEndpoints.createAndCompleteSalesInvoice(payload);
    },
    onSuccess: (created) => {
      const printMode = requestedPrintModeRef.current;
      requestedPrintModeRef.current = autoPrintBothOnF9 ? 'both' : 'none';
      setLastCompletedInvoice(created);

      void message.success({
        content: (
          <span>
            Đã thanh toán hóa đơn <strong>{created.code}</strong> ({formatVnd(created.totalAmount)}).{' '}
            <button
              type="button"
              className="underline font-medium text-[#0070F4] ml-1"
              onClick={() => setPreviewInvoice({ invoice: created, mode: 'invoice' })}
            >
              Xem mẫu in
            </button>
            <button
              type="button"
              className="underline font-medium text-slate-600 ml-2"
              onClick={() => navigate(`/sales-invoices?search=${encodeURIComponent(created.code)}`)}
            >
              Mở DS
            </button>
          </span>
        ),
        duration: 5,
      });

      closeTab(activeTab.tabId, walkInCustomer);
      setSearchText('');
      setSelectedLineKey(null);
      invalidateAfterSale();

      if (printMode !== 'none') {
        void dispatchDualPrint(created, printMode, { settings: settingsQuery.data }).then(
          (outcomes) => {
            const failed = outcomes.filter((o) => !o.success);
            if (failed.length > 0) {
              void message.warning(failed.map((f) => f.message).join(' | '));
            } else if (outcomes.some((o) => o.mode === 'silent')) {
              void message.info(outcomes.map((o) => o.message).join(' | '));
            }
          },
        );
      }

      setTimeout(() => searchInputRef.current?.focus(), 60);
    },
    onError: (error) => {
      if (error instanceof Error && error.message === 'INVALID_PAYLOAD') {
        return;
      }
      void message.error(getApiErrorMessage(error, 'Không thể chốt hóa đơn bán hàng.'));
    },
  });

  const saveDraftMutation = useMutation({
    mutationFn: async () => {
      const payload = buildPayload();
      if (!payload) {
        throw new Error('INVALID_PAYLOAD');
      }
      if (activeTab.draftInvoiceId) {
        return apiEndpoints.updateSalesDraft(activeTab.draftInvoiceId, {
          ...payload,
          paidAmount: 0,
        });
      }
      return apiEndpoints.createSalesDraft({
        ...payload,
        paidAmount: 0,
      });
    },
    onSuccess: (saved) => {
      setLastCompletedInvoice(saved);
      void message.success({
        content: (
          <span>
            Đã lưu tạm &amp; ghi công nợ <strong>{saved.code}</strong> ({formatVnd(saved.totalAmount)}).{' '}
            <button
              type="button"
              className="underline font-medium text-[#0070F4] ml-1"
              onClick={() => setPreviewInvoice({ invoice: saved, mode: 'invoice' })}
            >
              Xem / In
            </button>
          </span>
        ),
        duration: 5,
      });
      invalidateAfterSale();
      closeTab(activeTab.tabId, walkInCustomer);
      setSearchText('');
      setSelectedLineKey(null);
    },
    onError: (error) => {
      if (error instanceof Error && error.message === 'INVALID_PAYLOAD') {
        return;
      }
      void message.error(getApiErrorMessage(error, 'Không thể lưu phiếu tạm.'));
    },
  });

  const quickCustomerMutation = useMutation({
    mutationFn: (values: QuickCustomerFormValues) =>
      apiEndpoints.createPartner({
        name: values.name.trim(),
        partnerType: 'Customer',
        phone: values.phone?.trim() || null,
        address: values.address?.trim() || null,
        openingReceivable: 0,
        openingPayable: 0,
      }),
    onSuccess: (createdPartner) => {
      void message.success(`Đã thêm khách hàng ${createdPartner.code} — ${createdPartner.name}`);
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      setTabCustomer(activeTab.tabId, createdPartner);
      setQuickCustomerOpen(false);
      quickCustomerForm.resetFields();
    },
    onError: (error) => {
      void message.error(getApiErrorMessage(error, 'Không thể tạo nhanh khách hàng.'));
    },
  });

  const handlePrintQuotation = useCallback(
    (options?: { previewModal?: boolean; forcePreview?: boolean }) => {
      if (activeTab.items.length === 0) {
        void message.warning('Giỏ hàng chưa có sản phẩm nào.');
        return;
      }

      const selectedCustomer =
        customersQuery.data?.find((c) => c.id === activeTab.customerId) ?? walkInCustomer;
      const quotationInvoice = buildQuotationInvoiceFromPosTab(activeTab, {
        fallbackCustomer: selectedCustomer,
        createdBy: currentUser?.fullName || currentUser?.username || 'Nhân viên',
      });

      if (options?.previewModal) {
        setPreviewInvoice({
          invoice: quotationInvoice,
          mode: 'invoice',
          documentKind: 'quotation',
        });
        return;
      }

      void dispatchQuotationPrint(quotationInvoice, {
        settings: settingsQuery.data,
        forcePreview: options?.forcePreview,
      }).then((outcome) => {
        if (outcome.success) {
          void message.success(outcome.message);
        } else {
          void message.warning(outcome.message);
        }
      });
    },
    [
      activeTab,
      currentUser?.fullName,
      currentUser?.username,
      customersQuery.data,
      settingsQuery.data,
      walkInCustomer,
    ],
  );

  const handlePickProduct = useCallback(
    (product: ProductQuickSearchDto) => {
      const liveStock = getEffectiveStock(product.id, product.currentStock);
      const existingQty = cartQtyByProductId[product.id] ?? 0;

      if (!allowNegativeStock && liveStock < existingQty + 1) {
        void message.warning(
          `Sản phẩm "${product.name}" chỉ còn tồn ${formatQty(liveStock)} ${product.unitName}.`,
        );
      }

      addOrIncrementProduct(activeTab.tabId, { ...product, currentStock: liveStock }, 1);
      setSearchText('');
      setDropdownOpen(false);
      setHighlightedIndex(0);
      setTimeout(() => searchInputRef.current?.focus(), 20);
    },
    [activeTab.tabId, addOrIncrementProduct, allowNegativeStock, cartQtyByProductId, getEffectiveStock],
  );

  const handleDuplicateLine = useCallback(
    (line: PosCartItem) => {
      const liveStock = getEffectiveStock(line.productId, line.currentStock);
      const existingQty = cartQtyByProductId[line.productId] ?? 0;

      if (!allowNegativeStock && liveStock < existingQty + 1) {
        void message.warning(
          `Sản phẩm "${line.name}" chỉ còn tồn ${formatQty(liveStock)} ${line.unitName}.`,
        );
      }

      const newLineKey = duplicateCartItem(activeTab.tabId, line.lineKey);
      if (newLineKey) {
        setSelectedLineKey(newLineKey);
      }
    },
    [activeTab.tabId, allowNegativeStock, cartQtyByProductId, duplicateCartItem, getEffectiveStock],
  );

  const handleSearchKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'ArrowDown') {
      e.preventDefault();
      if (searchResults.length > 0) {
        setDropdownOpen(true);
        setHighlightedIndex((prev) => (prev + 1) % searchResults.length);
      }
      return;
    }
    if (e.key === 'ArrowUp') {
      e.preventDefault();
      if (searchResults.length > 0) {
        setDropdownOpen(true);
        setHighlightedIndex((prev) => (prev - 1 + searchResults.length) % searchResults.length);
      }
      return;
    }
    if (e.key === 'Escape') {
      setDropdownOpen(false);
      return;
    }
    if (e.key === 'Enter') {
      const trimmed = searchText.trim();
      if (!trimmed || searchResults.length === 0) {
        return;
      }
      e.preventDefault();
      const lower = trimmed.toLowerCase();
      const exactMatch =
        searchResults.find(
          (p) =>
            (p.barcode && p.barcode.toLowerCase() === lower) ||
            p.sku.toLowerCase() === lower,
        ) ??
        searchResults[highlightedIndex] ??
        (searchResults.length === 1 ? searchResults[0] : undefined);

      if (exactMatch) {
        handlePickProduct(exactMatch);
      }
    }
  };

  // Keyboard hotkeys: F3 (search), F4 (customer), F9 (checkout + print 2 mẫu), Alt+1 (DeliveryNote), Alt+2 (SalesInvoice), Delete (remove row)
  useEffect(() => {
    const triggerSingleTemplatePrint = (kind: 'delivery' | 'invoice') => {
      if (activeTab.items.length > 0 && !completeMutation.isPending && !saveDraftMutation.isPending && !hasBlockingStockError) {
        const templateLabel = kind === 'delivery' ? 'Phiếu giao hàng' : 'Hóa đơn bán hàng';
        Modal.confirm({
          title: `Thanh toán & in ${templateLabel}?`,
          content: `Đơn hàng hiện có ${activeTab.items.length} dòng (${formatVnd(totals.totalAmount)}). Nhấn xác nhận để hoàn tất thanh toán và in ${templateLabel}.`,
          okText: 'Xác nhận thanh toán & In',
          cancelText: 'Hủy',
          onOk: () => {
            requestedPrintModeRef.current = kind;
            completeMutation.mutate();
          },
        });
        return;
      }
      if (lastCompletedInvoice) {
        void dispatchSinglePrint(lastCompletedInvoice, kind, {
          settings: settingsQuery.data,
        }).then((outcome) => {
          if (outcome.success) {
            void message.success(outcome.message);
          } else {
            void message.warning(outcome.message);
          }
        });
      } else {
        void message.info('Chưa có hóa đơn để in. Hãy thêm hàng vào giỏ hoặc chốt 1 đơn trước.');
      }
    };

    const onGlobalKeyDown = (e: KeyboardEvent) => {
      if (quickCustomerOpen || previewInvoice) {
        return;
      }
      if (e.key === 'F3') {
        e.preventDefault();
        searchInputRef.current?.focus();
        searchInputRef.current?.select();
        setDropdownOpen(true);
        return;
      }
      if (e.key === 'F4') {
        e.preventDefault();
        customerSelectRef.current?.focus?.();
        return;
      }
      if (e.key === 'F9') {
        e.preventDefault();
        if (
          !completeMutation.isPending &&
          !saveDraftMutation.isPending &&
          activeTab.items.length > 0 &&
          !hasBlockingStockError
        ) {
          requestedPrintModeRef.current = autoPrintBothOnF9 ? 'both' : 'none';
          completeMutation.mutate();
        }
        return;
      }
      if (e.altKey && (e.key === '1' || e.code === 'Digit1')) {
        e.preventDefault();
        triggerSingleTemplatePrint('delivery');
        return;
      }
      if (e.altKey && (e.key === '2' || e.code === 'Digit2')) {
        e.preventDefault();
        triggerSingleTemplatePrint('invoice');
        return;
      }
      if (e.key === 'Delete' && selectedLineKey) {
        const activeEl = document.activeElement;
        const isTyping =
          activeEl &&
          (activeEl.tagName === 'INPUT' ||
            activeEl.tagName === 'TEXTAREA' ||
            activeEl.getAttribute('contenteditable') === 'true');
        if (!isTyping) {
          e.preventDefault();
          removeCartItem(activeTab.tabId, selectedLineKey);
          setSelectedLineKey(null);
        }
      }
    };

    window.addEventListener('keydown', onGlobalKeyDown);
    return () => window.removeEventListener('keydown', onGlobalKeyDown);
  }, [
    activeTab.items.length,
    activeTab.tabId,
    autoPrintBothOnF9,
    completeMutation,
    hasBlockingStockError,
    lastCompletedInvoice,
    previewInvoice,
    quickCustomerOpen,
    removeCartItem,
    saveDraftMutation.isPending,
    selectedLineKey,
    settingsQuery.data,
    totals.totalAmount,
  ]);

  const customerOptions: SelectProps['options'] = useMemo(
    () =>
      (customersQuery.data ?? []).map((c: PartnerDto) => ({
        value: c.id,
        label: `${c.code} — ${c.name}${c.phone ? ` (${c.phone})` : ''}`,
      })),
    [customersQuery.data],
  );

  return (
    <div className="space-y-3">
      {/* Top Multi-tab Strip + Search + Hotkey Hints */}
      <div className="bg-white border border-slate-200 rounded-md px-3 py-2 flex flex-wrap items-center justify-between gap-2.5 shadow-sm">
        <div className="flex flex-wrap items-center gap-1.5 flex-1 min-w-0">
          {tabs.map((tab) => {
            const isActive = tab.tabId === activeTab.tabId;
            const tabTotals = computeOrderTotals(tab);
            return (
              <div
                key={tab.tabId}
                className={`group flex items-center gap-1.5 px-2.5 py-1 rounded border text-xs cursor-pointer transition-colors ${
                  isActive
                    ? 'bg-[#0070F4] text-white border-[#0070F4] font-semibold'
                    : 'bg-slate-50 text-slate-700 border-slate-200 hover:border-[#0070F4]/50 hover:bg-blue-50/40'
                }`}
                onClick={() => setActiveTab(tab.tabId)}
              >
                <span className="truncate max-w-[130px]">{tab.title}</span>
                {tab.items.length > 0 && (
                  <span
                    className={`px-1.5 py-0.5 rounded-full text-[10px] tabular-nums leading-none ${
                      isActive ? 'bg-white/20 text-white' : 'bg-slate-200 text-slate-700'
                    }`}
                  >
                    {tab.items.length}
                  </span>
                )}
                {!isActive && tabTotals.totalAmount > 0 && (
                  <span className="text-[11px] text-slate-500 tabular-nums hidden xl:inline">
                    · {formatVnd(tabTotals.totalAmount, { showSymbol: false })}
                  </span>
                )}
                <button
                  type="button"
                  title={`Xóa ${tab.title}`}
                  aria-label={`Xóa ${tab.title}`}
                  className={`ml-0.5 inline-flex items-center justify-center w-4 h-4 rounded-full border-0 bg-transparent p-0 leading-none cursor-pointer transition-colors ${
                    isActive
                      ? 'text-white/90 hover:text-white hover:bg-white/25'
                      : 'text-slate-500 hover:text-red-600 hover:bg-red-100'
                  }`}
                  onClick={(e) => {
                    e.stopPropagation();
                    closeTab(tab.tabId, walkInCustomer);
                  }}
                >
                  <CloseOutlined className="text-[11px]" />
                </button>
              </div>
            );
          })}

          <Button
            size="small"
            icon={<PlusOutlined />}
            onClick={() => addTab()}
            className="text-xs border-dashed"
          >
            Thêm đơn
          </Button>
        </div>

        <div className="flex flex-wrap items-center gap-2 text-[11px] text-slate-500">
          {recentRemoteSale && (
            <Tag
              closable
              color="blue"
              className="m-0 text-[11px]"
              onClose={() => recordRemoteSale(null)}
            >
              LAN vừa chốt {recentRemoteSale.code} · {formatVnd(recentRemoteSale.totalAmount)} (
              {recentRemoteSale.createdBy})
            </Tag>
          )}
          <span className="hidden md:inline">
            <kbd className="px-1.5 py-0.5 bg-slate-100 border border-slate-300 rounded text-[10px] font-semibold">
              F3
            </kbd>{' '}
            Tìm hàng
          </span>
          <span className="hidden md:inline">
            <kbd className="px-1.5 py-0.5 bg-slate-100 border border-slate-300 rounded text-[10px] font-semibold">
              F4
            </kbd>{' '}
            Khách hàng
          </span>
          <span className="hidden md:inline">
            <kbd className="px-1.5 py-0.5 bg-slate-100 border border-slate-300 rounded text-[10px] font-semibold">
              F9
            </kbd>{' '}
            Thanh toán &amp; In 2 mẫu
          </span>
          <span className="hidden xl:inline">
            <kbd className="px-1.5 py-0.5 bg-slate-100 border border-slate-300 rounded text-[10px] font-semibold">
              Alt+1
            </kbd>{' '}
            Phiếu giao
          </span>
          <span className="hidden xl:inline">
            <kbd className="px-1.5 py-0.5 bg-slate-100 border border-slate-300 rounded text-[10px] font-semibold">
              Alt+2
            </kbd>{' '}
            Hóa đơn bán hàng
          </span>
        </div>
      </div>

      {/* Last Completed Invoice Quick Dual-Print Strip */}
      {lastCompletedInvoice && (
        <div className="bg-emerald-50/80 border border-emerald-200 rounded-md px-3 py-1.5 flex flex-wrap items-center justify-between gap-2 text-xs">
          <div className="text-emerald-900 min-w-0 break-words">
            Vừa chốt đơn <strong>{lastCompletedInvoice.code}</strong> —{' '}
            <span className="font-semibold tabular-nums">
              {formatVnd(lastCompletedInvoice.totalAmount)}
            </span>{' '}
            ({lastCompletedInvoice.customerName})
          </div>
          <Space size={6} wrap>
            <Button
              size="small"
              icon={<FileTextOutlined />}
              onClick={() =>
                void dispatchSinglePrint(lastCompletedInvoice, 'delivery', {
                  settings: settingsQuery.data,
                }).then((r) => message.info(r.message))
              }
            >
              In Phiếu Giao (Alt+1)
            </Button>
            <Button
              size="small"
              icon={<PrinterOutlined />}
              onClick={() =>
                void dispatchSinglePrint(lastCompletedInvoice, 'invoice', {
                  settings: settingsQuery.data,
                }).then((r) => message.info(r.message))
              }
            >
              In Hóa Đơn Bán Hàng (Alt+2)
            </Button>
            <Button
              size="small"
              type="primary"
              ghost
              icon={<EyeOutlined />}
              onClick={() =>
                setPreviewInvoice({ invoice: lastCompletedInvoice, mode: 'invoice' })
              }
            >
              Xem 2 mẫu in
            </Button>
          </Space>
        </div>
      )}

      {/* Main 70% / 30% POS Workspace */}
      <div className="grid grid-cols-1 lg:grid-cols-[minmax(0,7fr)_minmax(340px,3fr)] gap-3 items-start">
        {/* LEFT COLUMN (70%): Quick Search / Barcode + Cart Table */}
        <div className="space-y-3 min-w-0">
          {/* Quick Search Bar */}
          <div className="bg-white border border-slate-200 rounded-md p-2.5 shadow-sm relative">
            <div className="flex items-center gap-2">
              <Input
                ref={searchInputRef}
                size="middle"
                allowClear
                value={searchText}
                onFocus={() => setDropdownOpen(true)}
                onBlur={() => setTimeout(() => setDropdownOpen(false), 180)}
                onChange={(e) => {
                  setSearchText(e.target.value);
                  setDropdownOpen(true);
                  setHighlightedIndex(0);
                }}
                onKeyDown={handleSearchKeyDown}
                prefix={<SearchOutlined className="text-[#0070F4]" />}
                suffix={
                  <Tooltip title="Quét Barcode hoặc gõ SKU rồi Enter để tự động cộng +1 vào giỏ">
                    <BarcodeOutlined className="text-slate-400" />
                  </Tooltip>
                }
                placeholder="Tìm nhanh theo Tên (không dấu), Mã SKU hoặc quét Barcode [F3] — Enter để thêm nhanh +1..."
              />
              {activeTab.draftInvoiceCode && (
                <Tag color="blue" className="m-0 shrink-0 font-semibold">
                  Phiếu tạm: {activeTab.draftInvoiceCode}
                </Tag>
              )}
            </div>

            {dropdownOpen && searchResults.length > 0 && (
              <div className="absolute left-0 right-0 top-full mt-1 z-30 bg-white border border-slate-300 rounded-md shadow-lg max-h-80 overflow-y-auto divide-y divide-slate-100">
                {searchResults.map((p, idx) => {
                  const liveStock = getEffectiveStock(p.id, p.currentStock);
                  const inCart = cartQtyByProductId[p.id] ?? 0;
                  const outOfStock = liveStock <= 0;
                  return (
                    <button
                      key={p.id}
                      type="button"
                      onMouseDown={(e) => {
                        e.preventDefault();
                        handlePickProduct(p);
                      }}
                      className={`w-full text-left px-3 py-2 flex items-center justify-between gap-3 transition-colors ${
                        idx === highlightedIndex ? 'bg-blue-50' : 'hover:bg-slate-50'
                      }`}
                    >
                      <div className="min-w-0 flex-1">
                        <div className="flex items-center gap-2">
                          <span className="font-semibold text-xs text-[#0070F4] tabular-nums">
                            {p.sku}
                          </span>
                          {p.barcode && (
                            <span className="text-[11px] text-slate-400 tabular-nums">
                              [{p.barcode}]
                            </span>
                          )}
                          <span className="text-sm font-medium text-slate-900 truncate">
                            {p.name}
                          </span>
                        </div>
                        <div className="text-[11px] text-slate-500 mt-0.5 flex items-center gap-3">
                          <span>ĐVT: {p.unitName}</span>
                          {p.specification && <span>Quy cách: {p.specification}</span>}
                          {inCart > 0 && (
                            <span className="text-[#0070F4] font-medium tabular-nums">
                              Đang có trong giỏ: {formatQty(inCart)}
                            </span>
                          )}
                        </div>
                      </div>

                      <div className="flex items-center gap-2.5 shrink-0">
                        <Tag
                          color={outOfStock ? 'red' : liveStock <= 5 ? 'orange' : 'green'}
                          className="m-0 tabular-nums text-[11px]"
                        >
                          Tồn: {formatQty(liveStock)}
                        </Tag>
                        <div className="text-right min-w-[96px] font-semibold text-sm text-slate-900 tabular-nums">
                          {formatVnd(p.defaultSalePrice)}
                        </div>
                      </div>
                    </button>
                  );
                })}
              </div>
            )}
          </div>

          {/* Real-time Stock Warning Banner */}
          {stockWarnings.length > 0 && (
            <Alert
              type={hasBlockingStockError ? 'error' : 'warning'}
              showIcon
              icon={<WarningOutlined />}
              message={
                hasBlockingStockError
                  ? 'Cảnh báo tồn kho: Có mặt hàng vượt tồn khả dụng (máy trạm khác vừa xuất kho).'
                  : 'Lưu ý tồn kho thấp trên giỏ hàng hiện tại:'
              }
              description={
                <div className="flex flex-wrap gap-x-4 gap-y-1 text-xs mt-0.5">
                  {stockWarnings.map((w) => (
                    <span key={w.lineKey}>
                      <strong>{w.sku}</strong> ({w.name}): chọn{' '}
                      <strong className="tabular-nums">{formatQty(w.cartQty)}</strong> / tồn thực
                      tế{' '}
                      <strong className="text-red-700 tabular-nums">{formatQty(w.liveStock)}</strong>
                    </span>
                  ))}
                </div>
              }
            />
          )}

          {/* Compact Cart Grid */}
          <div className="bg-white border border-slate-200 rounded-md shadow-sm overflow-hidden">
            <div className="px-3 py-2 border-b border-slate-200 flex items-center justify-between bg-slate-50/70">
              <div className="text-xs font-semibold text-slate-800">
                Giỏ hàng hiện tại ({activeTab.items.length} dòng ·{' '}
                <span className="tabular-nums text-[#0070F4]">{formatQty(totals.totalQuantity)}</span>{' '}
                sản phẩm)
              </div>
              {activeTab.items.length > 0 && (
                <Button
                  size="small"
                  type="text"
                  danger
                  onClick={() => {
                    resetTab(activeTab.tabId, walkInCustomer);
                    setSelectedLineKey(null);
                  }}
                >
                  Xóa hết giỏ
                </Button>
              )}
            </div>

            {activeTab.items.length === 0 ? (
              <div className="py-14">
                <Empty
                  image={Empty.PRESENTED_IMAGE_SIMPLE}
                  description={
                    <div className="text-xs text-slate-500">
                      Chưa có hàng hóa trong <strong>{activeTab.title}</strong>. Nhấn{' '}
                      <kbd className="px-1.5 py-0.5 bg-slate-100 border border-slate-300 rounded text-[10px]">
                        F3
                      </kbd>{' '}
                      hoặc quét mã vạch để thêm nhanh vào giỏ.
                    </div>
                  }
                />
              </div>
            ) : (
              <div className="overflow-x-auto">
                <table className="w-full text-left border-collapse">
                  <thead>
                    <tr className="bg-slate-50 border-b border-slate-200 text-[12px] font-semibold text-slate-600">
                      <th className="py-2 px-2.5 w-9 text-center">#</th>
                      <th className="py-2 px-2.5 min-w-[200px]">Hàng hóa</th>
                      <th className="py-2 px-2.5 w-28 text-right">Số lượng</th>
                      <th className="py-2 px-2.5 w-32 text-right">Đơn giá bán</th>
                      <th className="py-2 px-2.5 w-36 text-right">Chiết khấu</th>
                      <th className="py-2 px-2.5 w-32 text-right">Thành tiền</th>
                      <th className="py-2 px-2 w-[72px] text-center"></th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-100 text-[13px]">
                    {activeTab.items.map((line: PosCartItem, idx) => {
                      const liveStock = getEffectiveStock(line.productId, line.currentStock);
                      const totalCartQty = cartQtyByProductId[line.productId] ?? line.quantity;
                      const exceedsStock = totalCartQty > liveStock;
                      const lineTotal = computeLineTotal(line);
                      const isRowSelected = selectedLineKey === line.lineKey;

                      return (
                        <tr
                          key={line.lineKey}
                          onClick={() => setSelectedLineKey(line.lineKey)}
                          className={`transition-colors ${
                            exceedsStock
                              ? 'bg-red-50/70'
                              : isRowSelected
                                ? 'bg-blue-50/60'
                                : 'hover:bg-slate-50'
                          }`}
                        >
                          <td className="py-2 px-2.5 text-center text-xs text-slate-400 tabular-nums align-top">
                            {idx + 1}
                          </td>

                          <td className="py-2 px-2.5 align-top">
                            <div className="flex flex-wrap items-center gap-1.5">
                              <span className="font-semibold text-[#0070F4] text-xs tabular-nums">
                                {line.sku}
                              </span>
                              <span className="font-medium text-slate-900">{line.name}</span>
                            </div>
                            <div className="flex flex-wrap items-center gap-2 mt-1">
                              <span className="text-[11px] text-slate-500">ĐVT: {line.unitName}</span>
                              <Tag
                                color={
                                  exceedsStock
                                    ? 'red'
                                    : liveStock <= 0
                                      ? 'red'
                                      : liveStock <= 5
                                        ? 'orange'
                                        : 'default'
                                }
                                className="m-0 text-[10px] leading-tight tabular-nums"
                              >
                                Tồn: {formatQty(liveStock)}
                              </Tag>
                              {exceedsStock && (
                                <span className="text-[11px] font-medium text-red-600">
                                  Thiếu {formatQty(totalCartQty - Math.max(0, liveStock))}
                                </span>
                              )}
                            </div>
                            <Input
                              size="small"
                              variant="borderless"
                              placeholder="Ghi chú dòng (bảo hành, seri, ghi chú giao)..."
                              className="mt-1 px-0 text-[11px] text-slate-600"
                              value={line.notes}
                              onChange={(e) =>
                                updateCartItem(activeTab.tabId, line.lineKey, {
                                  notes: e.target.value,
                                })
                              }
                            />
                          </td>

                          <td className="py-2 px-2.5 align-top">
                            <InputNumber
                              size="small"
                              min={0.0001}
                              step={1}
                              precision={4}
                              className="w-full tabular-nums"
                              value={line.quantity}
                              status={exceedsStock && !allowNegativeStock ? 'error' : undefined}
                              onChange={(val) =>
                                updateCartItem(activeTab.tabId, line.lineKey, {
                                  quantity: val && val > 0 ? val : 1,
                                })
                              }
                            />
                          </td>

                          <td className="py-2 px-2.5 align-top">
                            <CurrencyInput
                              size="small"
                              allowDecimal
                              value={line.unitPrice}
                              onChange={(val) =>
                                updateCartItem(activeTab.tabId, line.lineKey, {
                                  unitPrice: val ?? 0,
                                })
                              }
                            />
                          </td>

                          <td className="py-2 px-2.5 align-top">
                            <div className="flex items-center gap-1">
                              <Button
                                size="small"
                                className="px-1.5 text-[11px] font-semibold shrink-0"
                                onClick={() => {
                                  const nextMode: DiscountMode =
                                    line.discountMode === 'vnd' ? 'percent' : 'vnd';
                                  updateCartItem(activeTab.tabId, line.lineKey, {
                                    discountMode: nextMode,
                                    discountValue: 0,
                                  });
                                }}
                              >
                                {line.discountMode === 'vnd' ? '₫' : '%'}
                              </Button>
                              {line.discountMode === 'vnd' ? (
                                <CurrencyInput
                                  size="small"
                                  allowDecimal
                                  showCurrencySymbol={false}
                                  value={line.discountValue}
                                  onChange={(val) =>
                                    updateCartItem(activeTab.tabId, line.lineKey, {
                                      discountValue: val ?? 0,
                                    })
                                  }
                                />
                              ) : (
                                <InputNumber
                                  size="small"
                                  min={0}
                                  max={100}
                                  precision={2}
                                  controls={false}
                                  className="w-full tabular-nums"
                                  value={line.discountValue}
                                  onChange={(val) =>
                                    updateCartItem(activeTab.tabId, line.lineKey, {
                                      discountValue: val ?? 0,
                                    })
                                  }
                                />
                              )}
                            </div>
                          </td>

                          <td className="py-2 px-2.5 text-right align-top">
                            <div className="font-semibold text-slate-900 tabular-nums">
                              {formatVnd(lineTotal)}
                            </div>
                            <div className="text-[11px] text-slate-400 tabular-nums">
                              {formatUnitPrice(line.unitPrice)}
                            </div>
                          </td>

                          <td className="py-2 px-2 text-center align-top">
                            <div className="inline-flex items-center gap-0.5">
                              <Tooltip title="Thêm dòng mới cùng mã hàng (tách ghi chú/giá riêng)">
                                <Button
                                  size="small"
                                  type="text"
                                  className="text-[#0070F4]"
                                  aria-label={`Tách dòng mới cho ${line.name}`}
                                  icon={<CopyOutlined />}
                                  onClick={(e) => {
                                    e.stopPropagation();
                                    handleDuplicateLine(line);
                                  }}
                                />
                              </Tooltip>
                              <Button
                                size="small"
                                type="text"
                                danger
                                aria-label={`Xóa ${line.name}`}
                                icon={<DeleteOutlined />}
                                onClick={(e) => {
                                  e.stopPropagation();
                                  removeCartItem(activeTab.tabId, line.lineKey);
                                }}
                              />
                            </div>
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </div>

        {/* RIGHT COLUMN (30%): Customer, Old Debt, Discount, Payment & Checkout */}
        <div className="bg-white border border-slate-200 rounded-md p-3.5 shadow-sm space-y-3 min-w-0">
          {/* Customer Select + Quick Add */}
          <div className="min-w-0">
            <div className="flex items-center justify-between gap-2 mb-1.5">
              <span className="text-xs font-semibold text-slate-700 shrink-0">Khách hàng (F4)</span>
              <span className="text-[11px] text-slate-400 truncate">{activeTab.customerCode}</span>
            </div>
            <div className="flex items-center gap-1.5 min-w-0">
              <Select
                ref={customerSelectRef}
                showSearch
                size="middle"
                className="flex-1 min-w-0"
                optionFilterProp="label"
                placeholder="Chọn khách hàng..."
                value={activeTab.customerId ?? undefined}
                options={customerOptions}
                onChange={(val) => {
                  const found = customersQuery.data?.find((c) => c.id === val);
                  if (found) {
                    setTabCustomer(activeTab.tabId, found);
                  }
                }}
              />
              <Tooltip title="Thêm nhanh khách hàng mới">
                <Button
                  className="shrink-0"
                  icon={<UserAddOutlined />}
                  onClick={() => setQuickCustomerOpen(true)}
                  aria-label="Thêm nhanh khách hàng"
                />
              </Tooltip>
            </div>

            {/* Old Debt Strip */}
            <div className="mt-2 px-2.5 py-1.5 rounded bg-slate-50 border border-slate-200 flex items-center justify-between text-xs">
              <span className="text-slate-600">Nợ cũ hiện tại:</span>
              <span
                className={`font-semibold tabular-nums ${
                  activeTab.oldDebt > 0 ? 'text-amber-700' : 'text-slate-700'
                }`}
              >
                {formatVnd(activeTab.oldDebt)}
              </span>
            </div>
          </div>

          {/* Invoice Date + Optional Delivery Info */}
          <div className="space-y-2 pt-1 border-t border-slate-100">
            <div className="flex items-center justify-between gap-2">
              <span className="text-xs text-slate-600 shrink-0">Ngày bán:</span>
              <DatePicker
                showTime
                size="small"
                format="DD/MM/YYYY HH:mm"
                allowClear={false}
                value={dayjs(
                  activeTab.invoiceDateTouched ? activeTab.invoiceDateIso : liveClockIso,
                )}
                onChange={(d) =>
                  updateTabFields(activeTab.tabId, {
                    invoiceDateIso: (d ?? dayjs()).toISOString(),
                    invoiceDateTouched: Boolean(d),
                  })
                }
              />
            </div>

            <div className="flex items-center justify-between">
              <button
                type="button"
                className="text-xs text-[#0070F4] hover:text-[#0052CC] inline-flex items-center gap-1 font-medium"
                onClick={() => setShowDeliverySection((v) => !v)}
              >
                <EnvironmentOutlined />
                {showDeliverySection ? 'Ẩn thông tin giao hàng' : 'Thông tin người nhận & giao hàng'}
              </button>
            </div>

            {showDeliverySection && (
              <div className="space-y-1.5 p-2 rounded bg-slate-50 border border-slate-200">
                <Input
                  size="small"
                  placeholder="Tên người nhận hàng"
                  value={activeTab.recipientName}
                  onChange={(e) =>
                    updateTabFields(activeTab.tabId, { recipientName: e.target.value })
                  }
                />
                <Input
                  size="small"
                  placeholder="Số điện thoại giao hàng"
                  value={activeTab.deliveryPhone}
                  onChange={(e) =>
                    updateTabFields(activeTab.tabId, { deliveryPhone: e.target.value })
                  }
                />
                <Input.TextArea
                  rows={2}
                  size="small"
                  placeholder="Địa chỉ giao hàng chi tiết (dùng khi in Phiếu giao hàng)"
                  value={activeTab.deliveryAddress}
                  onChange={(e) =>
                    updateTabFields(activeTab.tabId, { deliveryAddress: e.target.value })
                  }
                />
              </div>
            )}
          </div>

          {/* Totals & Discount */}
          <div className="space-y-2 pt-2 border-t border-slate-200 text-xs">
            <div className="flex items-center justify-between">
              <span className="text-slate-600">
                Tổng tiền hàng ({formatQty(totals.totalQuantity)})
              </span>
              <span className="font-semibold text-slate-900 tabular-nums text-sm">
                {formatVnd(totals.subTotal)}
              </span>
            </div>

            <div className="flex items-center justify-between gap-2">
              <div className="flex items-center gap-1.5">
                <span className="text-slate-600">Giảm giá HĐ</span>
                <Segmented
                  size="small"
                  value={activeTab.discountMode}
                  options={[
                    { label: '₫', value: 'vnd' },
                    { label: '%', value: 'percent' },
                  ]}
                  onChange={(val) =>
                    updateTabFields(activeTab.tabId, {
                      discountMode: val as DiscountMode,
                      discountValue: 0,
                    })
                  }
                />
              </div>
              <div className="w-36">
                {activeTab.discountMode === 'vnd' ? (
                  <CurrencyInput
                    size="small"
                    allowDecimal
                    value={activeTab.discountValue}
                    onChange={(val) =>
                      updateTabFields(activeTab.tabId, { discountValue: val ?? 0 })
                    }
                  />
                ) : (
                  <InputNumber
                    size="small"
                    min={0}
                    max={100}
                    precision={2}
                    controls={false}
                    className="w-full tabular-nums"
                    suffix="%"
                    value={activeTab.discountValue}
                    onChange={(val) =>
                      updateTabFields(activeTab.tabId, { discountValue: val ?? 0 })
                    }
                  />
                )}
              </div>
            </div>

            <div className="flex items-center justify-between pt-1.5 border-t border-dashed border-slate-200">
              <span className="text-sm font-semibold text-slate-800">Khách cần trả</span>
              <span className="text-xl font-bold text-[#0070F4] tabular-nums">
                {formatVnd(totals.totalAmount)}
              </span>
            </div>
          </div>

          {/* Payment Method & Amount */}
          <div className="space-y-2 pt-2 border-t border-slate-200">
            <div className="flex items-center justify-between text-xs">
              <span className="text-slate-600 font-medium">Phương thức</span>
              <Radio.Group
                size="small"
                value={activeTab.paymentMethod}
                onChange={(e) =>
                  updateTabFields(activeTab.tabId, {
                    paymentMethod: e.target.value as PaymentMethod,
                  })
                }
              >
                <Radio value="Cash">Tiền mặt</Radio>
                <Radio value="BankTransfer">Chuyển khoản</Radio>
              </Radio.Group>
            </div>

            <div>
              <div className="flex items-center justify-between mb-1 text-xs">
                <span className="font-semibold text-slate-700">Khách thanh toán</span>
                <Space size={4}>
                  <Button
                    size="small"
                    type="link"
                    className="px-1 text-[11px] h-auto"
                    onClick={() =>
                      updateTabFields(activeTab.tabId, {
                        paidAmount: totals.totalAmount,
                        paidAmountTouched: false,
                      })
                    }
                  >
                    Trả đủ
                  </Button>
                  <Button
                    size="small"
                    type="link"
                    className="px-1 text-[11px] h-auto text-amber-600"
                    onClick={() =>
                      updateTabFields(activeTab.tabId, {
                        paidAmount: 0,
                        paidAmountTouched: true,
                      })
                    }
                  >
                    Ghi nợ 100%
                  </Button>
                </Space>
              </div>
              <CurrencyInput
                size="middle"
                allowDecimal
                value={totals.effectivePaid}
                onChange={(val) =>
                  updateTabFields(activeTab.tabId, {
                    paidAmount: val ?? 0,
                    paidAmountTouched: true,
                  })
                }
              />
            </div>

            {/* Change Due or New Debt Summary */}
            <div className="rounded bg-slate-50 border border-slate-200 p-2.5 space-y-1 text-xs">
              {totals.changeAmount > 0 ? (
                <div className="flex items-center justify-between text-emerald-700 font-semibold">
                  <span>Tiền thừa trả khách:</span>
                  <span className="tabular-nums text-sm">{formatVnd(totals.changeAmount)}</span>
                </div>
              ) : (
                <div className="flex items-center justify-between text-slate-600">
                  <span>Còn nợ từ hóa đơn này:</span>
                  <span
                    className={`font-semibold tabular-nums ${
                      totals.invoiceRemaining > 0 ? 'text-amber-700' : 'text-slate-700'
                    }`}
                  >
                    {formatVnd(totals.invoiceRemaining)}
                  </span>
                </div>
              )}

              <div className="flex items-center justify-between pt-1 border-t border-slate-200">
                <span className="text-slate-600 font-medium">Tổng nợ mới sau hóa đơn:</span>
                <span
                  className={`font-bold tabular-nums ${
                    totals.newDebt > 0 ? 'text-red-600' : 'text-emerald-700'
                  }`}
                >
                  {formatVnd(totals.newDebt)}
                </span>
              </div>
            </div>

            <Input.TextArea
              rows={2}
              size="small"
              placeholder="Ghi chú hóa đơn..."
              value={activeTab.notes}
              onChange={(e) => updateTabFields(activeTab.tabId, { notes: e.target.value })}
            />
          </div>

          {/* Primary Checkout, Quotation & Draft Buttons */}
          <div className="space-y-2 pt-1">
            <div className="grid grid-cols-2 gap-2">
              <Dropdown.Button
                size="large"
                disabled={
                  activeTab.items.length === 0 ||
                  completeMutation.isPending ||
                  saveDraftMutation.isPending
                }
                onClick={() => handlePrintQuotation()}
                className="w-full flex [&>button:first-child]:flex-1 [&>button:first-child]:text-xs [&>button:first-child]:font-medium"
                icon={<DownOutlined />}
                menu={{
                  items: [
                    {
                      key: 'preview-modal',
                      icon: <EyeOutlined />,
                      label: 'Xem trước & chọn khổ giấy',
                    },
                    {
                      key: 'print-preview',
                      icon: <PrinterOutlined />,
                      label: 'Mở hộp thoại in / Lưu PDF',
                    },
                  ],
                  onClick: ({ key }) => {
                    if (key === 'preview-modal') {
                      handlePrintQuotation({ previewModal: true });
                    } else if (key === 'print-preview') {
                      handlePrintQuotation({ forcePreview: true });
                    }
                  },
                }}
              >
                <PrinterOutlined /> In báo giá
              </Dropdown.Button>
              <Button
                size="large"
                icon={<SaveOutlined />}
                loading={saveDraftMutation.isPending}
                disabled={activeTab.items.length === 0 || completeMutation.isPending}
                onClick={() => {
                  if (activeTab.paidAmountTouched && totals.appliedToInvoice > 0) {
                    Modal.confirm({
                      title: 'Lưu tạm sẽ ghi nhận đã thu 0 ₫',
                      content: `Bạn đang nhập khách thanh toán ${formatVnd(totals.appliedToInvoice)}. Khi lưu tạm, hệ thống sẽ đặt số tiền đã thu là 0 ₫ và ghi công nợ ${formatVnd(totals.totalAmount)}. Bạn có muốn tiếp tục?`,
                      okText: 'Lưu tạm & Ghi nợ',
                      cancelText: 'Quay lại',
                      onOk: () => saveDraftMutation.mutate(),
                    });
                    return;
                  }
                  saveDraftMutation.mutate();
                }}
                className="text-xs font-medium"
              >
                Lưu tạm
              </Button>
            </div>
            <Button
              block
              size="large"
              type="primary"
              icon={<CheckCircleOutlined />}
              loading={completeMutation.isPending}
              disabled={
                activeTab.items.length === 0 ||
                hasBlockingStockError ||
                saveDraftMutation.isPending
              }
              onClick={() => {
                requestedPrintModeRef.current = autoPrintBothOnF9 ? 'both' : 'none';
                completeMutation.mutate();
              }}
              className="font-semibold bg-[#0070F4] hover:bg-[#0052CC]"
            >
              {autoPrintBothOnF9 ? 'THANH TOÁN & IN (F9)' : 'THANH TOÁN (F9)'}
            </Button>
          </div>
        </div>
      </div>

      <DualPrintPreviewModal
        invoice={previewInvoice?.invoice ?? null}
        initialMode={previewInvoice?.mode ?? 'invoice'}
        documentKind={previewInvoice?.documentKind ?? 'invoice'}
        open={Boolean(previewInvoice)}
        onClose={() => setPreviewInvoice(null)}
        settings={settingsQuery.data}
      />

      {/* Quick Create Customer Modal */}
      <Modal
        title="Thêm nhanh Khách hàng mới"
        open={quickCustomerOpen}
        onCancel={() => {
          setQuickCustomerOpen(false);
          quickCustomerForm.resetFields();
        }}
        onOk={() => quickCustomerForm.submit()}
        confirmLoading={quickCustomerMutation.isPending}
        okText="Lưu & Chọn ngay"
        cancelText="Đóng"
        destroyOnHidden
      >
        <Form
          form={quickCustomerForm}
          layout="vertical"
          onFinish={(vals) => quickCustomerMutation.mutate(vals)}
        >
          <Form.Item
            name="name"
            label="Tên khách hàng / Công ty"
            rules={[{ required: true, message: 'Vui lòng nhập tên khách hàng.' }]}
          >
            <Input autoFocus placeholder="VD: Anh Minh — Cửa hàng VLXD Hoàng Long" />
          </Form.Item>
          <Form.Item name="phone" label="Số điện thoại">
            <Input placeholder="VD: 0901 234 567" />
          </Form.Item>
          <Form.Item name="address" label="Địa chỉ giao hàng">
            <Input.TextArea rows={2} placeholder="Số nhà, đường, phường/xã..." />
          </Form.Item>
        </Form>
      </Modal>
    </div>
  );
}
