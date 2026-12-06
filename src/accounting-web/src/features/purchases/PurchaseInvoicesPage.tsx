import { useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  Button,
  DatePicker,
  Descriptions,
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
  EditOutlined,
  RollbackOutlined,
  StopOutlined,
} from '@ant-design/icons';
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
  PurchaseInvoiceDetailDto,
  PurchaseInvoiceItemDto,
  PurchaseInvoicePaymentVoucherDto,
  PurchaseInvoiceSummaryDto,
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
    return <Tag color="green" className="m-0">Đã nhập hàng</Tag>;
  }
  if (status === 'Cancelled') {
    return <Tag color="default" className="m-0">Đã hủy</Tag>;
  }
  return <Tag color="blue" className="m-0">Phiếu tạm</Tag>;
}

function ExpandedPurchaseRow({
  invoiceId,
  canViewCost,
  canManage,
  currentLockDate,
  onEditDraft,
  onCompleteDraft,
  onDeleteInvoice,
  onReturnPurchase,
  onRequestCancel,
  completing,
  deleting,
}: {
  invoiceId: string;
  canViewCost: boolean;
  canManage: boolean;
  currentLockDate?: string | null;
  onEditDraft: (id: string) => void;
  onCompleteDraft: (id: string) => void;
  onDeleteInvoice: (id: string) => void;
  onReturnPurchase: (id: string) => void;
  onRequestCancel: (detail: PurchaseInvoiceDetailDto) => void;
  completing: boolean;
  deleting: boolean;
}) {
  const detailQuery = useQuery({
    queryKey: ['purchase-invoice-detail', invoiceId],
    queryFn: () => apiEndpoints.getPurchaseInvoiceById(invoiceId),
  });

  if (detailQuery.isLoading) {
    return (
      <div className="py-4 flex justify-center">
        <Spin size="small" tip="Đang tải chi tiết phiếu nhập..." />
      </div>
    );
  }

  const detail: PurchaseInvoiceDetailDto | undefined = detailQuery.data;
  if (!detail) {
    return <div className="text-xs text-slate-500">Không tải được chi tiết phiếu nhập.</div>;
  }

  const itemColumns: ColumnsType<PurchaseInvoiceItemDto> = [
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
      title: <div className="text-right">SL</div>,
      dataIndex: 'quantity',
      key: 'quantity',
      width: 90,
      align: 'right',
      render: (v: number) => renderQtyCell(v),
    },
    ...(canViewCost
      ? ([
          {
            title: <div className="text-right">Đơn giá</div>,
            dataIndex: 'unitPrice',
            key: 'unitPrice',
            width: 115,
            align: 'right',
            render: (v?: number | null) => (
              <span className="tabular-nums">{formatUnitPrice(v)}</span>
            ),
          },
          {
            title: <div className="text-right">CK dòng</div>,
            dataIndex: 'discountAmount',
            key: 'discountAmount',
            width: 105,
            align: 'right',
            render: (v?: number | null) => renderMoneyCell(v, { muted: (v ?? 0) === 0 }),
          },
          {
            title: <div className="text-right">Phân bổ CK/CP</div>,
            dataIndex: 'allocatedCost',
            key: 'allocatedCost',
            width: 120,
            align: 'right',
            render: (v?: number | null) => {
              const num = v ?? 0;
              return (
                <span
                  className={`tabular-nums font-medium ${
                    num > 0 ? 'text-amber-700' : num < 0 ? 'text-emerald-700' : 'text-slate-500'
                  }`}
                >
                  {num > 0 ? `+${formatVnd(num)}` : formatVnd(num)}
                </span>
              );
            },
          },
          {
            title: <div className="text-right">Giá nhập thực tế</div>,
            dataIndex: 'netUnitCost',
            key: 'netUnitCost',
            width: 130,
            align: 'right',
            render: (v?: number | null) => (
              <span className="tabular-nums font-semibold text-[#0070F4]">
                {formatUnitPrice(v)}
              </span>
            ),
          },
          {
            title: <div className="text-right">Thành tiền</div>,
            dataIndex: 'totalLineAmount',
            key: 'totalLineAmount',
            width: 125,
            align: 'right',
            render: (v?: number | null) => renderMoneyCell(v, { strong: true }),
          },
        ] as ColumnsType<PurchaseInvoiceItemDto>)
      : []),
  ];

  const paymentColumns: ColumnsType<PurchaseInvoicePaymentVoucherDto> = [
    {
      title: 'Mã phiếu chi',
      dataIndex: 'code',
      key: 'code',
      width: 150,
      render: (c: string) => <span className="font-semibold text-[#0070F4]">{c}</span>,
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
            title: <div className="text-right">Số tiền trả NCC</div>,
            dataIndex: 'amount',
            key: 'amount',
            width: 140,
            align: 'right',
            render: (v?: number | null) => renderMoneyCell(v, { strong: true }),
          },
        ] as ColumnsType<PurchaseInvoicePaymentVoucherDto>)
      : []),
    {
      title: 'Trạng thái',
      dataIndex: 'status',
      key: 'status',
      width: 110,
      render: (s: InvoiceStatus) => renderStatusTag(s),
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
        <Descriptions.Item label="Mã phiếu">{detail.code}</Descriptions.Item>
        <Descriptions.Item label="Người tạo">{detail.createdBy}</Descriptions.Item>
        <Descriptions.Item label="Ngày lập">{formatDateTime(detail.invoiceDate)}</Descriptions.Item>
        {canViewCost && (
          <Descriptions.Item label="Nợ cần trả NCC hiện tại">
            <span className="font-semibold tabular-nums text-slate-900">
              {formatVnd(detail.supplierCurrentPayable)}
            </span>
          </Descriptions.Item>
        )}
        <Descriptions.Item label="Ghi chú" span={2}>
          {detail.notes || '—'}
        </Descriptions.Item>
        {detail.status === 'Cancelled' && (
          <Descriptions.Item label="Lý do hủy" span={2}>
            {detail.cancelReason || '—'}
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
              <Table<PurchaseInvoiceItemDto>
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
            key: 'payments',
            label: `Lịch sử thanh toán (${detail.paymentVouchers.length})`,
            children: (
              <Table<PurchaseInvoicePaymentVoucherDto>
                size="small"
                rowKey="id"
                pagination={false}
                dataSource={detail.paymentVouchers}
                columns={paymentColumns}
                locale={{ emptyText: 'Chưa phát sinh phiếu chi thanh toán gắn với hóa đơn này.' }}
                className="bg-white border border-slate-200 rounded"
              />
            ),
          },
        ]}
      />

      {canManage && detail.status === 'Draft' && (
        <Space wrap size={8}>
          <Button
            size="small"
            icon={<EditOutlined />}
            onClick={() => onEditDraft(detail.id)}
          >
            Sửa phiếu tạm
          </Button>
          <Popconfirm
            title="Chốt phiếu nhập hàng?"
            description="Hệ thống sẽ cộng tồn kho, cập nhật Giá vốn bình quân (MAC) và ghi công nợ NCC."
            okText="Chốt nhập kho"
            cancelText="Hủy"
            onConfirm={() => onCompleteDraft(detail.id)}
          >
            <Button
              size="small"
              type="primary"
              icon={<CheckCircleOutlined />}
              loading={completing}
            >
              Hoàn thành nhập kho
            </Button>
          </Popconfirm>
          <Popconfirm
            title="Xóa phiếu tạm này?"
            okText="Xóa"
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
                Xóa phiếu tạm
              </Button>
            </Tooltip>
          </Popconfirm>
        </Space>
      )}
      {canManage && detail.status === 'Completed' && (
        <Space wrap size={8}>
          <Button
            size="small"
            icon={<RollbackOutlined />}
            onClick={() => onReturnPurchase(detail.id)}
          >
            Trả hàng nhập
          </Button>
          <Button
            size="small"
            danger
            icon={<StopOutlined />}
            onClick={() => onRequestCancel(detail)}
          >
            Hủy phiếu nhập
          </Button>
          <Popconfirm
            title={`Xóa phiếu nhập ${detail.code}?`}
            description="Hoàn tồn kho, tính lại giá vốn MAC, đảo công nợ NCC và xóa phiếu chi gắn trực tiếp (nếu chưa khóa sổ)."
            okText="Xóa phiếu"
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
        </Space>
      )}
      {canManage && detail.status === 'Cancelled' && (
        <Space wrap size={8}>
          <Popconfirm
            title={`Xóa phiếu nhập đã hủy ${detail.code}?`}
            description="Xóa bỏ hẳn chứng từ và các bút toán sổ kho/công nợ liên quan (nếu chưa khóa sổ)."
            okText="Xóa phiếu"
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
        </Space>
      )}
    </div>
  );
}

export function PurchaseInvoicesPage() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const user = useAuthStore((s) => s.user);
  const canViewCost = Boolean(user?.canViewCostAndProfit);
  const canManage = user?.role === 'Admin' || user?.role === 'Accountant';

  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs] | null>(null);
  const [supplierId, setSupplierId] = useState<string | undefined>(undefined);
  const [statusFilter, setStatusFilter] = useState<'ALL' | InvoiceStatus>('ALL');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [cancelTarget, setCancelTarget] = useState<PurchaseInvoiceDetailDto | null>(null);
  const [cancelReason, setCancelReason] = useState('');
  const [visibleColumns, setVisibleColumns] = useState<string[]>([
    'code',
    'invoiceDate',
    'supplierName',
    'totalQuantity',
    'subTotal',
    'discount',
    'extraCost',
    'totalAmount',
    'paidAmount',
    'status',
  ]);

  const periodLockQuery = useQuery({
    queryKey: ['period-lock-status'],
    queryFn: apiEndpoints.getPeriodLockStatus,
    staleTime: 60_000,
  });

  const suppliersQuery = useQuery({
    queryKey: ['partners', 'suppliers-filter'],
    queryFn: () => apiEndpoints.getPartners({ partnerType: 'Supplier', isActive: true }),
  });

  const invoicesQuery = useQuery({
    queryKey: [
      'purchase-invoices',
      {
        from: dateRange?.[0]?.toISOString(),
        to: dateRange?.[1]?.toISOString(),
        supplierId,
        statusFilter,
        search,
        page,
        pageSize,
      },
    ],
    queryFn: () =>
      apiEndpoints.getPurchaseInvoices({
        fromDate: dateRange?.[0]?.startOf('day').toISOString(),
        toDate: dateRange?.[1]?.endOf('day').toISOString(),
        supplierId,
        status: statusFilter === 'ALL' ? undefined : statusFilter,
        search: search || undefined,
        page,
        pageSize,
      }),
  });

  const completeMutation = useMutation({
    mutationFn: (id: string) => apiEndpoints.completePurchaseInvoice(id),
    onSuccess: (detail) => {
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoice-detail', detail.id] });
      void queryClient.invalidateQueries({ queryKey: ['products'] });
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
      message.success(`Đã chốt phiếu nhập ${detail.code} và cập nhật giá vốn MAC.`);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => apiEndpoints.deletePurchaseInvoice(id),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoice-detail'] });
      void queryClient.invalidateQueries({ queryKey: ['products'] });
      void queryClient.invalidateQueries({ queryKey: ['products-quick-search'] });
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
      void queryClient.invalidateQueries({ queryKey: ['open-debt-invoices'] });
      message.success('Đã xóa phiếu nhập và đồng bộ lại tồn kho / giá vốn MAC.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const cancelMutation = useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) =>
      apiEndpoints.cancelPurchaseInvoice(id, reason),
    onSuccess: (detail) => {
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoice-detail', detail.id] });
      void queryClient.invalidateQueries({ queryKey: ['products'] });
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
      setCancelTarget(null);
      setCancelReason('');
      message.success(`Đã hủy phiếu nhập ${detail.code} và tính lại giá vốn (MAC) cho các giao dịch liên quan.`);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const columnOptions: ColumnOption[] = useMemo(() => {
    const base: ColumnOption[] = [
      { key: 'code', label: 'Mã phiếu nhập', locked: true },
      { key: 'invoiceDate', label: 'Thời gian' },
      { key: 'supplierName', label: 'Nhà cung cấp' },
      { key: 'totalQuantity', label: 'Tổng SL' },
    ];
    if (canViewCost) {
      base.push(
        { key: 'subTotal', label: 'Tiền hàng' },
        { key: 'discount', label: 'Chiết khấu' },
        { key: 'extraCost', label: 'Chi phí nhập' },
        { key: 'totalAmount', label: 'Tổng phải trả', locked: true },
        { key: 'paidAmount', label: 'Đã trả NCC' },
      );
    }
    base.push({ key: 'status', label: 'Trạng thái', locked: true });
    return base;
  }, [canViewCost]);

  const columns: ColumnsType<PurchaseInvoiceSummaryDto> = useMemo(() => {
    const base: ColumnsType<PurchaseInvoiceSummaryDto> = [
      {
        title: 'Mã phiếu',
        dataIndex: 'code',
        key: 'code',
        width: 145,
        render: (code: string) => (
          <span className="font-semibold text-[#0070F4]">{code}</span>
        ),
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
        title: <div className="text-right">SL mặt hàng</div>,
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
          title: <div className="text-right">Tiền hàng</div>,
          dataIndex: 'subTotal',
          key: 'subTotal',
          width: 120,
          align: 'right',
          render: (v?: number | null) => renderMoneyCell(v),
        },
        {
          title: <div className="text-right">Chiết khấu</div>,
          dataIndex: 'discount',
          key: 'discount',
          width: 105,
          align: 'right',
          render: (v?: number | null) => renderMoneyCell(v, { muted: (v ?? 0) === 0 }),
        },
        {
          title: <div className="text-right">Chi phí</div>,
          dataIndex: 'extraCost',
          key: 'extraCost',
          width: 105,
          align: 'right',
          render: (v?: number | null) => renderMoneyCell(v, { muted: (v ?? 0) === 0 }),
        },
        {
          title: <div className="text-right">Tổng cần trả</div>,
          dataIndex: 'totalAmount',
          key: 'totalAmount',
          width: 130,
          align: 'right',
          render: (v?: number | null) => renderMoneyCell(v, { strong: true }),
        },
        {
          title: <div className="text-right">Đã trả NCC</div>,
          dataIndex: 'paidAmount',
          key: 'paidAmount',
          width: 120,
          align: 'right',
          render: (v?: number | null) => renderMoneyCell(v, { muted: (v ?? 0) === 0 }),
        },
      );
    }

    base.push({
      title: 'Trạng thái',
      dataIndex: 'status',
      key: 'status',
      width: 120,
      render: (status: InvoiceStatus) => renderStatusTag(status),
    });

    return base;
  }, [canViewCost]);

  return (
    <ManagementPageShell
      title="Phiếu Nhập hàng & Giá vốn"
      subtitle="Quản lý chứng từ nhập kho, phân bổ chi phí mua hàng và tính giá vốn MAC bình quân gia quyền di động."
      filterTitle="Lọc Phiếu nhập"
      onResetFilters={() => {
        setDateRange(null);
        setSupplierId(undefined);
        setStatusFilter('ALL');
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
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Nhà cung cấp</div>
            <Select
              allowClear
              showSearch
              size="small"
              className="w-full"
              optionFilterProp="label"
              placeholder="Tất cả nhà cung cấp"
              value={supplierId}
              onChange={(val) => {
                setSupplierId(val);
                setPage(1);
              }}
              options={(suppliersQuery.data ?? []).map((s) => ({
                value: s.id,
                label: `${s.code} — ${s.name}`,
              }))}
            />
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Trạng thái</div>
            <Radio.Group
              value={statusFilter}
              onChange={(e) => {
                setStatusFilter(e.target.value);
                setPage(1);
              }}
              className="flex flex-col gap-1.5"
            >
              <Radio value="ALL" className="text-xs">Tất cả</Radio>
              <Radio value="Completed" className="text-xs">Đã nhập hàng</Radio>
              <Radio value="Draft" className="text-xs">Phiếu tạm</Radio>
              <Radio value="Cancelled" className="text-xs">Đã hủy</Radio>
            </Radio.Group>
          </div>
        </>
      }
      toolbar={
        <TableToolbar
          searchPlaceholder="Tìm theo mã phiếu (PN-...), tên/mã NCC, ghi chú..."
          searchValue={search}
          onSearchChange={(val) => {
            setSearch(val);
            setPage(1);
          }}
          addLabel="Nhập hàng"
          onAdd={canManage ? () => navigate('/purchases/new') : undefined}
          columnOptions={columnOptions}
          visibleColumnKeys={visibleColumns}
          onVisibleColumnsChange={setVisibleColumns}
        />
      }
    >
      <CompactDataTable<PurchaseInvoiceSummaryDto>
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
        locale={{ emptyText: 'Chưa có phiếu nhập hàng nào phù hợp bộ lọc.' }}
        expandable={{
          expandedRowRender: (record) => (
            <ExpandedPurchaseRow
              invoiceId={record.id}
              canViewCost={canViewCost}
              canManage={canManage}
              currentLockDate={periodLockQuery.data?.currentLockDate}
              onEditDraft={(id) => navigate(`/purchases/${id}/edit`)}
              onCompleteDraft={(id) => completeMutation.mutate(id)}
              onDeleteInvoice={(id) => deleteMutation.mutate(id)}
              onReturnPurchase={(id) => navigate(`/returns/purchases/new?purchaseInvoiceId=${id}`)}
              onRequestCancel={(detail) => {
                setCancelTarget(detail);
                setCancelReason('');
              }}
              completing={completeMutation.isPending}
              deleting={deleteMutation.isPending}
            />
          ),
        }}
      />

      <Modal
        title={cancelTarget ? `Hủy phiếu nhập hàng ${cancelTarget.code}` : 'Hủy phiếu nhập hàng'}
        open={Boolean(cancelTarget)}
        onCancel={() => setCancelTarget(null)}
        okText="Xác nhận hủy phiếu & Tính lại giá vốn"
        cancelText="Đóng"
        okButtonProps={{ danger: true, disabled: !cancelReason.trim() }}
        confirmLoading={cancelMutation.isPending}
        onOk={() =>
          cancelTarget &&
          cancelMutation.mutate({ id: cancelTarget.id, reason: cancelReason.trim() })
        }
      >
        <div className="space-y-3 py-2">
          <Alert
            type="warning"
            showIcon
            message="Cảnh báo ảnh hưởng tồn kho & giá vốn các phiếu bán sau đó"
            description="Hệ thống sẽ sinh bút toán đảo kho, hoàn trả công nợ nhà cung cấp, tự động hủy phiếu chi liên quan (nếu có) và tự động tính lại giá vốn bình quân cho các giao dịch phát sinh sau phiếu nhập này."
          />
          <div>
            <label className="block text-xs font-semibold text-slate-700 mb-1">
              Lý do hủy phiếu <span className="text-red-500">*</span>
            </label>
            <Input.TextArea
              rows={3}
              placeholder="Nhập lý do hủy chứng từ nhập hàng (bắt buộc)..."
              value={cancelReason}
              onChange={(e) => setCancelReason(e.target.value)}
            />
          </div>
        </div>
      </Modal>
    </ManagementPageShell>
  );
}
