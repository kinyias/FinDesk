import { useEffect, useMemo, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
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
  message,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { ArrowLeftOutlined, CheckOutlined } from '@ant-design/icons';
import dayjs, { type Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { CurrencyInput } from '../../components/CurrencyInput';
import type {
  PaymentMethod,
  ReturnablePurchaseItemDto,
} from '../../types/api';
import {
  formatDateTime,
  formatQty,
  formatUnitPrice,
  formatVnd,
  roundMoney,
} from '../../utils/formatters';
import { useDebouncedValue } from '../../utils/useDebouncedValue';

interface ReturnGridLine extends ReturnablePurchaseItemDto {
  returnQty: number;
  lineNotes: string;
}

export function PurchaseReturnEditorPage() {
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const initialPurchaseId = searchParams.get('purchaseInvoiceId') ?? undefined;
  const queryClient = useQueryClient();

  const [selectedPurchaseId, setSelectedPurchaseId] = useState<string | undefined>(initialPurchaseId);
  const [invoiceSearch, setInvoiceSearch] = useState<string>('');
  const debouncedInvoiceSearch = useDebouncedValue(invoiceSearch, 500);
  const [lines, setLines] = useState<ReturnGridLine[]>([]);
  const [returnDate, setReturnDate] = useState<Dayjs>(dayjs());
  const [refundedAmount, setRefundedAmount] = useState<number>(0);
  const [paymentMethod, setPaymentMethod] = useState<PaymentMethod>('Cash');
  const [notes, setNotes] = useState<string>('');

  const completedPurchasesQuery = useQuery({
    queryKey: ['purchase-invoices', 'completed-for-return', debouncedInvoiceSearch.trim()],
    queryFn: () =>
      apiEndpoints.getPurchaseInvoices({
        status: 'Completed',
        search: debouncedInvoiceSearch.trim() || undefined,
        page: 1,
        pageSize: 50,
      }),
  });

  const returnableQuery = useQuery({
    queryKey: ['purchase-returnable', selectedPurchaseId],
    queryFn: () => apiEndpoints.getReturnableFromPurchase(selectedPurchaseId!),
    enabled: Boolean(selectedPurchaseId),
  });

  useEffect(() => {
    const info = returnableQuery.data;
    if (!info) {
      setLines([]);
      return;
    }
    setLines(
      info.items.map((item) => ({
        ...item,
        returnQty: 0,
        lineNotes: '',
      })),
    );
    setRefundedAmount(0);
  }, [returnableQuery.data]);

  const totalReturnQty = useMemo(
    () => lines.reduce((acc, item) => acc + (item.returnQty > 0 ? item.returnQty : 0), 0),
    [lines],
  );

  const totalReturnAmount = useMemo(
    () =>
      roundMoney(
        lines.reduce((acc, item) => {
          if (item.returnQty <= 0) {
            return acc;
          }
          const cost = item.netUnitCost ?? 0;
          return acc + roundMoney(item.returnQty * cost);
        }, 0),
      ),
    [lines],
  );

  useEffect(() => {
    setRefundedAmount((prev) => (prev > totalReturnAmount ? totalReturnAmount : prev));
  }, [totalReturnAmount]);

  const createMutation = useMutation({
    mutationFn: apiEndpoints.createPurchaseReturn,
    onSuccess: (created) => {
      void queryClient.invalidateQueries({ queryKey: ['purchase-returns'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-returnable'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoice-detail'] });
      void queryClient.invalidateQueries({ queryKey: ['products'] });
      void queryClient.invalidateQueries({ queryKey: ['products-quick-search'] });
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
      void queryClient.invalidateQueries({ queryKey: ['open-debt-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['debt-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['partner-debt-ledger'] });
      void queryClient.invalidateQueries({ queryKey: ['inventory-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['product-stock-card'] });
      void queryClient.invalidateQueries({ queryKey: ['profit-report'] });
      void queryClient.invalidateQueries({ queryKey: ['dashboard-overview'] });
      message.success(`Đã lập phiếu trả hàng nhập ${created.code}.`);
      navigate('/returns?tab=purchases');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const handleSubmit = () => {
    const info = returnableQuery.data;
    if (!info) {
      message.warning('Vui lòng chọn Phiếu nhập hàng gốc cần xuất trả.');
      return;
    }

    const activeItems = lines.filter((l) => l.returnQty > 0);
    if (activeItems.length === 0) {
      message.warning('Vui lòng nhập Số lượng trả > 0 cho ít nhất 1 mặt hàng.');
      return;
    }

    const roundedRefund = roundMoney(refundedAmount);
    if (roundedRefund > totalReturnAmount) {
      message.warning('Số tiền NCC hoàn lại không được lớn hơn tổng giá trị hàng trả lại.');
      return;
    }

    createMutation.mutate({
      supplierId: info.supplierId,
      purchaseInvoiceId: info.purchaseInvoiceId,
      returnDate: returnDate.toISOString(),
      refundedAmount: roundedRefund,
      paymentMethod,
      notes: notes.trim() || null,
      items: activeItems.map((l) => ({
        productId: l.productId,
        purchaseInvoiceItemId: l.purchaseInvoiceItemId,
        quantity: l.returnQty,
        returnUnitCost: l.netUnitCost ?? 0,
        notes: l.lineNotes.trim() || null,
      })),
    });
  };

  const columns: ColumnsType<ReturnGridLine> = [
    {
      title: 'Hàng hóa',
      key: 'product',
      render: (_, record) => (
        <div>
          <span className="font-semibold text-[#0070F4] mr-1.5">{record.productSku}</span>
          <span className="font-medium text-slate-900">{record.productName}</span>
          <div className="text-[11px] text-slate-500">
            ĐVT: {record.unitName} · Tồn hiện tại:{' '}
            <strong className="tabular-nums">{formatQty(record.currentStock)}</strong>
          </div>
        </div>
      ),
    },
    {
      title: <div className="text-right">Đã nhập</div>,
      dataIndex: 'purchasedQuantity',
      key: 'purchasedQuantity',
      width: 90,
      align: 'right',
      render: (v: number) => <span className="tabular-nums">{formatQty(v)}</span>,
    },
    {
      title: <div className="text-right">Còn trả được</div>,
      dataIndex: 'remainingQuantity',
      key: 'remainingQuantity',
      width: 105,
      align: 'right',
      render: (v: number) => (
        <Tag color={v > 0 ? 'blue' : 'default'} className="m-0 tabular-nums">
          {formatQty(v)}
        </Tag>
      ),
    },
    {
      title: <div className="text-right whitespace-nowrap">Giá vốn lô gốc</div>,
      dataIndex: 'netUnitCost',
      key: 'netUnitCost',
      width: 130,
      align: 'right',
      render: (v?: number | null) => (
        <span className="tabular-nums font-medium text-slate-800">{formatUnitPrice(v)}</span>
      ),
    },
    {
      title: 'Số lượng trả',
      key: 'returnQty',
      width: 130,
      render: (_, record) => (
        <InputNumber<number>
          size="small"
          min={0}
          max={record.remainingQuantity}
          precision={4}
          controls={false}
          disabled={record.remainingQuantity <= 0}
          value={record.returnQty}
          onChange={(val) =>
            setLines((prev) =>
              prev.map((l) =>
                l.purchaseInvoiceItemId === record.purchaseInvoiceItemId
                  ? { ...l, returnQty: val ?? 0 }
                  : l,
              ),
            )
          }
          className="w-full tabular-nums"
        />
      ),
    },
    {
      title: <div className="text-right">Thành tiền trả</div>,
      key: 'lineTotal',
      width: 130,
      align: 'right',
      render: (_, record) => {
        const lineAmt = roundMoney((record.returnQty || 0) * (record.netUnitCost ?? 0));
        return (
          <span className="tabular-nums font-semibold text-[#0070F4]">
            {formatVnd(lineAmt)}
          </span>
        );
      },
    },
  ];

  const info = returnableQuery.data;
  const debtReduction = Math.max(0, roundMoney(totalReturnAmount - refundedAmount));

  const purchaseInvoiceOptions = useMemo(() => {
    const items = completedPurchasesQuery.data?.items ?? [];
    const options = items.map((p) => ({
      value: p.id,
      label: `${p.code} — ${p.supplierName} (${formatDateTime(p.invoiceDate)})`,
    }));
    if (info && !options.some((opt) => opt.value === info.purchaseInvoiceId)) {
      options.unshift({
        value: info.purchaseInvoiceId,
        label: `${info.purchaseInvoiceCode} — ${info.supplierName} (${formatDateTime(info.invoiceDate)})`,
      });
    }
    return options;
  }, [completedPurchasesQuery.data?.items, info]);

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2.5">
          <Button icon={<ArrowLeftOutlined />} onClick={() => navigate('/returns?tab=purchases')}>
            Danh sách
          </Button>
          <div>
            <h1 className="text-lg font-semibold text-slate-900 m-0">
              Lập Phiếu Trả Hàng Nhập
            </h1>
            <p className="text-xs text-slate-500 m-0">
              Xuất trả kho theo đúng giá vốn nhập thực tế của phiếu nhập gốc và giảm trừ công nợ NCC / thu tiền hoàn.
            </p>
          </div>
        </div>
      </div>

      <div className="grid grid-cols-1 xl:grid-cols-12 gap-4 items-start">
        <div className="xl:col-span-8 space-y-3">
          <Card size="small" className="border-slate-200">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <div className="flex-1 min-w-[260px]">
                <label className="block text-xs font-semibold text-slate-700 mb-1">
                  Chọn Phiếu nhập hàng gốc đã Hoàn thành <span className="text-red-500">*</span>
                </label>
                <Select
                  showSearch
                  filterOption={false}
                  onSearch={setInvoiceSearch}
                  loading={completedPurchasesQuery.isFetching}
                  className="w-full"
                  placeholder="Tìm theo mã phiếu nhập (PN-...) hoặc tên NCC..."
                  value={selectedPurchaseId}
                  onChange={(val) => {
                    setSelectedPurchaseId(val);
                    setInvoiceSearch('');
                  }}
                  options={purchaseInvoiceOptions}
                />
              </div>

              {info && (
                <Button
                  size="small"
                  onClick={() =>
                    setLines((prev) =>
                      prev.map((l) => ({
                        ...l,
                        returnQty: Math.min(l.remainingQuantity, Math.max(0, l.currentStock)),
                      })),
                    )
                  }
                >
                  Điền tối đa theo tồn
                </Button>
              )}
            </div>
          </Card>

          {returnableQuery.isLoading ? (
            <div className="py-12 flex justify-center bg-white border border-slate-200 rounded-md">
              <Spin tip="Đang tải danh sách hàng hóa của phiếu nhập..." />
            </div>
          ) : (
            <div className="bg-white border border-slate-200 rounded-md overflow-x-auto">
              <Table<ReturnGridLine>
                size="small"
                rowKey="purchaseInvoiceItemId"
                pagination={false}
                dataSource={lines}
                columns={columns}
                locale={{
                  emptyText: 'Vui lòng chọn Phiếu nhập hàng gốc ở phía trên để chọn số lượng trả.',
                }}
              />
            </div>
          )}
        </div>

        <div className="xl:col-span-4">
          <Card size="small" className="border-slate-200 space-y-3">
            {info ? (
              <div className="bg-slate-50 border border-slate-200 rounded p-2.5 text-xs space-y-1">
                <div className="font-semibold text-slate-900">
                  {info.supplierCode} — {info.supplierName}
                </div>
                <div className="text-slate-600">
                  Phiếu gốc: <strong>{info.purchaseInvoiceCode}</strong> ({formatDateTime(info.invoiceDate)})
                </div>
                <div className="text-slate-600 tabular-nums">
                  Nợ phải trả NCC hiện tại:{' '}
                  <strong className="text-red-600">{formatVnd(info.supplierCurrentPayable)}</strong>
                </div>
              </div>
            ) : (
              <Alert
                type="info"
                showIcon
                className="text-xs"
                message="Chọn phiếu nhập gốc để nạp thông tin nhà cung cấp và đơn giá gốc."
              />
            )}

            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                Ngày trả hàng nhập
              </label>
              <DatePicker
                showTime
                format="DD/MM/YYYY HH:mm"
                className="w-full"
                value={returnDate}
                onChange={(val) => val && setReturnDate(val)}
              />
            </div>

            <Divider className="my-2" />

            <div className="space-y-2 text-xs">
              <div className="flex items-center justify-between">
                <span className="font-semibold text-slate-800 text-sm">Tổng tiền trả NCC</span>
                <span className="font-bold text-lg text-[#0070F4] tabular-nums">
                  {formatVnd(totalReturnAmount)}
                </span>
              </div>

              <div className="flex items-center justify-between gap-2">
                <span className="text-slate-600 shrink-0">Tiền NCC hoàn lại</span>
                <div className="flex items-center gap-1">
                  <Button
                    size="small"
                    type="link"
                    className="px-1 text-[11px] h-auto"
                    onClick={() => setRefundedAmount(totalReturnAmount)}
                  >
                    Hoàn đủ
                  </Button>
                  <div className="w-36">
                    <CurrencyInput
                      size="small"
                      allowDecimal
                      min={0}
                      max={totalReturnAmount}
                      value={refundedAmount}
                      onChange={(val) => setRefundedAmount(val ?? 0)}
                    />
                  </div>
                </div>
              </div>

              {refundedAmount > 0 && (
                <div className="flex items-center justify-between gap-2">
                  <span className="text-slate-600 shrink-0">Phương thức thu hoàn</span>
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
                <span className="text-slate-600">Giảm trừ nợ NCC</span>
                <span className="font-semibold tabular-nums text-emerald-700">
                  {formatVnd(debtReduction)}
                </span>
              </div>
            </div>

            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                Lý do / Ghi chú trả hàng
              </label>
              <Input.TextArea
                rows={2}
                placeholder="Hàng lỗi, sai quy cách, hết hạn..."
                value={notes}
                onChange={(e) => setNotes(e.target.value)}
              />
            </div>

            <Button
              type="primary"
              block
              icon={<CheckOutlined />}
              loading={createMutation.isPending}
              disabled={!info || totalReturnQty <= 0}
              onClick={handleSubmit}
            >
              Xác nhận Trả hàng nhập
            </Button>
          </Card>
        </div>
      </div>
    </div>
  );
}
