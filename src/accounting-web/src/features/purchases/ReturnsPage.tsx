import { useEffect, useMemo, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button,
  DatePicker,
  Descriptions,
  Popconfirm,
  Segmented,
  Select,
  Space,
  Spin,
  Table,
  Tabs,
  Tag,
  Tooltip,
  message,
} from 'antd';
import { DeleteOutlined } from '@ant-design/icons';
import type { ColumnsType } from 'antd/es/table';
import type { Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import {
  CompactDataTable,
  renderMoneyCell,
  renderQtyCell,
} from '../../components/layout/CompactDataTable';
import { ManagementPageShell } from '../../components/layout/ManagementPageShell';
import { TableToolbar, type ColumnOption } from '../../components/layout/TableToolbar';
import { useAuthStore } from '../../stores/useAuthStore';
import type {
  InvoiceStatus,
  PurchaseInvoicePaymentVoucherDto,
  PurchaseReturnDetailDto,
  PurchaseReturnItemDto,
  PurchaseReturnSummaryDto,
  SalesInvoicePaymentVoucherDto,
  SalesReturnDetailDto,
  SalesReturnItemDetailDto,
  SalesReturnSummaryDto,
} from '../../types/api';
import {
  formatDateTime,
  formatLockDateVn,
  formatQty,
  formatUnitPrice,
  formatVnd,
  isDateInLockedPeriod,
} from '../../utils/formatters';

function ExpandedPurchaseReturnRow({
  returnId,
  canViewCost,
  canDelete,
  currentLockDate,
  onDelete,
  deleting,
}: {
  returnId: string;
  canViewCost: boolean;
  canDelete: boolean;
  currentLockDate?: string | null;
  onDelete: (id: string) => void;
  deleting: boolean;
}) {
  const detailQuery = useQuery({
    queryKey: ['purchase-return-detail', returnId],
    queryFn: () => apiEndpoints.getPurchaseReturnById(returnId),
  });

  if (detailQuery.isLoading) {
    return (
      <div className="py-4 flex items-center justify-center gap-2 text-xs text-slate-500">
        <Spin size="small" />
        <span>Đang tải chi tiết phiếu trả hàng...</span>
      </div>
    );
  }

  const detail: PurchaseReturnDetailDto | undefined = detailQuery.data;
  if (!detail) {
    return <div className="text-xs text-slate-500">Không tải được chi tiết phiếu trả hàng.</div>;
  }

  const itemColumns: ColumnsType<PurchaseReturnItemDto> = [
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
    },
    {
      title: 'ĐVT',
      dataIndex: 'unitName',
      key: 'unitName',
      width: 75,
    },
    {
      title: <div className="text-right">SL trả</div>,
      dataIndex: 'quantity',
      key: 'quantity',
      width: 95,
      align: 'right',
      render: (v: number) => renderQtyCell(v),
    },
    ...(canViewCost
      ? ([
          {
            title: <div className="text-right">Giá vốn trả lại</div>,
            dataIndex: 'returnUnitCost',
            key: 'returnUnitCost',
            width: 130,
            align: 'right',
            render: (v?: number | null) => (
              <span className="tabular-nums font-medium">{formatUnitPrice(v)}</span>
            ),
          },
          {
            title: <div className="text-right">Thành tiền trả</div>,
            dataIndex: 'totalLineAmount',
            key: 'totalLineAmount',
            width: 130,
            align: 'right',
            render: (v?: number | null) => renderMoneyCell(v, { strong: true }),
          },
        ] as ColumnsType<PurchaseReturnItemDto>)
      : []),
  ];

  const refundColumns: ColumnsType<PurchaseInvoicePaymentVoucherDto> = [
    {
      title: 'Mã phiếu thu',
      dataIndex: 'code',
      key: 'code',
      width: 150,
      render: (c: string) => <span className="font-semibold text-emerald-700">{c}</span>,
    },
    {
      title: 'Thời gian',
      dataIndex: 'voucherDate',
      key: 'voucherDate',
      width: 145,
      render: (d: string) => <span className="tabular-nums text-xs">{formatDateTime(d)}</span>,
    },
    {
      title: 'Phương thức',
      dataIndex: 'paymentMethodLabel',
      key: 'paymentMethodLabel',
      width: 130,
    },
    ...(canViewCost
      ? ([
          {
            title: <div className="text-right">Tiền NCC hoàn</div>,
            dataIndex: 'amount',
            key: 'amount',
            width: 140,
            align: 'right',
            render: (v?: number | null) => renderMoneyCell(v, { strong: true }),
          },
        ] as ColumnsType<PurchaseInvoicePaymentVoucherDto>)
      : []),
    {
      title: 'Diễn giải',
      dataIndex: 'description',
      key: 'description',
      render: (v: string | null) => v || '—',
    },
  ];

  return (
    <div className="space-y-3 bg-slate-50/60 p-2 rounded border border-slate-100">
      <Descriptions size="small" column={{ xs: 1, sm: 2, md: 4 }}>
        <Descriptions.Item label="Mã phiếu trả">{detail.code}</Descriptions.Item>
        <Descriptions.Item label="Phiếu nhập gốc">
          {detail.purchaseInvoiceCode || 'Trả hàng trực tiếp'}
        </Descriptions.Item>
        <Descriptions.Item label="Ngày trả">{formatDateTime(detail.returnDate)}</Descriptions.Item>
        <Descriptions.Item label="Người lập">{detail.createdBy}</Descriptions.Item>
        <Descriptions.Item label="Ghi chú" span={4}>
          {detail.notes || '—'}
        </Descriptions.Item>
      </Descriptions>

      {canDelete && (
        <Space wrap size={8}>
          <Popconfirm
            title={`Xóa phiếu trả hàng nhập ${detail.code}?`}
            description="Hoàn lại tồn kho, tính lại giá vốn MAC, khôi phục công nợ NCC và xóa phiếu thu hoàn tiền gắn kèm (nếu chưa khóa sổ)."
            okText="Xóa phiếu"
            cancelText="Đóng"
            okButtonProps={{ danger: true }}
            onConfirm={() => onDelete(detail.id)}
            disabled={isDateInLockedPeriod(detail.returnDate, currentLockDate)}
          >
            <Tooltip
              title={
                isDateInLockedPeriod(detail.returnDate, currentLockDate)
                  ? `Đã khóa sổ đến hết ngày ${formatLockDateVn(currentLockDate)}`
                  : undefined
              }
            >
              <Button
                size="small"
                danger
                icon={<DeleteOutlined />}
                loading={deleting}
                disabled={isDateInLockedPeriod(detail.returnDate, currentLockDate)}
              >
                Xóa phiếu trả
              </Button>
            </Tooltip>
          </Popconfirm>
        </Space>
      )}

      <Tabs
        size="small"
        items={[
          {
            key: 'items',
            label: `Hàng hóa xuất trả (${detail.items.length})`,
            children: (
              <Table<PurchaseReturnItemDto>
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
            key: 'refunds',
            label: `Thu tiền hoàn NCC (${detail.refundVouchers.length})`,
            children: (
              <Table<PurchaseInvoicePaymentVoucherDto>
                size="small"
                rowKey="id"
                pagination={false}
                dataSource={detail.refundVouchers}
                columns={refundColumns}
                locale={{ emptyText: 'Khoản trả hàng được cấn trừ trực tiếp vào công nợ phải trả NCC.' }}
                className="bg-white border border-slate-200 rounded"
              />
            ),
          },
        ]}
      />
    </div>
  );
}

function ExpandedSalesReturnRow({
  returnId,
  canViewCost,
  canDelete,
  currentLockDate,
  onDelete,
  deleting,
}: {
  returnId: string;
  canViewCost: boolean;
  canDelete: boolean;
  currentLockDate?: string | null;
  onDelete: (id: string) => void;
  deleting: boolean;
}) {
  const detailQuery = useQuery({
    queryKey: ['sales-return-detail', returnId],
    queryFn: () => apiEndpoints.getSalesReturnById(returnId),
  });

  if (detailQuery.isLoading) {
    return (
      <div className="py-4 flex items-center justify-center gap-2 text-xs text-slate-500">
        <Spin size="small" />
        <span>Đang tải chi tiết phiếu khách trả hàng...</span>
      </div>
    );
  }

  const detail: SalesReturnDetailDto | undefined = detailQuery.data;
  if (!detail) {
    return <div className="text-xs text-slate-500">Không tải được chi tiết phiếu khách trả hàng.</div>;
  }

  const itemColumns: ColumnsType<SalesReturnItemDetailDto> = [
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
    },
    {
      title: 'ĐVT',
      dataIndex: 'unitName',
      key: 'unitName',
      width: 75,
    },
    {
      title: <div className="text-right">SL trả lại</div>,
      dataIndex: 'quantity',
      key: 'quantity',
      width: 95,
      align: 'right',
      render: (v: number) => renderQtyCell(v),
    },
    {
      title: <div className="text-right">Đơn giá trả</div>,
      dataIndex: 'unitPrice',
      key: 'unitPrice',
      width: 120,
      align: 'right',
      render: (v: number) => <span className="tabular-nums">{formatUnitPrice(v)}</span>,
    },
    ...(canViewCost
      ? ([
          {
            title: <div className="text-right">Giá vốn nhập lại</div>,
            dataIndex: 'unitCostSnapshot',
            key: 'unitCostSnapshot',
            width: 125,
            align: 'right' as const,
            render: (v?: number | null) =>
              v === undefined || v === null ? (
                <span className="text-slate-400">—</span>
              ) : (
                <span className="tabular-nums text-slate-600">{formatUnitPrice(v)}</span>
              ),
          },
        ] satisfies ColumnsType<SalesReturnItemDetailDto>)
      : []),
    {
      title: <div className="text-right">Thành tiền trả</div>,
      dataIndex: 'totalLineAmount',
      key: 'totalLineAmount',
      width: 130,
      align: 'right',
      render: (v: number) => renderMoneyCell(v, { strong: true }),
    },
  ];

  const refundColumns: ColumnsType<SalesInvoicePaymentVoucherDto> = [
    {
      title: 'Mã phiếu chi',
      dataIndex: 'code',
      key: 'code',
      width: 150,
      render: (c: string) => <span className="font-semibold text-amber-700">{c}</span>,
    },
    {
      title: 'Thời gian',
      dataIndex: 'voucherDate',
      key: 'voucherDate',
      width: 145,
      render: (d: string) => <span className="tabular-nums text-xs">{formatDateTime(d)}</span>,
    },
    {
      title: 'Phương thức',
      dataIndex: 'paymentMethodLabel',
      key: 'paymentMethodLabel',
      width: 130,
    },
    {
      title: <div className="text-right">Tiền hoàn khách</div>,
      dataIndex: 'amount',
      key: 'amount',
      width: 140,
      align: 'right',
      render: (v: number) => renderMoneyCell(v, { strong: true }),
    },
    {
      title: 'Diễn giải',
      dataIndex: 'description',
      key: 'description',
      render: (v: string | null) => v || '—',
    },
  ];

  return (
    <div className="space-y-3 bg-slate-50/60 p-2 rounded border border-slate-100">
      <Descriptions size="small" column={{ xs: 1, sm: 2, md: 4 }}>
        <Descriptions.Item label="Mã phiếu trả">{detail.code}</Descriptions.Item>
        <Descriptions.Item label="Hóa đơn bán gốc">{detail.salesInvoiceCode}</Descriptions.Item>
        <Descriptions.Item label="Ngày trả">{formatDateTime(detail.returnDate)}</Descriptions.Item>
        <Descriptions.Item label="Người lập">{detail.createdBy}</Descriptions.Item>
        <Descriptions.Item label="Ghi chú" span={4}>
          {detail.notes || '—'}
        </Descriptions.Item>
      </Descriptions>

      {canDelete && (
        <Space wrap size={8}>
          <Popconfirm
            title={`Xóa phiếu trả hàng bán ${detail.code}?`}
            description="Trừ lại tồn kho đã nhập trả, tính lại giá vốn MAC, khôi phục công nợ KH và xóa phiếu chi hoàn tiền gắn kèm (nếu chưa khóa sổ)."
            okText="Xóa phiếu"
            cancelText="Đóng"
            okButtonProps={{ danger: true }}
            onConfirm={() => onDelete(detail.id)}
            disabled={isDateInLockedPeriod(detail.returnDate, currentLockDate)}
          >
            <Tooltip
              title={
                isDateInLockedPeriod(detail.returnDate, currentLockDate)
                  ? `Đã khóa sổ đến hết ngày ${formatLockDateVn(currentLockDate)}`
                  : undefined
              }
            >
              <Button
                size="small"
                danger
                icon={<DeleteOutlined />}
                loading={deleting}
                disabled={isDateInLockedPeriod(detail.returnDate, currentLockDate)}
              >
                Xóa phiếu trả
              </Button>
            </Tooltip>
          </Popconfirm>
        </Space>
      )}

      <Tabs
        size="small"
        items={[
          {
            key: 'items',
            label: `Hàng hóa khách trả (${detail.items.length})`,
            children: (
              <Table<SalesReturnItemDetailDto>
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
            key: 'refunds',
            label: `Chi tiền hoàn khách (${detail.refundVouchers.length})`,
            children: (
              <Table<SalesInvoicePaymentVoucherDto>
                size="small"
                rowKey="id"
                pagination={false}
                dataSource={detail.refundVouchers}
                columns={refundColumns}
                locale={{ emptyText: 'Khoản trả hàng được cấn trừ trực tiếp giảm công nợ khách hàng.' }}
                className="bg-white border border-slate-200 rounded"
              />
            ),
          },
        ]}
      />
    </div>
  );
}

export function ReturnsPage() {
  const navigate = useNavigate();
  const [searchParams, setSearchParams] = useSearchParams();
  const queryClient = useQueryClient();
  const user = useAuthStore((s) => s.user);
  const canViewCost = Boolean(user?.canViewCostAndProfit);
  const canManagePurchases = user?.role === 'Admin' || user?.role === 'Accountant';
  const canDeleteReturns = user?.role === 'Admin' || user?.role === 'Accountant';
  const canUsePurchaseReturns = canViewCost && canManagePurchases;

  const periodLockQuery = useQuery({
    queryKey: ['period-lock-status'],
    queryFn: apiEndpoints.getPeriodLockStatus,
    staleTime: 60_000,
  });

  const invalidateAfterReturnDelete = () => {
    void queryClient.invalidateQueries({ queryKey: ['sales-returns'] });
    void queryClient.invalidateQueries({ queryKey: ['sales-return-detail'] });
    void queryClient.invalidateQueries({ queryKey: ['purchase-returns'] });
    void queryClient.invalidateQueries({ queryKey: ['purchase-return-detail'] });
    void queryClient.invalidateQueries({ queryKey: ['sales-invoices'] });
    void queryClient.invalidateQueries({ queryKey: ['sales-invoice-detail'] });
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
  };

  const deleteSalesReturnMutation = useMutation({
    mutationFn: apiEndpoints.deleteSalesReturn,
    onSuccess: () => {
      invalidateAfterReturnDelete();
      void message.success('Đã xóa phiếu trả hàng bán và đồng bộ tồn kho / công nợ.');
    },
    onError: (err) => void message.error(getApiErrorMessage(err, 'Không thể xóa phiếu trả hàng bán.')),
  });

  const deletePurchaseReturnMutation = useMutation({
    mutationFn: apiEndpoints.deletePurchaseReturn,
    onSuccess: () => {
      invalidateAfterReturnDelete();
      void message.success('Đã xóa phiếu trả hàng nhập và đồng bộ tồn kho / giá vốn MAC.');
    },
    onError: (err) => void message.error(getApiErrorMessage(err, 'Không thể xóa phiếu trả hàng nhập.')),
  });

  const initialTab =
    searchParams.get('tab') === 'purchases' && canUsePurchaseReturns ? 'purchases' : 'sales';
  const [activeMode, setActiveMode] = useState<'sales' | 'purchases'>(initialTab);

  useEffect(() => {
    setActiveMode(initialTab);
  }, [initialTab]);

  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs] | null>(null);
  const [partnerId, setPartnerId] = useState<string | undefined>(undefined);
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [visiblePurchaseColumns, setVisiblePurchaseColumns] = useState<string[]>([
    'code',
    'returnDate',
    'purchaseInvoiceCode',
    'supplierName',
    'totalQuantity',
    'totalAmount',
    'refundedAmount',
    'status',
  ]);
  const [visibleSalesColumns, setVisibleSalesColumns] = useState<string[]>([
    'code',
    'returnDate',
    'salesInvoiceCode',
    'customerName',
    'totalQuantity',
    'totalAmount',
    'refundedAmount',
    'status',
  ]);

  const effectiveMode: 'sales' | 'purchases' =
    activeMode === 'purchases' && canUsePurchaseReturns ? 'purchases' : 'sales';

  const switchMode = (nextMode: 'sales' | 'purchases') => {
    setActiveMode(nextMode);
    setPartnerId(undefined);
    setSearch('');
    setPage(1);
    setSearchParams({ tab: nextMode });
  };

  const suppliersQuery = useQuery({
    queryKey: ['partners', 'suppliers-returns-filter'],
    queryFn: () => apiEndpoints.getPartners({ partnerType: 'Supplier', isActive: true }),
    enabled: effectiveMode === 'purchases',
  });

  const customersQuery = useQuery({
    queryKey: ['partners', 'customers-returns-filter'],
    queryFn: () => apiEndpoints.getPartners({ partnerType: 'Customer', isActive: true }),
    enabled: effectiveMode === 'sales',
  });

  const purchaseReturnsQuery = useQuery({
    queryKey: [
      'purchase-returns',
      {
        from: dateRange?.[0]?.toISOString(),
        to: dateRange?.[1]?.toISOString(),
        supplierId: partnerId,
        search,
        page,
        pageSize,
      },
    ],
    queryFn: () =>
      apiEndpoints.getPurchaseReturns({
        fromDate: dateRange?.[0]?.startOf('day').toISOString(),
        toDate: dateRange?.[1]?.endOf('day').toISOString(),
        supplierId: partnerId,
        search: search || undefined,
        page,
        pageSize,
      }),
    enabled: effectiveMode === 'purchases',
  });

  const salesReturnsQuery = useQuery({
    queryKey: [
      'sales-returns',
      {
        from: dateRange?.[0]?.toISOString(),
        to: dateRange?.[1]?.toISOString(),
        customerId: partnerId,
        search,
        page,
        pageSize,
      },
    ],
    queryFn: () =>
      apiEndpoints.getSalesReturns({
        fromDate: dateRange?.[0]?.startOf('day').toISOString(),
        toDate: dateRange?.[1]?.endOf('day').toISOString(),
        customerId: partnerId,
        search: search || undefined,
        page,
        pageSize,
      }),
    enabled: effectiveMode === 'sales',
  });

  const purchaseColumnOptions: ColumnOption[] = useMemo(() => {
    const base: ColumnOption[] = [
      { key: 'code', label: 'Mã phiếu trả', locked: true },
      { key: 'returnDate', label: 'Thời gian' },
      { key: 'purchaseInvoiceCode', label: 'Phiếu nhập gốc' },
      { key: 'supplierName', label: 'Nhà cung cấp' },
      { key: 'totalQuantity', label: 'Tổng SL trả' },
    ];
    if (canViewCost) {
      base.push(
        { key: 'totalAmount', label: 'Giá trị trả lại', locked: true },
        { key: 'refundedAmount', label: 'NCC hoàn tiền' },
      );
    }
    base.push({ key: 'status', label: 'Trạng thái', locked: true });
    return base;
  }, [canViewCost]);

  const salesColumnOptions: ColumnOption[] = [
    { key: 'code', label: 'Mã phiếu trả', locked: true },
    { key: 'returnDate', label: 'Thời gian' },
    { key: 'salesInvoiceCode', label: 'Hóa đơn bán gốc' },
    { key: 'customerName', label: 'Khách hàng' },
    { key: 'totalQuantity', label: 'Tổng SL trả' },
    { key: 'totalAmount', label: 'Giá trị trả lại', locked: true },
    { key: 'refundedAmount', label: 'Tiền hoàn khách' },
    { key: 'status', label: 'Trạng thái', locked: true },
  ];

  const purchaseColumns: ColumnsType<PurchaseReturnSummaryDto> = useMemo(() => {
    const base: ColumnsType<PurchaseReturnSummaryDto> = [
      {
        title: 'Mã phiếu trả',
        dataIndex: 'code',
        key: 'code',
        width: 150,
        render: (code: string) => <span className="font-semibold text-[#0070F4]">{code}</span>,
      },
      {
        title: 'Thời gian',
        dataIndex: 'returnDate',
        key: 'returnDate',
        width: 140,
        render: (d: string) => (
          <span className="tabular-nums text-xs text-slate-700">{formatDateTime(d)}</span>
        ),
      },
      {
        title: 'Phiếu nhập gốc',
        dataIndex: 'purchaseInvoiceCode',
        key: 'purchaseInvoiceCode',
        width: 145,
        render: (c: string | null) =>
          c ? <Tag color="blue" className="m-0">{c}</Tag> : <span className="text-slate-400">—</span>,
      },
      {
        title: 'Nhà cung cấp',
        dataIndex: 'supplierName',
        key: 'supplierName',
        render: (name: string, r) => (
          <div>
            <div className="font-medium text-slate-900">{name}</div>
            <div className="text-[11px] text-slate-500">{r.supplierCode}</div>
          </div>
        ),
      },
      {
        title: <div className="text-right">SL trả</div>,
        dataIndex: 'totalQuantity',
        key: 'totalQuantity',
        width: 115,
        align: 'right',
        render: (qty: number, r) => (
          <span className="tabular-nums text-slate-800">
            {formatQty(qty)} ({r.itemCount} mã)
          </span>
        ),
      },
    ];

    if (canViewCost) {
      base.push(
        {
          title: <div className="text-right">Giá trị trả NCC</div>,
          dataIndex: 'totalAmount',
          key: 'totalAmount',
          width: 135,
          align: 'right',
          render: (v?: number | null) => renderMoneyCell(v, { strong: true }),
        },
        {
          title: <div className="text-right">NCC hoàn tiền</div>,
          dataIndex: 'refundedAmount',
          key: 'refundedAmount',
          width: 130,
          align: 'right',
          render: (v?: number | null) => renderMoneyCell(v, { muted: (v ?? 0) === 0 }),
        },
      );
    }

    base.push({
      title: 'Trạng thái',
      dataIndex: 'status',
      key: 'status',
      width: 115,
      render: (status: InvoiceStatus) =>
        status === 'Cancelled' ? (
          <Tag color="default" className="m-0">Đã hủy</Tag>
        ) : (
          <Tag color="green" className="m-0">Hoàn thành</Tag>
        ),
    });

    return base;
  }, [canViewCost]);

  const salesColumns: ColumnsType<SalesReturnSummaryDto> = [
    {
      title: 'Mã phiếu trả',
      dataIndex: 'code',
      key: 'code',
      width: 150,
      render: (code: string) => <span className="font-semibold text-[#0070F4]">{code}</span>,
    },
    {
      title: 'Thời gian',
      dataIndex: 'returnDate',
      key: 'returnDate',
      width: 140,
      render: (d: string) => (
        <span className="tabular-nums text-xs text-slate-700">{formatDateTime(d)}</span>
      ),
    },
    {
      title: 'Hóa đơn bán gốc',
      dataIndex: 'salesInvoiceCode',
      key: 'salesInvoiceCode',
      width: 145,
      render: (c: string) => <Tag color="blue" className="m-0">{c}</Tag>,
    },
    {
      title: 'Khách hàng',
      dataIndex: 'customerName',
      key: 'customerName',
      render: (name: string, r) => (
        <div>
          <div className="font-medium text-slate-900">{name}</div>
          <div className="text-[11px] text-slate-500">{r.customerCode}</div>
        </div>
      ),
    },
    {
      title: <div className="text-right">SL trả</div>,
      dataIndex: 'totalQuantity',
      key: 'totalQuantity',
      width: 115,
      align: 'right',
      render: (qty: number, r) => (
        <span className="tabular-nums text-slate-800">
          {formatQty(qty)} ({r.itemCount} mã)
        </span>
      ),
    },
    {
      title: <div className="text-right">Giá trị trả lại</div>,
      dataIndex: 'totalAmount',
      key: 'totalAmount',
      width: 135,
      align: 'right',
      render: (v: number) => renderMoneyCell(v, { strong: true }),
    },
    {
      title: <div className="text-right">Chi hoàn khách</div>,
      dataIndex: 'refundedAmount',
      key: 'refundedAmount',
      width: 130,
      align: 'right',
      render: (v: number) => renderMoneyCell(v, { muted: v === 0 }),
    },
    {
      title: 'Trạng thái',
      dataIndex: 'status',
      key: 'status',
      width: 115,
      render: (status: InvoiceStatus) =>
        status === 'Cancelled' ? (
          <Tag color="default" className="m-0">Đã hủy</Tag>
        ) : (
          <Tag color="green" className="m-0">Hoàn thành</Tag>
        ),
    },
  ];

  const currentPageSum =
    effectiveMode === 'sales'
      ? (salesReturnsQuery.data?.items ?? []).reduce((acc, x) => acc + x.totalAmount, 0)
      : (purchaseReturnsQuery.data?.items ?? []).reduce((acc, x) => acc + (x.totalAmount ?? 0), 0);

  return (
    <ManagementPageShell
      title={
        effectiveMode === 'sales'
          ? 'Khách trả hàng bán (THB)'
          : 'Trả hàng Nhập (Nhà cung cấp)'
      }
      subtitle={
        effectiveMode === 'sales'
          ? `Nhập lại kho hàng khách trả theo đúng giá vốn hóa đơn gốc, giảm công nợ khách hàng hoặc chi tiền hoàn. Tổng giá trị trang hiện tại: ${formatVnd(
              currentPageSum,
            )}.`
          : `Xuất trả hàng nhập theo đúng giá vốn lô gốc, giảm công nợ NCC hoặc thu tiền hoàn và tự động cập nhật Giá vốn MAC. Tổng cộng ${formatVnd(
              currentPageSum,
            )} trang hiện tại.`
      }
      headerExtra={
        canUsePurchaseReturns ? (
          <Segmented
            value={effectiveMode}
            onChange={(val) => switchMode(val as 'sales' | 'purchases')}
            options={[
              { label: 'Khách trả hàng (THB)', value: 'sales' },
              { label: 'Trả hàng nhập NCC (THN)', value: 'purchases' },
            ]}
          />
        ) : undefined
      }
      filterTitle="Lọc Phiếu trả"
      onResetFilters={() => {
        setDateRange(null);
        setPartnerId(undefined);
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
            <div className="text-xs font-semibold text-slate-700 mb-1.5">
              {effectiveMode === 'sales' ? 'Khách hàng' : 'Nhà cung cấp'}
            </div>
            <Select
              allowClear
              showSearch
              size="small"
              className="w-full"
              optionFilterProp="label"
              placeholder={
                effectiveMode === 'sales' ? 'Tất cả khách hàng' : 'Tất cả nhà cung cấp'
              }
              value={partnerId}
              onChange={(val) => {
                setPartnerId(val);
                setPage(1);
              }}
              options={(
                (effectiveMode === 'sales' ? customersQuery.data : suppliersQuery.data) ?? []
              ).map((p) => ({
                value: p.id,
                label: `${p.code} — ${p.name}`,
              }))}
            />
          </div>
        </>
      }
      toolbar={
        <TableToolbar
          searchPlaceholder={
            effectiveMode === 'sales'
              ? 'Tìm theo mã phiếu trả (THB-...), mã hóa đơn gốc (HD-...), tên khách hàng...'
              : 'Tìm theo mã phiếu trả (THN-...), mã phiếu nhập gốc, tên NCC...'
          }
          searchValue={search}
          onSearchChange={(val) => {
            setSearch(val);
            setPage(1);
          }}
          addLabel={effectiveMode === 'sales' ? 'Khách trả hàng' : 'Trả hàng nhập'}
          onAdd={() =>
            navigate(effectiveMode === 'sales' ? '/returns/sales/new' : '/returns/purchases/new')
          }
          columnOptions={effectiveMode === 'sales' ? salesColumnOptions : purchaseColumnOptions}
          visibleColumnKeys={
            effectiveMode === 'sales' ? visibleSalesColumns : visiblePurchaseColumns
          }
          onVisibleColumnsChange={
            effectiveMode === 'sales' ? setVisibleSalesColumns : setVisiblePurchaseColumns
          }
        />
      }
    >
      {effectiveMode === 'sales' ? (
        <CompactDataTable<SalesReturnSummaryDto>
          rowKey="id"
          loading={salesReturnsQuery.isLoading}
          columns={salesColumns}
          visibleColumnKeys={visibleSalesColumns}
          dataSource={salesReturnsQuery.data?.items ?? []}
          pagination={{
            current: page,
            pageSize,
            total: salesReturnsQuery.data?.totalCount ?? 0,
            onChange: (nextPage, nextSize) => {
              setPage(nextPage);
              setPageSize(nextSize);
            },
          }}
          locale={{ emptyText: 'Chưa có phiếu khách trả hàng bán nào phù hợp bộ lọc.' }}
          expandable={{
            expandedRowRender: (record) => (
              <ExpandedSalesReturnRow
                returnId={record.id}
                canViewCost={canViewCost}
                canDelete={canDeleteReturns}
                currentLockDate={periodLockQuery.data?.currentLockDate}
                onDelete={(id) => deleteSalesReturnMutation.mutate(id)}
                deleting={deleteSalesReturnMutation.isPending}
              />
            ),
          }}
        />
      ) : (
        <CompactDataTable<PurchaseReturnSummaryDto>
          rowKey="id"
          loading={purchaseReturnsQuery.isLoading}
          columns={purchaseColumns}
          visibleColumnKeys={visiblePurchaseColumns}
          dataSource={purchaseReturnsQuery.data?.items ?? []}
          pagination={{
            current: page,
            pageSize,
            total: purchaseReturnsQuery.data?.totalCount ?? 0,
            onChange: (nextPage, nextSize) => {
              setPage(nextPage);
              setPageSize(nextSize);
            },
          }}
          locale={{ emptyText: 'Chưa có phiếu trả hàng nhập nào phù hợp bộ lọc.' }}
          expandable={{
            expandedRowRender: (record) => (
              <ExpandedPurchaseReturnRow
                returnId={record.id}
                canViewCost={canViewCost}
                canDelete={canDeleteReturns}
                currentLockDate={periodLockQuery.data?.currentLockDate}
                onDelete={(id) => deletePurchaseReturnMutation.mutate(id)}
                deleting={deletePurchaseReturnMutation.isPending}
              />
            ),
          }}
        />
      )}
    </ManagementPageShell>
  );
}
