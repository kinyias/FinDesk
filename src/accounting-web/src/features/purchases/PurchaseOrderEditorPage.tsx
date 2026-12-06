import { useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  AutoComplete,
  Button,
  Card,
  DatePicker,
  Divider,
  Input,
  InputNumber,
  Select,
  Spin,
  Table,
  Tag,
  Tooltip,
  message,
} from 'antd';
import type { InputRef } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  ArrowLeftOutlined,
  CheckOutlined,
  DeleteOutlined,
  InfoCircleOutlined,
  SaveOutlined,
  SearchOutlined,
} from '@ant-design/icons';
import dayjs, { type Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { CurrencyInput } from '../../components/CurrencyInput';
import type {
  PaymentMethod,
  ProductQuickSearchDto,
  SavePurchaseInvoiceRequest,
} from '../../types/api';
import { formatQty, formatUnitPrice, formatVnd } from '../../utils/formatters';
import { allocatePurchasePreview } from './purchaseAllocation';

interface PurchaseEditorLine {
  rowKey: string;
  productId: string;
  sku: string;
  name: string;
  unitName: string;
  currentStock?: number;
  currentAvgCost?: number;
  quantity: number;
  unitPrice: number;
  discountAmount: number;
  notes: string;
}

export function PurchaseOrderEditorPage() {
  const navigate = useNavigate();
  const { id } = useParams<{ id: string }>();
  const isEditing = Boolean(id);
  const queryClient = useQueryClient();

  const searchInputRef = useRef<InputRef>(null);

  const [lines, setLines] = useState<PurchaseEditorLine[]>([]);
  const [supplierId, setSupplierId] = useState<string | undefined>(undefined);
  const [invoiceDate, setInvoiceDate] = useState<Dayjs>(dayjs());
  const [invoiceDiscount, setInvoiceDiscount] = useState<number>(0);
  const [extraCost, setExtraCost] = useState<number>(0);
  const [paidAmount, setPaidAmount] = useState<number>(0);
  const [paymentMethod, setPaymentMethod] = useState<PaymentMethod>('Cash');
  const [notes, setNotes] = useState<string>('');
  const [initializedFromDraft, setInitializedFromDraft] = useState(false);

  const [searchText, setSearchText] = useState('');
  const [searchResults, setSearchResults] = useState<ProductQuickSearchDto[]>([]);
  const [searchingProducts, setSearchingProducts] = useState(false);

  const suppliersQuery = useQuery({
    queryKey: ['partners', 'suppliers-active'],
    queryFn: () => apiEndpoints.getPartners({ partnerType: 'Supplier', isActive: true }),
  });

  const draftQuery = useQuery({
    queryKey: ['purchase-invoice-detail', id],
    queryFn: () => apiEndpoints.getPurchaseInvoiceById(id!),
    enabled: isEditing,
  });

  useEffect(() => {
    if (!isEditing || !draftQuery.data || initializedFromDraft) {
      return;
    }

    const d = draftQuery.data;
    if (d.status !== 'Draft') {
      message.warning(`Phiếu ${d.code} không ở trạng thái Nháp.`);
      navigate('/purchases', { replace: true });
      return;
    }

    setSupplierId(d.supplierId);
    setInvoiceDate(dayjs(d.invoiceDate));
    setInvoiceDiscount(d.discount ?? 0);
    setExtraCost(d.extraCost ?? 0);
    setPaidAmount(d.paidAmount ?? 0);
    setNotes(d.notes ?? '');
    setLines(
      d.items.map((item) => ({
        rowKey: item.id,
        productId: item.productId,
        sku: item.productSku,
        name: item.productName,
        unitName: item.unitName,
        currentAvgCost: item.unitPrice ?? 0,
        quantity: item.quantity,
        unitPrice: item.unitPrice ?? 0,
        discountAmount: item.discountAmount ?? 0,
        notes: item.notes ?? '',
      })),
    );
    setInitializedFromDraft(true);
  }, [isEditing, draftQuery.data, initializedFromDraft, navigate]);

  // Phím tắt F3 focus thanh tìm hàng nhanh
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'F3') {
        e.preventDefault();
        searchInputRef.current?.focus();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, []);

  // Debounce gọi API /api/products/quick-search (<150ms)
  useEffect(() => {
    const q = searchText.trim();
    if (!q) {
      setSearchResults([]);
      return;
    }

    let cancelled = false;
    const timer = window.setTimeout(async () => {
      setSearchingProducts(true);
      try {
        const res = await apiEndpoints.quickSearchProducts(q, 15);
        if (!cancelled) {
          setSearchResults(res);
        }
      } catch {
        if (!cancelled) {
          setSearchResults([]);
        }
      } finally {
        if (!cancelled) {
          setSearchingProducts(false);
        }
      }
    }, 160);

    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [searchText]);

  const addProductToGrid = (product: ProductQuickSearchDto) => {
    setLines((prev) => {
      const existingIndex = prev.findIndex((l) => l.productId === product.id);
      if (existingIndex >= 0) {
        return prev.map((l, idx) =>
          idx === existingIndex ? { ...l, quantity: l.quantity + 1 } : l,
        );
      }

      const defaultUnitCost = product.currentAvgCost && product.currentAvgCost > 0
        ? product.currentAvgCost
        : 0;

      return [
        ...prev,
        {
          rowKey: `${product.id}-${Date.now()}`,
          productId: product.id,
          sku: product.sku,
          name: product.name,
          unitName: product.unitName,
          currentStock: product.currentStock,
          currentAvgCost: product.currentAvgCost,
          quantity: 1,
          unitPrice: defaultUnitCost,
          discountAmount: 0,
          notes: '',
        },
      ];
    });
    setSearchText('');
    setSearchResults([]);
  };

  const handleBarcodeOrEnter = async () => {
    const q = searchText.trim();
    if (!q) {
      return;
    }

    const list = searchResults.length > 0 ? searchResults : await apiEndpoints.quickSearchProducts(q, 5);
    const exact = list.find(
      (p) =>
        p.barcode?.toLowerCase() === q.toLowerCase() ||
        p.sku.toLowerCase() === q.toLowerCase(),
    );

    if (exact) {
      addProductToGrid(exact);
    } else if (list.length === 1) {
      addProductToGrid(list[0]);
    }
  };

  const allocation = useMemo(
    () =>
      allocatePurchasePreview(
        lines.map((l) => ({
          quantity: l.quantity,
          unitPrice: l.unitPrice,
          discountAmount: l.discountAmount,
        })),
        invoiceDiscount,
        extraCost,
      ),
    [lines, invoiceDiscount, extraCost],
  );

  const selectedSupplier = useMemo(
    () => (suppliersQuery.data ?? []).find((s) => s.id === supplierId),
    [suppliersQuery.data, supplierId],
  );

  const buildPayload = (): SavePurchaseInvoiceRequest | null => {
    if (!supplierId) {
      message.warning('Vui lòng chọn Nhà cung cấp ở panel bên phải.');
      return null;
    }
    if (lines.length === 0) {
      message.warning('Vui lòng chọn ít nhất 1 mặt hàng nhập kho.');
      return null;
    }
    if (invoiceDiscount > allocation.subTotal) {
      message.warning('Chiết khấu hóa đơn không được vượt quá Tổng tiền hàng.');
      return null;
    }
    if (paidAmount > allocation.totalAmount) {
      message.warning('Số tiền trả NCC không được lớn hơn Tổng cộng phải trả.');
      return null;
    }

    return {
      supplierId,
      invoiceDate: invoiceDate.toISOString(),
      discount: invoiceDiscount,
      extraCost,
      paidAmount,
      paymentMethod,
      notes: notes.trim() || null,
      items: lines.map((l) => ({
        productId: l.productId,
        quantity: l.quantity,
        unitPrice: l.unitPrice,
        discountAmount: l.discountAmount,
        notes: l.notes.trim() || null,
      })),
    };
  };

  const saveDraftMutation = useMutation({
    mutationFn: (payload: SavePurchaseInvoiceRequest) =>
      isEditing
        ? apiEndpoints.updatePurchaseDraft(id!, payload)
        : apiEndpoints.createPurchaseDraft(payload),
    onSuccess: (detail) => {
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoice-detail', detail.id] });
      message.success(`Đã lưu phiếu tạm ${detail.code}.`);
      navigate('/purchases');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const completeMutation = useMutation({
    mutationFn: (payload: SavePurchaseInvoiceRequest) =>
      isEditing
        ? apiEndpoints.updateAndCompletePurchaseInvoice(id!, payload)
        : apiEndpoints.createAndCompletePurchaseInvoice(payload),
    onSuccess: (detail) => {
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['products'] });
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
      message.success(`Đã hoàn thành nhập hàng ${detail.code} và cập nhật Giá vốn MAC.`);
      navigate('/purchases');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const updateLine = (rowKey: string, patch: Partial<PurchaseEditorLine>) => {
    setLines((prev) => prev.map((l) => (l.rowKey === rowKey ? { ...l, ...patch } : l)));
  };

  const removeLine = (rowKey: string) => {
    setLines((prev) => prev.filter((l) => l.rowKey !== rowKey));
  };

  const columns: ColumnsType<PurchaseEditorLine> = [
    {
      title: 'STT',
      key: 'index',
      width: 48,
      render: (_, __, index) => <span className="text-xs text-slate-500">{index + 1}</span>,
    },
    {
      title: 'Hàng hóa',
      key: 'product',
      render: (_, record) => (
        <div className="min-w-[180px]">
          <div className="flex items-center gap-1.5">
            <span className="font-semibold text-[#0070F4] text-xs">{record.sku}</span>
            <span className="font-medium text-slate-900 text-xs">{record.name}</span>
          </div>
          <div className="text-[11px] text-slate-500 mt-0.5">
            ĐVT: {record.unitName}
            {record.currentStock !== undefined && (
              <> · Tồn hiện tại: <strong className="tabular-nums">{formatQty(record.currentStock)}</strong></>
            )}
          </div>
        </div>
      ),
    },
    {
      title: 'Số lượng',
      key: 'quantity',
      width: 105,
      render: (_, record) => (
        <InputNumber<number>
          size="small"
          min={0.0001}
          precision={4}
          controls={false}
          value={record.quantity}
          onChange={(val) => updateLine(record.rowKey, { quantity: val ?? 1 })}
          className="w-full tabular-nums"
        />
      ),
    },
    {
      title: 'Đơn giá mua',
      key: 'unitPrice',
      width: 125,
      render: (_, record) => (
        <CurrencyInput
          size="small"
          allowDecimal
          precision={4}
          showCurrencySymbol={false}
          value={record.unitPrice}
          onChange={(val) => updateLine(record.rowKey, { unitPrice: val ?? 0 })}
        />
      ),
    },
    {
      title: 'CK dòng (₫)',
      key: 'discountAmount',
      width: 115,
      render: (_, record) => (
        <CurrencyInput
          size="small"
          allowDecimal
          showCurrencySymbol={false}
          value={record.discountAmount}
          onChange={(val) => updateLine(record.rowKey, { discountAmount: val ?? 0 })}
        />
      ),
    },
    {
      title: <div className="text-right">Thành tiền</div>,
      key: 'totalLineAmount',
      width: 120,
      align: 'right',
      render: (_, __, index) => {
        const allocLine = allocation.lines[index];
        return (
          <span className="tabular-nums font-semibold text-slate-900">
            {formatVnd(allocLine?.totalLineAmount ?? 0)}
          </span>
        );
      },
    },
    {
      title: (
        <Tooltip title="Phần chiết khấu hóa đơn (-) hoặc chi phí vận chuyển (+) được phân bổ theo tỷ lệ giá trị dòng">
          <div className="text-right cursor-help whitespace-nowrap">
            Phân bổ <InfoCircleOutlined className="text-slate-400 text-[11px]" />
          </div>
        </Tooltip>
      ),
      key: 'allocatedNetCost',
      width: 120,
      align: 'right',
      render: (_, __, index) => {
        const net = allocation.lines[index]?.allocatedNetCost ?? 0;
        return (
          <span
            className={`tabular-nums text-xs font-medium ${
              net > 0 ? 'text-amber-700' : net < 0 ? 'text-emerald-700' : 'text-slate-400'
            }`}
          >
            {net > 0 ? `+${formatVnd(net)}` : formatVnd(net)}
          </span>
        );
      },
    },
    {
      title: <div className="text-right whitespace-nowrap">Giá nhập thực tế</div>,
      key: 'netUnitCost',
      width: 140,
      align: 'right',
      render: (_, __, index) => {
        const netUnitCost = allocation.lines[index]?.netUnitCost ?? 0;
        return (
          <span className="tabular-nums font-bold text-[#0070F4]">
            {formatUnitPrice(netUnitCost)}
          </span>
        );
      },
    },
    {
      title: '',
      key: 'actions',
      width: 44,
      align: 'center',
      render: (_, record) => (
        <Button
          type="text"
          size="small"
          danger
          icon={<DeleteOutlined />}
          onClick={() => removeLine(record.rowKey)}
          aria-label={`Xóa ${record.sku}`}
        />
      ),
    },
  ];

  const remainingDebt = Math.max(0, allocation.totalAmount - paidAmount);
  const busy = saveDraftMutation.isPending || completeMutation.isPending;

  if (isEditing && draftQuery.isLoading) {
    return (
      <div className="py-16 flex justify-center">
        <Spin size="large" tip="Đang tải dữ liệu phiếu nhập tạm..." />
      </div>
    );
  }

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2.5">
          <Button
            icon={<ArrowLeftOutlined />}
            onClick={() => navigate('/purchases')}
          >
            Danh sách
          </Button>
          <div>
            <h1 className="text-lg font-semibold text-slate-900 m-0">
              {isEditing
                ? `Chỉnh sửa Phiếu nhập tạm (${draftQuery.data?.code ?? ''})`
                : 'Lập Phiếu Nhập Hàng'}
            </h1>
            <p className="text-xs text-slate-500 m-0">
              Phím tắt: <Tag className="mx-0.5 text-[11px]">F3</Tag> Tìm hàng nhanh · Tự động phân bổ chi phí & tính Giá vốn bình quân gia quyền di động (MAC).
            </p>
          </div>
        </div>
      </div>

      <div className="grid grid-cols-1 xl:grid-cols-12 gap-4 items-start">
        {/* Cột trái (68%): Thanh tìm hàng nhanh + Bảng chi tiết mặt hàng */}
        <div className="xl:col-span-8 space-y-3">
          <Card size="small" className="border-slate-200">
            <AutoComplete
              className="w-full"
              value={searchText}
              onChange={setSearchText}
              onSelect={(_, option) => {
                const product = (option as { product: ProductQuickSearchDto }).product;
                if (product) {
                  addProductToGrid(product);
                }
              }}
              options={searchResults.map((p) => ({
                value: `${p.sku} — ${p.name}`,
                product: p,
                label: (
                  <div className="flex items-center justify-between gap-2 py-0.5">
                    <div className="min-w-0">
                      <span className="font-semibold text-[#0070F4] mr-1.5">{p.sku}</span>
                      <span className="text-slate-900 font-medium">{p.name}</span>
                      {p.barcode && (
                        <span className="text-slate-400 text-xs ml-1.5">[{p.barcode}]</span>
                      )}
                    </div>
                    <div className="text-xs text-slate-600 tabular-nums shrink-0">
                      Tồn: <strong>{formatQty(p.currentStock)}</strong> {p.unitName}
                      {p.currentAvgCost !== undefined && (
                        <span className="ml-2 text-slate-500">
                          · Vốn cũ: {formatVnd(p.currentAvgCost)}
                        </span>
                      )}
                    </div>
                  </div>
                ),
              }))}
              notFoundContent={searchingProducts ? 'Đang tìm...' : undefined}
            >
              <Input
                ref={searchInputRef}
                size="large"
                prefix={<SearchOutlined className="text-slate-400" />}
                placeholder="Tìm nhanh hàng hóa theo SKU, Barcode hoặc tên tiếng Việt không dấu (F3)..."
                onPressEnter={() => void handleBarcodeOrEnter()}
              />
            </AutoComplete>
          </Card>

          <div className="bg-white border border-slate-200 rounded-md overflow-x-auto">
            <Table<PurchaseEditorLine>
              size="small"
              rowKey="rowKey"
              pagination={false}
              dataSource={lines}
              columns={columns}
              locale={{
                emptyText:
                  'Chưa có mặt hàng nào. Dùng thanh tìm kiếm phía trên (F3) để thêm hàng nhập kho.',
              }}
            />
          </div>
        </div>

        {/* Cột phải (32%): Nhà cung cấp, Chi phí phân bổ & Thanh toán */}
        <div className="xl:col-span-4 space-y-3">
          <Card size="small" className="border-slate-200 space-y-3">
            <div className="space-y-3">
              <div>
                <div className="flex items-center justify-between mb-1">
                  <label className="text-xs font-semibold text-slate-700">
                    Nhà cung cấp <span className="text-red-500">*</span>
                  </label>
                  {selectedSupplier && (
                    <span className="text-[11px] text-slate-600 tabular-nums">
                      Nợ hiện tại:{' '}
                      <strong className="text-red-600">
                        {formatVnd(selectedSupplier.currentPayable)}
                      </strong>
                    </span>
                  )}
                </div>
                <Select
                  showSearch
                  optionFilterProp="label"
                  className="w-full"
                  placeholder="Chọn nhà cung cấp..."
                  value={supplierId}
                  onChange={setSupplierId}
                  options={(suppliersQuery.data ?? []).map((s) => ({
                    value: s.id,
                    label: `${s.code} — ${s.name}${s.phone ? ` (${s.phone})` : ''}`,
                  }))}
                />
              </div>

              <div>
                <label className="block text-xs font-semibold text-slate-700 mb-1">
                  Ngày chứng từ nhập hàng
                </label>
                <DatePicker
                  showTime
                  format="DD/MM/YYYY HH:mm"
                  className="w-full"
                  value={invoiceDate}
                  onChange={(val) => val && setInvoiceDate(val)}
                />
              </div>

              <Divider className="my-2" />

              <div className="space-y-2 text-xs">
                <div className="flex items-center justify-between">
                  <span className="text-slate-600">
                    Tổng tiền hàng ({lines.length} mặt hàng)
                  </span>
                  <span className="font-semibold text-slate-900 tabular-nums text-sm">
                    {formatVnd(allocation.subTotal)}
                  </span>
                </div>

                <div className="flex items-center justify-between gap-2">
                  <span className="text-slate-600 shrink-0">Chiết khấu phiếu nhập</span>
                  <div className="w-40">
                    <CurrencyInput
                      size="small"
                      allowDecimal
                      value={invoiceDiscount}
                      onChange={(val) => setInvoiceDiscount(val ?? 0)}
                    />
                  </div>
                </div>

                <div className="flex items-center justify-between gap-2">
                  <Tooltip title="Chi phí vận chuyển, bốc xếp... sẽ được phân bổ vào Giá vốn từng mặt hàng theo tỷ lệ giá trị.">
                    <span className="text-slate-600 shrink-0 cursor-help">
                      Chi phí mua hàng <InfoCircleOutlined className="text-slate-400" />
                    </span>
                  </Tooltip>
                  <div className="w-40">
                    <CurrencyInput
                      size="small"
                      allowDecimal
                      value={extraCost}
                      onChange={(val) => setExtraCost(val ?? 0)}
                    />
                  </div>
                </div>

                <div className="flex items-center justify-between pt-2 border-t border-slate-100">
                  <span className="font-semibold text-slate-800 text-sm">Cần trả Nhà cung cấp</span>
                  <span className="font-bold text-lg text-[#0070F4] tabular-nums">
                    {formatVnd(allocation.totalAmount)}
                  </span>
                </div>
              </div>

              <Divider className="my-2" />

              <div className="space-y-2 text-xs">
                <div className="flex items-center justify-between gap-2">
                  <span className="text-slate-600 shrink-0">Tiền đã trả NCC</span>
                  <div className="flex items-center gap-1">
                    <Button
                      size="small"
                      type="link"
                      className="px-1 text-[11px] h-auto"
                      onClick={() => setPaidAmount(allocation.totalAmount)}
                    >
                      Trả đủ
                    </Button>
                    <div className="w-36">
                      <CurrencyInput
                        size="small"
                        allowDecimal
                        value={paidAmount}
                        onChange={(val) => setPaidAmount(val ?? 0)}
                      />
                    </div>
                  </div>
                </div>

                {paidAmount > 0 && (
                  <div className="flex items-center justify-between gap-2">
                    <span className="text-slate-600 shrink-0">Phương thức chi</span>
                    <Select
                      size="small"
                      className="w-40"
                      value={paymentMethod}
                      onChange={setPaymentMethod}
                      options={[
                        { value: 'Cash', label: 'Tiền mặt' },
                        { value: 'BankTransfer', label: 'Chuyển khoản' },
                      ]}
                    />
                  </div>
                )}

                <div className="flex items-center justify-between">
                  <span className="text-slate-600">Ghi nợ NCC sau phiếu</span>
                  <span className="font-semibold tabular-nums text-red-600">
                    {formatVnd(remainingDebt)}
                  </span>
                </div>
              </div>

              <div>
                <label className="block text-xs font-semibold text-slate-700 mb-1">
                  Ghi chú phiếu nhập
                </label>
                <Input.TextArea
                  rows={2}
                  placeholder="Số hóa đơn đỏ NCC, ghi chú vận chuyển..."
                  value={notes}
                  onChange={(e) => setNotes(e.target.value)}
                />
              </div>

              <div className="grid grid-cols-2 gap-2 pt-1">
                <Button
                  icon={<SaveOutlined />}
                  disabled={busy}
                  loading={saveDraftMutation.isPending}
                  onClick={() => {
                    const payload = buildPayload();
                    if (payload) {
                      saveDraftMutation.mutate(payload);
                    }
                  }}
                >
                  Lưu phiếu tạm
                </Button>
                <Button
                  type="primary"
                  icon={<CheckOutlined />}
                  disabled={busy}
                  loading={completeMutation.isPending}
                  onClick={() => {
                    const payload = buildPayload();
                    if (payload) {
                      completeMutation.mutate(payload);
                    }
                  }}
                >
                  Hoàn thành
                </Button>
              </div>
            </div>
          </Card>
        </div>
      </div>
    </div>
  );
}
