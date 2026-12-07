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
import type { PaymentMethod, ReturnableSalesItemDto } from '../../types/api';
import {
  formatDateTime,
  formatQty,
  formatUnitPrice,
  formatVnd,
  roundMoney,
} from '../../utils/formatters';
import { useDebouncedValue } from '../../utils/useDebouncedValue';

interface ReturnGridLine extends ReturnableSalesItemDto {
  returnQty: number;
  lineNotes: string;
}

export function SalesReturnEditorPage() {
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const initialSalesId = searchParams.get('salesInvoiceId') ?? undefined;
  const queryClient = useQueryClient();

  const [selectedSalesId, setSelectedSalesId] = useState<string | undefined>(initialSalesId);
  const [invoiceSearch, setInvoiceSearch] = useState<string>('');
  const debouncedInvoiceSearch = useDebouncedValue(invoiceSearch, 500);
  const [lines, setLines] = useState<ReturnGridLine[]>([]);
  const [returnDate, setReturnDate] = useState<Dayjs>(dayjs());
  const [refundedAmount, setRefundedAmount] = useState<number>(0);
  const [paymentMethod, setPaymentMethod] = useState<PaymentMethod>('Cash');
  const [notes, setNotes] = useState<string>('');

  const completedSalesQuery = useQuery({
    queryKey: ['sales-invoices', 'completed-for-return', debouncedInvoiceSearch.trim()],
    queryFn: () =>
      apiEndpoints.getSalesInvoices({
        status: 'Completed',
        search: debouncedInvoiceSearch.trim() || undefined,
        page: 1,
        pageSize: 50,
      }),
  });

  const returnableQuery = useQuery({
    queryKey: ['sales-returnable', selectedSalesId],
    queryFn: () => apiEndpoints.getReturnableFromSales(selectedSalesId!),
    enabled: Boolean(selectedSalesId),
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
          return acc + roundMoney(item.returnQty * item.netReturnUnitPrice);
        }, 0),
      ),
    [lines],
  );

  useEffect(() => {
    setRefundedAmount((prev) => (prev > totalReturnAmount ? totalReturnAmount : prev));
  }, [totalReturnAmount]);

  const createMutation = useMutation({
    mutationFn: apiEndpoints.createSalesReturn,
    onSuccess: (created) => {
      void message.success(`Đã lập phiếu khách trả hàng ${created.code} (${formatVnd(created.totalAmount)}).`);
      void queryClient.invalidateQueries({ queryKey: ['sales-returns'] });
      void queryClient.invalidateQueries({ queryKey: ['sales-returnable'] });
      void queryClient.invalidateQueries({ queryKey: ['sales-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['sales-invoice-detail'] });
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
      navigate('/returns?tab=sales');
    },
    onError: (err) => {
      void message.error(getApiErrorMessage(err, 'Không thể lập phiếu khách trả hàng.'));
    },
  });

  const handleSubmit = () => {
    const info = returnableQuery.data;
    if (!info) {
      void message.warning('Vui lòng chọn hóa đơn bán hàng gốc.');
      return;
    }

    const activeLines = lines.filter((x) => x.returnQty > 0);
    if (activeLines.length === 0) {
      void message.warning('Vui lòng nhập số lượng trả lại lớn hơn 0 cho ít nhất 1 mặt hàng.');
      return;
    }

    const roundedRefund = roundMoney(refundedAmount);
    if (roundedRefund > totalReturnAmount) {
      void message.warning('Số tiền chi hoàn lại khách không được lớn hơn tổng giá trị hàng trả lại.');
      return;
    }

    createMutation.mutate({
      customerId: info.customerId,
      salesInvoiceId: info.salesInvoiceId,
      returnDate: returnDate.toISOString(),
      refundedAmount: roundedRefund,
      paymentMethod,
      notes: notes.trim() || null,
      items: activeLines.map((line) => ({
        productId: line.productId,
        salesInvoiceItemId: line.salesInvoiceItemId,
        quantity: line.returnQty,
        notes: line.lineNotes.trim() || null,
      })),
    });
  };

  const columns: ColumnsType<ReturnGridLine> = [
    {
      title: 'Mã SKU',
      dataIndex: 'productSku',
      key: 'productSku',
      width: 115,
      render: (sku: string) => <span className="font-semibold text-[#0070F4]">{sku}</span>,
    },
    {
      title: 'Hàng hóa',
      dataIndex: 'productName',
      key: 'productName',
      render: (name: string, r) => (
        <div>
          <div className="font-medium text-slate-900">{name}</div>
          <div className="text-[11px] text-slate-500">
            ĐVT: {r.unitName} · Tồn hiện tại:{' '}
            <span className="tabular-nums font-medium">{formatQty(r.currentStock)}</span>
          </div>
        </div>
      ),
    },
    {
      title: <div className="text-right">Đã bán / Đã trả</div>,
      key: 'sold',
      width: 145,
      align: 'right',
      render: (_: unknown, r) => (
        <span className="tabular-nums text-xs text-slate-600">
          {formatQty(r.soldQuantity)} / {formatQty(r.alreadyReturnedQuantity)}
        </span>
      ),
    },
    {
      title: <div className="text-right">Còn được trả</div>,
      dataIndex: 'remainingQuantity',
      key: 'remainingQuantity',
      width: 110,
      align: 'right',
      render: (v: number) => (
        <Tag color={v > 0 ? 'blue' : 'default'} className="m-0 tabular-nums">
          {formatQty(v)}
        </Tag>
      ),
    },
    {
      title: <div className="text-right">Đơn giá trả lại</div>,
      dataIndex: 'netReturnUnitPrice',
      key: 'netReturnUnitPrice',
      width: 135,
      align: 'right',
      render: (v: number) => <span className="tabular-nums">{formatUnitPrice(v)}</span>,
    },
    {
      title: <div className="text-right">SL trả lần này</div>,
      key: 'returnQty',
      width: 135,
      align: 'right',
      render: (_: unknown, r) => (
        <InputNumber
          size="small"
          min={0}
          max={r.remainingQuantity}
          precision={4}
          disabled={r.remainingQuantity <= 0}
          className="w-full tabular-nums"
          value={r.returnQty}
          onChange={(val) =>
            setLines((prev) =>
              prev.map((item) =>
                item.salesInvoiceItemId === r.salesInvoiceItemId
                  ? { ...item, returnQty: val ?? 0 }
                  : item,
              ),
            )
          }
        />
      ),
    },
    {
      title: <div className="text-right">Thành tiền trả</div>,
      key: 'lineTotal',
      width: 135,
      align: 'right',
      render: (_: unknown, r) => (
        <span className="font-semibold text-slate-900 tabular-nums">
          {formatVnd(roundMoney(r.returnQty * r.netReturnUnitPrice))}
        </span>
      ),
    },
  ];

  const info = returnableQuery.data;

  const salesInvoiceOptions = useMemo(() => {
    const items = completedSalesQuery.data?.items ?? [];
    const options = items.map((inv) => ({
      value: inv.id,
      label: `${inv.code} — ${inv.customerName} (${formatVnd(inv.totalAmount)} · ${formatDateTime(inv.invoiceDate)})`,
    }));
    if (info && !options.some((opt) => opt.value === info.salesInvoiceId)) {
      options.unshift({
        value: info.salesInvoiceId,
        label: `${info.salesInvoiceCode} — ${info.customerName} (${formatDateTime(info.invoiceDate)})`,
      });
    }
    return options;
  }, [completedSalesQuery.data?.items, info]);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2.5">
          <Button icon={<ArrowLeftOutlined />} onClick={() => navigate('/returns?tab=sales')}>
            Quay lại
          </Button>
          <div>
            <h1 className="text-lg font-bold text-slate-900 m-0">Lập Phiếu Khách Trả Hàng (THB)</h1>
            <p className="text-xs text-slate-500 m-0">
              Nhập lại kho theo đúng giá vốn lô bán gốc, giảm công nợ phải thu hoặc chi tiền hoàn lại khách hàng.
            </p>
          </div>
        </div>
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-12 gap-4 items-start">
        <Card className="lg:col-span-8 shadow-sm border-slate-200" size="small">
          <div className="space-y-3">
            <div>
              <div className="text-xs font-semibold text-slate-700 mb-1">
                Chọn Hóa đơn Bán hàng gốc <span className="text-red-500">*</span>
              </div>
              <Select
                showSearch
                className="w-full"
                filterOption={false}
                onSearch={setInvoiceSearch}
                loading={completedSalesQuery.isFetching}
                placeholder="Tìm theo mã hóa đơn (HD-...) hoặc tên/SĐT khách hàng..."
                value={selectedSalesId}
                onChange={(val) => {
                  setSelectedSalesId(val);
                  setInvoiceSearch('');
                }}
                options={salesInvoiceOptions}
              />
            </div>

            {returnableQuery.isLoading && (
              <div className="py-8 flex items-center justify-center gap-2 text-xs text-slate-500">
                <Spin size="small" />
                <span>Đang tải danh sách hàng hóa có thể trả...</span>
              </div>
            )}

            {info && (
              <>
                <Alert
                  type="info"
                  showIcon
                  className="text-xs"
                  message={`Hóa đơn ${info.salesInvoiceCode} · Khách hàng: ${info.customerCode} — ${info.customerName}`}
                  description={`Công nợ phải thu hiện tại của khách: ${formatVnd(
                    info.customerCurrentReceivable,
                  )}`}
                />

                <div className="flex justify-end">
                  <Button
                    size="small"
                    onClick={() =>
                      setLines((prev) =>
                        prev.map((item) => ({
                          ...item,
                          returnQty: item.remainingQuantity,
                        })),
                      )
                    }
                  >
                    Trả toàn bộ số lượng còn lại
                  </Button>
                </div>

                <Table<ReturnGridLine>
                  size="small"
                  rowKey="salesInvoiceItemId"
                  pagination={false}
                  dataSource={lines}
                  columns={columns}
                />
              </>
            )}
          </div>
        </Card>

        <Card className="lg:col-span-4 shadow-sm border-slate-200" size="small" title="Thanh toán hoàn khách">
          <div className="space-y-3 text-xs">
            <div>
              <div className="font-semibold text-slate-700 mb-1">Ngày trả hàng</div>
              <DatePicker
                showTime
                className="w-full"
                format="DD/MM/YYYY HH:mm"
                allowClear={false}
                value={returnDate}
                onChange={(val) => setReturnDate(val ?? dayjs())}
              />
            </div>

            <div className="flex items-center justify-between pt-2 border-t border-slate-200">
              <span className="font-semibold text-slate-700">Tổng giá trị hàng trả</span>
              <span className="text-lg font-bold text-[#0070F4] tabular-nums">
                {formatVnd(totalReturnAmount)}
              </span>
            </div>

            <div>
              <div className="flex items-center justify-between mb-1">
                <span className="font-semibold text-slate-700">Tiền chi hoàn lại khách</span>
                <Button
                  size="small"
                  type="link"
                  className="px-0 h-auto text-[11px]"
                  onClick={() => setRefundedAmount(totalReturnAmount)}
                >
                  Hoàn đủ 100%
                </Button>
              </div>
              <CurrencyInput
                allowDecimal
                min={0}
                value={refundedAmount}
                max={totalReturnAmount}
                onChange={(val) => setRefundedAmount(val ?? 0)}
              />
              <div className="text-[11px] text-slate-500 mt-1">
                Phần còn lại (
                <strong className="tabular-nums">
                  {formatVnd(Math.max(0, roundMoney(totalReturnAmount - refundedAmount)))}
                </strong>
                ) sẽ cấn trừ trực tiếp giảm công nợ khách hàng.
              </div>
            </div>

            <div>
              <div className="font-semibold text-slate-700 mb-1">Phương thức chi hoàn</div>
              <Select
                className="w-full"
                value={paymentMethod}
                onChange={setPaymentMethod}
                options={[
                  { value: 'Cash', label: 'Tiền mặt (sinh Phiếu chi PC-...)' },
                  { value: 'BankTransfer', label: 'Chuyển khoản ngân hàng' },
                ]}
              />
            </div>

            <div>
              <div className="font-semibold text-slate-700 mb-1">Ghi chú</div>
              <Input.TextArea
                rows={3}
                placeholder="Lý do khách trả hàng..."
                value={notes}
                onChange={(e) => setNotes(e.target.value)}
              />
            </div>

            <Divider className="my-2" />

            <Button
              type="primary"
              size="large"
              block
              icon={<CheckOutlined />}
              loading={createMutation.isPending}
              disabled={!info || totalReturnQty <= 0}
              onClick={handleSubmit}
              className="font-semibold bg-[#0070F4] hover:bg-[#0052CC]"
            >
              Hoàn tất Trả hàng
            </Button>
          </div>
        </Card>
      </div>
    </div>
  );
}
