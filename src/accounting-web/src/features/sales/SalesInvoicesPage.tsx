import { useEffect, useMemo, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  Button,
  DatePicker,
  Descriptions,
  Dropdown,
  Input,
  Modal,
  Popconfirm,
  Radio,
  Select,
  Space,
  Spin,
  Table,
  Tabs,
  Tag,
  Tooltip,
  message,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  CheckCircleOutlined,
  DeleteOutlined,
  DownOutlined,
  EditOutlined,
  EyeOutlined,
  FileTextOutlined,
  PrinterOutlined,
  RollbackOutlined,
  StopOutlined,
} from '@ant-design/icons';
import type { Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { CurrencyInput } from '../../components/CurrencyInput';
import {
  CompactDataTable,
  renderMoneyCell,
  renderQtyCell,
} from '../../components/layout/CompactDataTable';
import { ManagementPageShell } from '../../components/layout/ManagementPageShell';
import { TableToolbar, type ColumnOption } from '../../components/layout/TableToolbar';
import { DualPrintPreviewModal } from '../../print-templates/DualPrintPreviewModal';
import { dispatchDualPrint, dispatchSinglePrint } from '../../print-templates/printDispatcher';
import { useAuthStore } from '../../stores/useAuthStore';
import { usePosStore } from '../../stores/usePosStore';
import type {
  InvoiceStatus,
  PaymentMethod,
  SalesInvoiceDetailDto,
  SalesInvoiceItemDetailDto,
  SalesInvoicePaymentVoucherDto,
  SalesInvoiceSummaryDto,
} from '../../types/api';
import {
  formatDateTime,
  formatLockDateVn,
  formatQty,
  formatUnitPrice,
  formatVnd,
  isDateInLockedPeriod,
} from '../../utils/formatters';

function renderStatusTag(status: InvoiceStatus) {
  if (status === 'Completed') {
    return <Tag color="green" className="m-0">Hoàn thành</Tag>;
  }
  if (status === 'Cancelled') {
    return <Tag color="default" className="m-0">Đã hủy</Tag>;
  }
  return <Tag color="blue" className="m-0">Phiếu tạm</Tag>;
}

function ExpandedSalesRow({
  invoiceId,
  canViewCost,
  canCancel,
  currentLockDate,
  onOpenDraftInPos,
  onQuickCompleteDraft,
  onDeleteInvoice,
  onReturnSales,
  onRequestCancel,
  onRequestEditCustomerInfo,
  onPrintDirect,
  onOpenPrintPreview,
  completing,
  deleting,
}: {
  invoiceId: string;
  canViewCost: boolean;
  canCancel: boolean;
  currentLockDate?: string | null;
  onOpenDraftInPos: (detail: SalesInvoiceDetailDto) => void;
  onQuickCompleteDraft: (detail: SalesInvoiceDetailDto) => void;
  onDeleteInvoice: (id: string) => void;
  onReturnSales: (id: string) => void;
  onRequestCancel: (detail: SalesInvoiceDetailDto) => void;
  onRequestEditCustomerInfo: (detail: SalesInvoiceDetailDto) => void;
  onPrintDirect: (
    detail: SalesInvoiceDetailDto,
    mode: 'delivery' | 'invoice' | 'both',
    options?: { forcePreview?: boolean },
  ) => void;
  onOpenPrintPreview: (detail: SalesInvoiceDetailDto, mode: 'delivery' | 'invoice') => void;
  completing: boolean;
  deleting: boolean;
}) {
  const detailQuery = useQuery({
    queryKey: ['sales-invoice-detail', invoiceId],
    queryFn: () => apiEndpoints.getSalesInvoiceById(invoiceId),
  });

  if (detailQuery.isLoading) {
    return (
      <div className="py-4 flex items-center justify-center gap-2 text-xs text-slate-500">
        <Spin size="small" />
        <span>Đang tải chi tiết hóa đơn...</span>
      </div>
    );
  }

  const detail = detailQuery.data;
  if (!detail) {
    return <div className="text-xs text-slate-500">Không tải được chi tiết hóa đơn bán hàng.</div>;
  }

  const itemColumns: ColumnsType<SalesInvoiceItemDetailDto> = [
    {
      title: 'Mã hàng',
      dataIndex: 'productSku',
      key: 'productSku',
      width: 115,
      render: (sku: string) => <span className="font-semibold text-[#0070F4]">{sku}</span>,
    },
    {
      title: 'Tên hàng hóa',
      dataIndex: 'productName',
      key: 'productName',
      render: (name: string, r) => (
        <div>
          <div className="font-medium text-slate-900">{name}</div>
          {(r.specification || r.notes) && (
            <div className="text-[11px] text-slate-500">
              {r.specification ? `Quy cách: ${r.specification}` : ''}
              {r.specification && r.notes ? ' · ' : ''}
              {r.notes ?? ''}
            </div>
          )}
        </div>
      ),
    },
    {
      title: 'ĐVT',
      dataIndex: 'unitName',
      key: 'unitName',
      width: 75,
    },
    {
      title: <div className="text-right">SL</div>,
      dataIndex: 'quantity',
      key: 'quantity',
      width: 85,
      align: 'right',
      render: (v: number) => renderQtyCell(v),
    },
    {
      title: <div className="text-right">Đơn giá bán</div>,
      dataIndex: 'unitPrice',
      key: 'unitPrice',
      width: 120,
      align: 'right',
      render: (v: number) => <span className="tabular-nums">{formatUnitPrice(v)}</span>,
    },
    {
      title: <div className="text-right">Giảm giá</div>,
      dataIndex: 'discountAmount',
      key: 'discountAmount',
      width: 105,
      align: 'right',
      render: (v: number) => renderMoneyCell(v, { muted: v === 0 }),
    },
    {
      title: <div className="text-right">Thành tiền</div>,
      dataIndex: 'totalLineAmount',
      key: 'totalLineAmount',
      width: 125,
      align: 'right',
      render: (v: number) => renderMoneyCell(v, { strong: true }),
    },
    ...(canViewCost
      ? ([
          {
            title: <div className="text-right">Giá vốn xuất</div>,
            dataIndex: 'unitCostSnapshot',
            key: 'unitCostSnapshot',
            width: 115,
            align: 'right' as const,
            render: (v?: number | null) =>
              v === undefined || v === null ? (
                <span className="text-slate-400">—</span>
              ) : (
                <span className="tabular-nums text-slate-600">{formatUnitPrice(v)}</span>
              ),
          },
          {
            title: <div className="text-right">Lợi nhuận</div>,
            dataIndex: 'profit',
            key: 'profit',
            width: 120,
            align: 'right' as const,
            render: (v?: number | null) =>
              v === undefined || v === null ? (
                <span className="text-slate-400">—</span>
              ) : (
                <span
                  className={`tabular-nums font-medium ${
                    v >= 0 ? 'text-emerald-700' : 'text-red-600'
                  }`}
                >
                  {formatVnd(v)}
                </span>
              ),
          },
        ] satisfies ColumnsType<SalesInvoiceItemDetailDto>)
      : []),
  ];

  const voucherColumns: ColumnsType<SalesInvoicePaymentVoucherDto> = [
    {
      title: 'Mã phiếu thu',
      dataIndex: 'code',
      key: 'code',
      width: 145,
      render: (c: string) => <span className="font-semibold text-[#0070F4]">{c}</span>,
    },
    {
      title: 'Ngày thu',
      dataIndex: 'voucherDate',
      key: 'voucherDate',
      width: 150,
      render: (d: string) => <span className="tabular-nums text-xs">{formatDateTime(d)}</span>,
    },
    {
      title: 'Phương thức',
      dataIndex: 'paymentMethodLabel',
      key: 'paymentMethodLabel',
      width: 130,
    },
    {
      title: <div className="text-right">Số tiền thu</div>,
      dataIndex: 'amount',
      key: 'amount',
      width: 130,
      align: 'right',
      render: (v: number) => renderMoneyCell(v, { strong: true }),
    },
    {
      title: 'Trạng thái',
      dataIndex: 'status',
      key: 'status',
      width: 110,
      render: (s: InvoiceStatus) =>
        s === 'Cancelled' ? (
          <Tag color="default" className="m-0">Đã hủy</Tag>
        ) : (
          <Tag color="green" className="m-0">Hoàn thành</Tag>
        ),
    },
    {
      title: 'Diễn giải',
      dataIndex: 'description',
      key: 'description',
      render: (desc: string | null) => <span className="text-xs text-slate-600">{desc || '—'}</span>,
    },
  ];

  const returnCredit = detail.returnCreditAmount ?? 0;
  const invoiceRemaining = Math.max(0, detail.totalAmount - detail.paidAmount - returnCredit);

  return (
    <div className="bg-slate-50/90 border border-slate-200 rounded p-3 space-y-3">
      <div className="flex flex-wrap items-center justify-between gap-2 pb-2 border-b border-slate-200">
        <div className="flex flex-wrap items-center gap-2 text-xs text-slate-600">
          {renderStatusTag(detail.status)}
          <span>
            Người lập: <strong className="text-slate-800">{detail.createdBy}</strong>
          </span>
          <span>·</span>
          <span>
            Nợ cũ: <strong className="tabular-nums">{formatVnd(detail.oldDebt)}</strong>
          </span>
          <span>→</span>
          <span>
            Tổng nợ mới:{' '}
            <strong
              className={`tabular-nums ${
                detail.newDebt > 0 ? 'text-red-600' : 'text-emerald-700'
              }`}
            >
              {formatVnd(detail.newDebt)}
            </strong>
          </span>
          {detail.cancelReason && (
            <Tag color="red" className="m-0">
              Lý do hủy: {detail.cancelReason}
            </Tag>
          )}
        </div>

        <Space size={6} wrap>
          {(detail.status === 'Draft' || detail.status === 'Completed') && (
            <>
              <Button
                size="small"
                icon={<FileTextOutlined />}
                onClick={() => onPrintDirect(detail, 'delivery')}
              >
                In Phiếu giao (Alt+1)
              </Button>
              <Button
                size="small"
                type="primary"
                ghost
                icon={<PrinterOutlined />}
                onClick={() => onPrintDirect(detail, 'invoice')}
              >
                In Hóa đơn bán hàng (Alt+2)
              </Button>
              <Dropdown.Button
                size="small"
                type="primary"
                icon={<DownOutlined />}
                onClick={() => onPrintDirect(detail, 'both')}
                menu={{
                  items: [
                    {
                      key: 'preview-both',
                      icon: <EyeOutlined />,
                      label: 'Xem trước / Lưu PDF',
                    },
                    {
                      key: 'preview-delivery',
                      icon: <FileTextOutlined />,
                      label: 'Xem trước / Lưu PDF — Phiếu giao hàng',
                    },
                    {
                      key: 'preview-invoice',
                      icon: <PrinterOutlined />,
                      label: 'Xem trước / Lưu PDF — Hóa đơn bán hàng',
                    },
                  ],
                  onClick: ({ key }) => {
                    if (key === 'preview-delivery') {
                      onPrintDirect(detail, 'delivery', { forcePreview: true });
                    } else if (key === 'preview-invoice') {
                      onPrintDirect(detail, 'invoice', { forcePreview: true });
                    } else {
                      onPrintDirect(detail, 'both', { forcePreview: true });
                    }
                  },
                }}
              >
                <PrinterOutlined /> In 2 mẫu
              </Dropdown.Button>
              <Button
                size="small"
                icon={<EyeOutlined />}
                onClick={() => onOpenPrintPreview(detail, 'invoice')}
              >
                Xem mẫu
              </Button>
            </>
          )}

          {detail.status === 'Draft' && (
            <>
              <Button
                size="small"
                icon={<EditOutlined />}
                onClick={() => onOpenDraftInPos(detail)}
              >
                Mở trên POS
              </Button>
              <Button
                size="small"
                type="primary"
                icon={<CheckCircleOutlined />}
                loading={completing}
                onClick={() => onQuickCompleteDraft(detail)}
              >
                Chốt & Thu tiền
              </Button>
              <Popconfirm
                title="Xóa phiếu tạm này?"
                description="Hoàn tồn kho, tính lại giá vốn MAC và đảo công nợ khách hàng đã ghi nhận."
                onConfirm={() => onDeleteInvoice(detail.id)}
                okText="Xóa"
                cancelText="Đóng"
                disabled={isDateInLockedPeriod(detail.invoiceDate, currentLockDate)}
              >
                <Tooltip
                  title={
                    isDateInLockedPeriod(detail.invoiceDate, currentLockDate)
                      ? `Đã khóa sổ đến hết ngày ${formatLockDateVn(currentLockDate)}`
                      : undefined
                  }
                >
                  <Button
                    size="small"
                    danger
                    icon={<DeleteOutlined />}
                    loading={deleting}
                    disabled={isDateInLockedPeriod(detail.invoiceDate, currentLockDate)}
                  >
                    Xóa tạm
                  </Button>
                </Tooltip>
              </Popconfirm>
            </>
          )}

          {detail.status === 'Completed' && (
            <>
              <Button
                size="small"
                icon={<RollbackOutlined />}
                onClick={() => onReturnSales(detail.id)}
              >
                Khách trả hàng
              </Button>
              {canCancel && (
                <>
                  <Button
                    size="small"
                    icon={<EditOutlined />}
                    onClick={() => onRequestEditCustomerInfo(detail)}
                  >
                    Sửa KH / giao hàng
                  </Button>
                  <Button
                    size="small"
                    danger
                    icon={<StopOutlined />}
                    onClick={() => onRequestCancel(detail)}
                  >
                    Hủy phiếu
                  </Button>
                  <Popconfirm
                    title={`Xóa hóa đơn ${detail.code}?`}
                    description="Hoàn tồn kho, tính lại giá vốn MAC, đảo công nợ và xóa phiếu thu gắn trực tiếp (nếu chưa khóa sổ)."
                    okText="Xóa hóa đơn"
                    cancelText="Đóng"
                    okButtonProps={{ danger: true }}
                    onConfirm={() => onDeleteInvoice(detail.id)}
                    disabled={isDateInLockedPeriod(detail.invoiceDate, currentLockDate)}
                  >
                    <Tooltip
                      title={
                        isDateInLockedPeriod(detail.invoiceDate, currentLockDate)
                          ? `Đã khóa sổ đến hết ngày ${formatLockDateVn(currentLockDate)}`
                          : undefined
                      }
                    >
                      <Button
                        size="small"
                        danger
                        icon={<DeleteOutlined />}
                        loading={deleting}
                        disabled={isDateInLockedPeriod(detail.invoiceDate, currentLockDate)}
                      >
                        Xóa
                      </Button>
                    </Tooltip>
                  </Popconfirm>
                </>
              )}
            </>
          )}

          {detail.status === 'Cancelled' && canCancel && (
            <Popconfirm
              title={`Xóa hóa đơn đã hủy ${detail.code}?`}
              description="Xóa bỏ hẳn chứng từ và các bút toán sổ kho/công nợ liên quan (nếu chưa khóa sổ)."
              okText="Xóa hóa đơn"
              cancelText="Đóng"
              okButtonProps={{ danger: true }}
              onConfirm={() => onDeleteInvoice(detail.id)}
              disabled={isDateInLockedPeriod(detail.invoiceDate, currentLockDate)}
            >
              <Tooltip
                title={
                  isDateInLockedPeriod(detail.invoiceDate, currentLockDate)
                    ? `Đã khóa sổ đến hết ngày ${formatLockDateVn(currentLockDate)}`
                    : undefined
                }
              >
                <Button
                  size="small"
                  danger
                  icon={<DeleteOutlined />}
                  loading={deleting}
                  disabled={isDateInLockedPeriod(detail.invoiceDate, currentLockDate)}
                >
                  Xóa
                </Button>
              </Tooltip>
            </Popconfirm>
          )}
        </Space>
      </div>

      <Descriptions size="small" column={{ xs: 1, sm: 2, lg: 4 }} className="bg-white p-2 rounded border border-slate-200">
        <Descriptions.Item label="Khách hàng">
          {detail.customerCode} — {detail.customerName}
        </Descriptions.Item>
        <Descriptions.Item label="Ngày bán">{formatDateTime(detail.invoiceDate)}</Descriptions.Item>
        <Descriptions.Item label="Khách cần trả">
          <strong className="text-[#0070F4] tabular-nums">{formatVnd(detail.totalAmount)}</strong>
        </Descriptions.Item>
        <Descriptions.Item label="Đã thu / Còn nợ">
          <span className="tabular-nums">
            {formatVnd(detail.paidAmount)} /{' '}
            <strong className={invoiceRemaining > 0 ? 'text-amber-700' : 'text-emerald-700'}>
              {formatVnd(invoiceRemaining)}
            </strong>
            {returnCredit > 0 && (
              <span className="text-xs text-slate-500 ml-1">
                · Trừ trả hàng: {formatVnd(returnCredit)}
              </span>
            )}
          </span>
        </Descriptions.Item>
        {(detail.recipientName || detail.deliveryPhone || detail.deliveryAddress) && (
          <Descriptions.Item label="Giao hàng" span={4}>
            {[detail.recipientName, detail.deliveryPhone, detail.deliveryAddress]
              .filter(Boolean)
              .join(' · ')}
          </Descriptions.Item>
        )}
        {detail.notes && (
          <Descriptions.Item label="Ghi chú" span={4}>
            {detail.notes}
          </Descriptions.Item>
        )}
      </Descriptions>

      <Tabs
        size="small"
        items={[
          {
            key: 'items',
            label: `Chi tiết hàng hóa (${detail.items.length})`,
            children: (
              <Table<SalesInvoiceItemDetailDto>
                size="small"
                rowKey="id"
                pagination={false}
                dataSource={detail.items}
                columns={itemColumns}
                className="bg-white border border-slate-200 rounded"
              />
            ),
          },
          {
            key: 'vouchers',
            label: `Lịch sử thu tiền (${detail.paymentVouchers.length})`,
            children: (
              <Table<SalesInvoicePaymentVoucherDto>
                size="small"
                rowKey="id"
                pagination={false}
                dataSource={detail.paymentVouchers}
                columns={voucherColumns}
                locale={{ emptyText: 'Hóa đơn chưa ghi nhận phiếu thu tiền mặt/chuyển khoản.' }}
                className="bg-white border border-slate-200 rounded"
              />
            ),
          },
        ]}
      />
    </div>
  );
}

export function SalesInvoicesPage() {
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const queryClient = useQueryClient();

  const user = useAuthStore((s) => s.user);
  const canViewCost = Boolean(user?.canViewCostAndProfit);
  const canCancel = user?.role === 'Admin' || user?.role === 'Accountant';
  const loadDraftIntoTab = usePosStore((s) => s.loadDraftIntoTab);

  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs] | null>(null);
  const [customerId, setCustomerId] = useState<string | undefined>(undefined);
  const [statusFilter, setStatusFilter] = useState<InvoiceStatus | undefined>(undefined);
  const [search, setSearch] = useState(() => searchParams.get('search') ?? '');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [visibleColumns, setVisibleColumns] = useState<string[]>([
    'code',
    'invoiceDate',
    'customerName',
    'totalQuantity',
    'totalAmount',
    'paidAmount',
    'remainingDebt',
    'profit',
    'status',
  ]);

  const [cancelTarget, setCancelTarget] = useState<SalesInvoiceDetailDto | null>(null);
  const [cancelReason, setCancelReason] = useState('');

  const [editCustomerTarget, setEditCustomerTarget] = useState<SalesInvoiceDetailDto | null>(null);
  const [editCustomerId, setEditCustomerId] = useState<string>('');
  const [editRecipientName, setEditRecipientName] = useState<string>('');
  const [editDeliveryPhone, setEditDeliveryPhone] = useState<string>('');
  const [editDeliveryAddress, setEditDeliveryAddress] = useState<string>('');
  const [editCustomerReason, setEditCustomerReason] = useState<string>('');

  const [completeTarget, setCompleteTarget] = useState<SalesInvoiceDetailDto | null>(null);
  const [completePaidAmount, setCompletePaidAmount] = useState<number>(0);
  const [completeMethod, setCompleteMethod] = useState<PaymentMethod>('Cash');

  const [expandedRowKeys, setExpandedRowKeys] = useState<React.Key[]>([]);

  const [printPreview, setPrintPreview] = useState<{
    detail: SalesInvoiceDetailDto;
    mode: 'delivery' | 'invoice';
  } | null>(null);

  const settingsQuery = useQuery({
    queryKey: ['system-settings'],
    queryFn: apiEndpoints.getSystemSettings,
    staleTime: 60_000,
  });

  const handlePrintDirect = (
    detail: SalesInvoiceDetailDto,
    mode: 'delivery' | 'invoice' | 'both',
    options?: { forcePreview?: boolean },
  ) => {
    if (mode === 'both') {
      void dispatchDualPrint(detail, 'both', {
        settings: settingsQuery.data,
        forcePreview: options?.forcePreview,
      }).then((outcomes) => {
        const failed = outcomes.filter((o) => !o.success);
        if (failed.length > 0) {
          void message.warning(failed.map((f) => f.message).join(' | '));
        } else {
          const uniqueMsgs = Array.from(new Set(outcomes.map((o) => o.message)));
          void message.success(uniqueMsgs.join(' | '));
        }
      });
    } else {
      void dispatchSinglePrint(detail, mode, {
        settings: settingsQuery.data,
        forcePreview: options?.forcePreview,
      }).then((outcome) => {
        if (outcome.success) {
          void message.success(outcome.message);
        } else {
          void message.warning(outcome.message);
        }
      });
    }
  };

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (!e.altKey) return;
      const isAlt1 = e.key === '1' || e.code === 'Digit1';
      const isAlt2 = e.key === '2' || e.code === 'Digit2';
      if (!isAlt1 && !isAlt2) return;

      const targetId =
        printPreview?.detail.id ??
        (expandedRowKeys.length > 0 ? String(expandedRowKeys[expandedRowKeys.length - 1]) : null);
      if (!targetId) return;

      e.preventDefault();
      const mode: 'delivery' | 'invoice' = isAlt1 ? 'delivery' : 'invoice';
      const cachedDetail = queryClient.getQueryData<SalesInvoiceDetailDto>([
        'sales-invoice-detail',
        targetId,
      ]);
      if (cachedDetail) {
        if (cachedDetail.status === 'Completed') {
          handlePrintDirect(cachedDetail, mode);
        }
      } else {
        void apiEndpoints.getSalesInvoiceById(targetId).then((fetched) => {
          if (fetched.status === 'Completed') {
            handlePrintDirect(fetched, mode);
          }
        });
      }
    };

    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  });

  const customersQuery = useQuery({
    queryKey: ['partners', 'customers-sales-filter'],
    queryFn: () => apiEndpoints.getPartners({ partnerType: 'Customer', isActive: true }),
  });

  const invoicesQuery = useQuery({
    queryKey: [
      'sales-invoices',
      {
        from: dateRange?.[0]?.toISOString(),
        to: dateRange?.[1]?.toISOString(),
        customerId,
        status: statusFilter,
        search,
        page,
        pageSize,
      },
    ],
    queryFn: () =>
      apiEndpoints.getSalesInvoices({
        fromDate: dateRange?.[0]?.startOf('day').toISOString(),
        toDate: dateRange?.[1]?.endOf('day').toISOString(),
        customerId,
        status: statusFilter,
        search: search || undefined,
        page,
        pageSize,
      }),
  });

  const periodLockQuery = useQuery({
    queryKey: ['period-lock-status'],
    queryFn: apiEndpoints.getPeriodLockStatus,
    staleTime: 60_000,
  });

  const invalidateSalesCaches = () => {
    void queryClient.invalidateQueries({ queryKey: ['sales-invoices'] });
    void queryClient.invalidateQueries({ queryKey: ['sales-invoice-detail'] });
    void queryClient.invalidateQueries({ queryKey: ['products'] });
    void queryClient.invalidateQueries({ queryKey: ['products-quick-search'] });
    void queryClient.invalidateQueries({ queryKey: ['partners'] });
    void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
    void queryClient.invalidateQueries({ queryKey: ['open-debt-invoices'] });
  };

  const completeMutation = useMutation({
    mutationFn: ({ id, paidAmount, paymentMethod }: { id: string; paidAmount: number; paymentMethod: PaymentMethod }) =>
      apiEndpoints.completeSalesInvoice(id, { paidAmount, paymentMethod }),
    onSuccess: (updated) => {
      void message.success(`Đã chốt hóa đơn ${updated.code}.`);
      setCompleteTarget(null);
      invalidateSalesCaches();
    },
    onError: (err) => void message.error(getApiErrorMessage(err, 'Không thể chốt hóa đơn tạm.')),
  });

  const deleteMutation = useMutation({
    mutationFn: apiEndpoints.deleteSalesInvoice,
    onSuccess: () => {
      void message.success('Đã xóa hóa đơn bán hàng và đồng bộ tồn kho/công nợ.');
      invalidateSalesCaches();
    },
    onError: (err) => void message.error(getApiErrorMessage(err, 'Không thể xóa hóa đơn.')),
  });

  const cancelMutation = useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) =>
      apiEndpoints.cancelSalesInvoice(id, reason),
    onSuccess: (cancelled) => {
      void message.success(`Đã hủy hóa đơn ${cancelled.code} và hoàn lại tồn kho.`);
      setCancelTarget(null);
      setCancelReason('');
      invalidateSalesCaches();
    },
    onError: (err) => void message.error(getApiErrorMessage(err, 'Không thể hủy hóa đơn.')),
  });

  const updateCustomerInfoMutation = useMutation({
    mutationFn: ({
      id,
      customerId: nextCustomerId,
      recipientName,
      deliveryPhone,
      deliveryAddress,
      reason,
    }: {
      id: string;
      customerId: string;
      recipientName?: string | null;
      deliveryPhone?: string | null;
      deliveryAddress?: string | null;
      reason?: string | null;
    }) =>
      apiEndpoints.updateSalesInvoiceCustomerInfo(id, {
        customerId: nextCustomerId,
        recipientName,
        deliveryPhone,
        deliveryAddress,
        reason,
      }),
    onSuccess: (updated) => {
      void message.success(`Đã cập nhật khách hàng / giao hàng cho hóa đơn ${updated.code}.`);
      setEditCustomerTarget(null);
      setEditCustomerReason('');
      invalidateSalesCaches();
      void queryClient.invalidateQueries({ queryKey: ['debt-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['partner-debt-ledger'] });
      void queryClient.invalidateQueries({ queryKey: ['profit-report'] });
    },
    onError: (err) =>
      void message.error(getApiErrorMessage(err, 'Không thể cập nhật thông tin khách hàng / giao hàng.')),
  });

  const columnOptions: ColumnOption[] = useMemo(() => {
    const opts: ColumnOption[] = [
      { key: 'code', label: 'Mã hóa đơn', locked: true },
      { key: 'invoiceDate', label: 'Thời gian' },
      { key: 'customerName', label: 'Khách hàng' },
      { key: 'totalQuantity', label: 'Số lượng' },
      { key: 'totalAmount', label: 'Khách cần trả', locked: true },
      { key: 'paidAmount', label: 'Khách đã trả' },
      { key: 'remainingDebt', label: 'Còn nợ' },
    ];
    if (canViewCost) {
      opts.push({ key: 'profit', label: 'Lợi nhuận ước tính' });
    }
    opts.push({ key: 'status', label: 'Trạng thái', locked: true });
    return opts;
  }, [canViewCost]);

  const columns: ColumnsType<SalesInvoiceSummaryDto> = useMemo(() => {
    const base: ColumnsType<SalesInvoiceSummaryDto> = [
      {
        title: 'Mã hóa đơn',
        dataIndex: 'code',
        key: 'code',
        width: 145,
        render: (code: string) => <span className="font-semibold text-[#0070F4]">{code}</span>,
      },
      {
        title: 'Thời gian',
        dataIndex: 'invoiceDate',
        key: 'invoiceDate',
        width: 140,
        render: (d: string) => (
          <span className="tabular-nums text-xs text-slate-700">{formatDateTime(d)}</span>
        ),
      },
      {
        title: 'Khách hàng',
        dataIndex: 'customerName',
        key: 'customerName',
        render: (name: string, r) => (
          <div>
            <div className="font-medium text-slate-900">{name}</div>
            <div className="text-[11px] text-slate-500">
              {r.customerCode}
              {r.customerPhone ? ` · ${r.customerPhone}` : ''}
            </div>
          </div>
        ),
      },
      {
        title: <div className="text-right">SL bán</div>,
        dataIndex: 'totalQuantity',
        key: 'totalQuantity',
        width: 110,
        align: 'right',
        render: (qty: number, r) => (
          <span className="tabular-nums text-slate-800">
            {formatQty(qty)} ({r.itemCount})
          </span>
        ),
      },
      {
        title: <div className="text-right">Khách cần trả</div>,
        dataIndex: 'totalAmount',
        key: 'totalAmount',
        width: 135,
        align: 'right',
        render: (v: number) => renderMoneyCell(v, { strong: true }),
      },
      {
        title: <div className="text-right">Đã thu</div>,
        dataIndex: 'paidAmount',
        key: 'paidAmount',
        width: 125,
        align: 'right',
        render: (v: number) => renderMoneyCell(v, { muted: v === 0 }),
      },
      {
        title: <div className="text-right">Còn nợ</div>,
        key: 'remainingDebt',
        width: 120,
        align: 'right',
        render: (_: unknown, r) => {
          const rem = Math.max(0, r.totalAmount - r.paidAmount - (r.returnCreditAmount ?? 0));
          return (
            <span
              className={`tabular-nums ${
                rem > 0 && r.status === 'Completed'
                  ? 'font-semibold text-amber-700'
                  : 'text-slate-400'
              }`}
            >
              {formatVnd(rem)}
            </span>
          );
        },
      },
    ];

    if (canViewCost) {
      base.push({
        title: <div className="text-right">Lợi nhuận</div>,
        dataIndex: 'profit',
        key: 'profit',
        width: 125,
        align: 'right',
        render: (v?: number | null) =>
          v === undefined || v === null ? (
            <span className="text-slate-400">—</span>
          ) : (
            <span className={`tabular-nums font-medium ${v >= 0 ? 'text-emerald-700' : 'text-red-600'}`}>
              {formatVnd(v)}
            </span>
          ),
      });
    }

    base.push({
      title: 'Trạng thái',
      dataIndex: 'status',
      key: 'status',
      width: 115,
      render: renderStatusTag,
    });

    return base;
  }, [canViewCost]);

  const currentTotalSales = (invoicesQuery.data?.items ?? [])
    .filter((x) => x.status === 'Completed')
    .reduce((acc, x) => acc + x.totalAmount, 0);

  return (
    <ManagementPageShell
      title="Hóa đơn Bán hàng"
      subtitle={`Quản lý chứng từ bán hàng, theo dõi công nợ phải thu khách hàng và in Phiếu giao hàng / Hóa đơn bán hàng. Doanh thu trang hiện tại: ${formatVnd(
        currentTotalSales,
      )}.`}
      filterTitle="Lọc Hóa đơn"
      onResetFilters={() => {
        setDateRange(null);
        setCustomerId(undefined);
        setStatusFilter(undefined);
        setSearch('');
        setPage(1);
      }}
      filters={
        <>
          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Khoảng ngày</div>
            <DatePicker.RangePicker
              size="small"
              className="w-full"
              format="DD/MM/YYYY"
              value={dateRange}
              onChange={(vals) => {
                setDateRange(vals && vals[0] && vals[1] ? [vals[0], vals[1]] : null);
                setPage(1);
              }}
            />
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Khách hàng</div>
            <Select
              allowClear
              showSearch
              size="small"
              className="w-full"
              optionFilterProp="label"
              placeholder="Tất cả khách hàng"
              value={customerId}
              onChange={(val) => {
                setCustomerId(val);
                setPage(1);
              }}
              options={(customersQuery.data ?? []).map((c) => ({
                value: c.id,
                label: `${c.code} — ${c.name}`,
              }))}
            />
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Trạng thái</div>
            <Radio.Group
              size="small"
              className="flex flex-col gap-1.5"
              value={statusFilter ?? 'ALL'}
              onChange={(e) => {
                setStatusFilter(e.target.value === 'ALL' ? undefined : e.target.value);
                setPage(1);
              }}
            >
              <Radio value="ALL">Tất cả trạng thái</Radio>
              <Radio value="Completed">Hoàn thành</Radio>
              <Radio value="Draft">Phiếu tạm</Radio>
              <Radio value="Cancelled">Đã hủy</Radio>
            </Radio.Group>
          </div>
        </>
      }
      toolbar={
        <TableToolbar
          searchPlaceholder="Tìm theo mã HD-..., tên / SĐT khách hàng..."
          searchValue={search}
          onSearchChange={(val) => {
            setSearch(val);
            setPage(1);
          }}
          addLabel="Bán hàng (POS)"
          onAdd={() => navigate('/pos')}
          columnOptions={columnOptions}
          visibleColumnKeys={visibleColumns}
          onVisibleColumnsChange={setVisibleColumns}
        />
      }
    >
      <CompactDataTable<SalesInvoiceSummaryDto>
        rowKey="id"
        loading={invoicesQuery.isLoading}
        columns={columns}
        visibleColumnKeys={visibleColumns}
        dataSource={invoicesQuery.data?.items ?? []}
        pagination={{
          current: page,
          pageSize,
          total: invoicesQuery.data?.totalCount ?? 0,
          onChange: (nextPage, nextSize) => {
            setPage(nextPage);
            setPageSize(nextSize);
          },
        }}
        locale={{ emptyText: 'Chưa có hóa đơn bán hàng nào phù hợp bộ lọc.' }}
        expandable={{
          expandedRowKeys,
          onExpandedRowsChange: (keys) => setExpandedRowKeys([...keys]),
          expandedRowRender: (record) => (
            <ExpandedSalesRow
              invoiceId={record.id}
              canViewCost={canViewCost}
              canCancel={canCancel}
              currentLockDate={periodLockQuery.data?.currentLockDate}
              onOpenDraftInPos={(detail) => {
                const matched = customersQuery.data?.find((c) => c.id === detail.customerId);
                loadDraftIntoTab(detail, matched);
                navigate('/pos');
              }}
              onQuickCompleteDraft={(detail) => {
                setCompleteTarget(detail);
                setCompletePaidAmount(
                  Math.min(detail.totalAmount, Math.max(0, detail.paidAmount ?? detail.totalAmount)),
                );
                setCompleteMethod('Cash');
              }}
              onDeleteInvoice={(id) => deleteMutation.mutate(id)}
              onReturnSales={(id) => navigate(`/returns/sales/new?salesInvoiceId=${id}`)}
              onRequestCancel={(detail) => {
                setCancelTarget(detail);
                setCancelReason('');
              }}
              onRequestEditCustomerInfo={(detail) => {
                const currentPartner = customersQuery.data?.find((c) => c.id === detail.customerId);
                setEditCustomerTarget(detail);
                setEditCustomerId(detail.customerId);
                setEditRecipientName(detail.recipientName ?? '');
                setEditDeliveryPhone(detail.deliveryPhone ?? currentPartner?.phone ?? detail.customerPhone ?? '');
                setEditDeliveryAddress(detail.deliveryAddress ?? currentPartner?.address ?? '');
                setEditCustomerReason('');
              }}
              onPrintDirect={handlePrintDirect}
              onOpenPrintPreview={(detail, mode) => setPrintPreview({ detail, mode })}
              completing={completeMutation.isPending}
              deleting={deleteMutation.isPending}
            />
          ),
        }}
      />

      {/* Quick Complete Draft Modal */}
      <Modal
        title={`Chốt & Thu tiền phiếu tạm ${completeTarget?.code ?? ''}`}
        open={Boolean(completeTarget)}
        onCancel={() => setCompleteTarget(null)}
        onOk={() => {
          if (completeTarget) {
            completeMutation.mutate({
              id: completeTarget.id,
              paidAmount: completePaidAmount,
              paymentMethod: completeMethod,
            });
          }
        }}
        confirmLoading={completeMutation.isPending}
        okText="Xác nhận xuất kho"
        cancelText="Đóng"
      >
        {completeTarget && (
          <div className="space-y-3 py-1 text-xs">
            <div className="flex justify-between">
              <span className="text-slate-600">Khách hàng:</span>
              <strong>{completeTarget.customerName}</strong>
            </div>
            <div className="flex justify-between">
              <span className="text-slate-600">Khách cần trả:</span>
              <strong className="text-[#0070F4] tabular-nums">
                {formatVnd(completeTarget.totalAmount)}
              </strong>
            </div>
            <div>
              <div className="font-semibold text-slate-700 mb-1">Số tiền thu ngay</div>
              <CurrencyInput
                allowDecimal
                min={0}
                max={completeTarget.totalAmount}
                value={completePaidAmount}
                onChange={(val) => setCompletePaidAmount(val ?? 0)}
              />
            </div>
            <div>
              <div className="font-semibold text-slate-700 mb-1">Phương thức thu</div>
              <Radio.Group
                value={completeMethod}
                onChange={(e) => setCompleteMethod(e.target.value as PaymentMethod)}
              >
                <Radio value="Cash">Tiền mặt</Radio>
                <Radio value="BankTransfer">Chuyển khoản</Radio>
              </Radio.Group>
            </div>
          </div>
        )}
      </Modal>

      {/* Cancel Invoice Modal */}
      <Modal
        title={`Hủy hóa đơn ${cancelTarget?.code ?? ''}`}
        open={Boolean(cancelTarget)}
        onCancel={() => setCancelTarget(null)}
        onOk={() => {
          if (!cancelTarget) return;
          if (!cancelReason.trim()) {
            void message.warning('Vui lòng nhập lý do hủy hóa đơn.');
            return;
          }
          cancelMutation.mutate({ id: cancelTarget.id, reason: cancelReason.trim() });
        }}
        confirmLoading={cancelMutation.isPending}
        okText="Xác nhận Hủy & Hoàn kho"
        okButtonProps={{ danger: true }}
        cancelText="Đóng"
      >
        <div className="space-y-3">
          <Alert
            type="warning"
            showIcon
            message="Hệ thống sẽ hoàn lại tồn kho theo đúng giá vốn xuất kho của hóa đơn, đảo công nợ và hủy các phiếu thu trực tiếp gắn kèm."
          />
          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1">
              Lý do hủy hóa đơn <span className="text-red-500">*</span>
            </div>
            <Input.TextArea
              rows={3}
              placeholder="VD: Khách đổi ý không nhận hàng / Nhập nhầm số lượng..."
              value={cancelReason}
              onChange={(e) => setCancelReason(e.target.value)}
            />
          </div>
        </div>
      </Modal>

      {/* Edit Customer / Delivery Info Modal */}
      <Modal
        title={`Sửa khách hàng / giao hàng — ${editCustomerTarget?.code ?? ''}`}
        open={Boolean(editCustomerTarget)}
        onCancel={() => setEditCustomerTarget(null)}
        onOk={() => {
          if (!editCustomerTarget) return;
          const isChangingCustomer = editCustomerId !== editCustomerTarget.customerId;
          if (!editCustomerId) {
            void message.warning('Vui lòng chọn khách hàng.');
            return;
          }
          if (isChangingCustomer && !editCustomerReason.trim()) {
            void message.warning('Vui lòng nhập lý do khi đổi khách hàng trên hóa đơn đã hoàn thành.');
            return;
          }
          updateCustomerInfoMutation.mutate({
            id: editCustomerTarget.id,
            customerId: editCustomerId,
            recipientName: editRecipientName.trim() || null,
            deliveryPhone: editDeliveryPhone.trim() || null,
            deliveryAddress: editDeliveryAddress.trim() || null,
            reason: editCustomerReason.trim() || null,
          });
        }}
        confirmLoading={updateCustomerInfoMutation.isPending}
        okText="Lưu thay đổi"
        cancelText="Đóng"
      >
        {editCustomerTarget && (() => {
          const isLocked = isDateInLockedPeriod(
            editCustomerTarget.invoiceDate,
            periodLockQuery.data?.currentLockDate,
          );
          const customerList = customersQuery.data ?? [];
          const hasCurrentInList = customerList.some((c) => c.id === editCustomerTarget.customerId);
          const editCustomerOptions = hasCurrentInList
            ? customerList.map((c) => ({
                value: c.id,
                label: `${c.code} — ${c.name}${c.phone ? ` (${c.phone})` : ''}`,
              }))
            : [
                {
                  value: editCustomerTarget.customerId,
                  label: `${editCustomerTarget.customerCode} — ${editCustomerTarget.customerName} (hiện tại)`,
                },
                ...customerList.map((c) => ({
                  value: c.id,
                  label: `${c.code} — ${c.name}${c.phone ? ` (${c.phone})` : ''}`,
                })),
              ];

          return (
            <div className="space-y-3 text-xs">
              {isLocked ? (
                <Alert
                  type="warning"
                  showIcon
                  message={`Hóa đơn thuộc kỳ đã khóa sổ (đến hết ${formatLockDateVn(periodLockQuery.data?.currentLockDate)}). Chỉ được phép sửa thông tin giao hàng, không thể đổi khách hàng.`}
                />
              ) : editCustomerId !== editCustomerTarget.customerId ? (
                <Alert
                  type="warning"
                  showIcon
                  message="Đổi khách hàng sẽ tự động chuyển công nợ và phiếu thu trực tiếp của hóa đơn sang khách mới, đồng thời tính lại số dư công nợ của cả 2 khách hàng."
                />
              ) : (
                <Alert
                  type="info"
                  showIcon
                  message="Chỉ sửa tên người nhận / SĐT / địa chỉ giao hàng sẽ không ảnh hưởng tới công nợ, sổ quỹ hay tồn kho."
                />
              )}

              <div>
                <div className="font-semibold text-slate-700 mb-1">
                  Khách hàng <span className="text-red-500">*</span>
                </div>
                <Select
                  showSearch
                  className="w-full"
                  optionFilterProp="label"
                  placeholder="Chọn khách hàng..."
                  disabled={isLocked}
                  value={editCustomerId || undefined}
                  onChange={(val) => {
                    setEditCustomerId(val);
                    const selected = customerList.find((c) => c.id === val);
                    if (val === editCustomerTarget.customerId) {
                      setEditRecipientName(editCustomerTarget.recipientName ?? '');
                      setEditDeliveryPhone(
                        editCustomerTarget.deliveryPhone ?? selected?.phone ?? editCustomerTarget.customerPhone ?? '',
                      );
                      setEditDeliveryAddress(
                        editCustomerTarget.deliveryAddress ?? selected?.address ?? '',
                      );
                    } else if (selected) {
                      setEditRecipientName(selected.name);
                      setEditDeliveryPhone(selected.phone ?? '');
                      setEditDeliveryAddress(selected.address ?? '');
                    }
                  }}
                  options={editCustomerOptions}
                />
              </div>

              <div>
                <div className="font-semibold text-slate-700 mb-1">Người nhận hàng</div>
                <Input
                  maxLength={200}
                  placeholder="Tên người nhận trên phiếu giao hàng"
                  value={editRecipientName}
                  onChange={(e) => setEditRecipientName(e.target.value)}
                />
              </div>

              <div>
                <div className="font-semibold text-slate-700 mb-1">SĐT giao hàng</div>
                <Input
                  maxLength={32}
                  placeholder="Số điện thoại giao hàng"
                  value={editDeliveryPhone}
                  onChange={(e) => setEditDeliveryPhone(e.target.value)}
                />
              </div>

              <div>
                <div className="font-semibold text-slate-700 mb-1">Địa chỉ giao hàng</div>
                <Input.TextArea
                  rows={2}
                  maxLength={500}
                  placeholder="Địa chỉ giao hàng hiển thị trên hóa đơn & phiếu giao"
                  value={editDeliveryAddress}
                  onChange={(e) => setEditDeliveryAddress(e.target.value)}
                />
              </div>

              <div>
                <div className="font-semibold text-slate-700 mb-1">
                  Lý do chỉnh sửa{' '}
                  {editCustomerId !== editCustomerTarget.customerId && (
                    <span className="text-red-500">*</span>
                  )}
                </div>
                <Input.TextArea
                  rows={2}
                  maxLength={500}
                  placeholder="VD: Thu ngân chọn nhầm khách hàng / Khách đổi địa chỉ giao..."
                  value={editCustomerReason}
                  onChange={(e) => setEditCustomerReason(e.target.value)}
                />
              </div>
            </div>
          );
        })()}
      </Modal>

      <DualPrintPreviewModal
        invoice={printPreview?.detail ?? null}
        initialMode={printPreview?.mode ?? 'invoice'}
        open={Boolean(printPreview)}
        onClose={() => setPrintPreview(null)}
        settings={settingsQuery.data}
      />
    </ManagementPageShell>
  );
}
