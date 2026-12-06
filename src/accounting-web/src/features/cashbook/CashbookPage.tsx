import { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button,
  Card,
  DatePicker,
  Descriptions,
  Dropdown,
  Form,
  Input,
  Modal,
  Popconfirm,
  Radio,
  Select,
  Space,
  Switch,
  Tag,
  Tooltip,
  message,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  DeleteOutlined,
  DownOutlined,
  EyeOutlined,
  MinusOutlined,
  PlusOutlined,
  PrinterOutlined,
  StopOutlined,
  ThunderboltOutlined,
} from '@ant-design/icons';
import dayjs, { type Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { CurrencyInput } from '../../components/CurrencyInput';
import {
  CompactDataTable,
  renderMoneyCell,
} from '../../components/layout/CompactDataTable';
import { ManagementPageShell } from '../../components/layout/ManagementPageShell';
import { TableToolbar } from '../../components/layout/TableToolbar';
import { printCashVoucherDocument } from '../../print-templates/CashVoucherTemplate';
import { useAuthStore } from '../../stores/useAuthStore';
import type {
  CashVoucherDto,
  CreateCashVoucherRequest,
  InvoiceStatus,
  PartnerDto,
  PaymentMethod,
  VoucherCategory,
  VoucherType,
} from '../../types/api';
import {
  formatDateTime,
  formatLockDateVn,
  formatVnd,
  isDateInLockedPeriod,
} from '../../utils/formatters';
import { DebtSettlementModal } from './DebtSettlementModal';

const CATEGORY_FILTER_OPTIONS: Array<{ value: VoucherCategory; label: string }> = [
  { value: 'CustomerDebtCollection', label: 'Thu nợ khách hàng' },
  { value: 'SupplierDebtPayment', label: 'Trả nợ nhà cung cấp' },
  { value: 'OperatingExpense', label: 'Chi phí vận hành' },
  { value: 'OtherIncome', label: 'Thu nhập khác' },
  { value: 'OtherExpense', label: 'Chi phí khác' },
  { value: 'SalesRefund', label: 'Hoàn tiền khách trả hàng' },
  { value: 'PurchaseRefund', label: 'NCC hoàn tiền trả hàng' },
];

const OPERATING_EXPENSE_PRESETS = [
  'Tiền điện / nước',
  'Lương nhân viên',
  'Thuê mặt bằng / kho',
  'Xăng xe giao hàng',
  'Văn phòng phẩm / Khác',
];

export function CashbookPage() {
  const queryClient = useQueryClient();
  const user = useAuthStore((s) => s.user);
  const canCancel = user?.role === 'Admin' || user?.role === 'Accountant';
  const canViewCost = Boolean(user?.canViewCostAndProfit);

  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs] | null>(null);
  const [voucherType, setVoucherType] = useState<'ALL' | VoucherType>('ALL');
  const [categoryFilter, setCategoryFilter] = useState<VoucherCategory | undefined>(undefined);
  const [paymentMethod, setPaymentMethod] = useState<'ALL' | PaymentMethod>('ALL');
  const [statusFilter, setStatusFilter] = useState<'ALL' | InvoiceStatus>('Completed');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(50);

  const [createOpen, setCreateOpen] = useState(false);
  const [createType, setCreateType] = useState<VoucherType>('Receipt');
  const [autoAllocateFifo, setAutoAllocateFifo] = useState(true);
  const [settleTarget, setSettleTarget] = useState<{
    partner: PartnerDto;
    debtType: 'Receivable' | 'Payable';
  } | null>(null);
  const [cancelTarget, setCancelTarget] = useState<CashVoucherDto | null>(null);
  const [cancelReason, setCancelReason] = useState('');

  const [form] = Form.useForm();

  useEffect(() => {
    setPage(1);
  }, [dateRange, voucherType, categoryFilter, paymentMethod, statusFilter, search]);

  const queryParams = useMemo(
    () => ({
      fromDate: dateRange?.[0]?.startOf('day').toISOString(),
      toDate: dateRange?.[1]?.endOf('day').toISOString(),
      voucherType: voucherType === 'ALL' ? undefined : voucherType,
      category: categoryFilter,
      paymentMethod: paymentMethod === 'ALL' ? undefined : paymentMethod,
      status: statusFilter === 'ALL' ? undefined : statusFilter,
      search: search.trim() || undefined,
      page,
      pageSize,
    }),
    [dateRange, voucherType, categoryFilter, paymentMethod, statusFilter, search, page, pageSize],
  );

  const cashQuery = useQuery({
    queryKey: ['cash-vouchers', queryParams],
    queryFn: () => apiEndpoints.getCashVouchers(queryParams),
  });

  const partnersQuery = useQuery({
    queryKey: ['partners', 'all-active'],
    queryFn: () => apiEndpoints.getPartners({ isActive: true }),
  });

  const settingsQuery = useQuery({
    queryKey: ['system-settings'],
    queryFn: apiEndpoints.getSystemSettings,
    staleTime: 60_000,
  });

  const periodLockQuery = useQuery({
    queryKey: ['period-lock-status'],
    queryFn: apiEndpoints.getPeriodLockStatus,
    staleTime: 60_000,
  });

  const createMutation = useMutation({
    mutationFn: (payload: CreateCashVoucherRequest) => apiEndpoints.createCashVoucher(payload),
    onSuccess: (created) => {
      void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      void queryClient.invalidateQueries({ queryKey: ['sales-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['open-debt-invoices'] });
      message.success(`Đã lập ${created.voucherTypeLabel} ${created.code}`);
      setCreateOpen(false);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const cancelMutation = useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) =>
      apiEndpoints.cancelCashVoucher(id, reason),
    onSuccess: (res) => {
      void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      void queryClient.invalidateQueries({ queryKey: ['sales-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['open-debt-invoices'] });
      message.success(`Đã hủy phiếu ${res.code} và đảo bút toán công nợ / hóa đơn.`);
      setCancelTarget(null);
      setCancelReason('');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => apiEndpoints.deleteCashVoucher(id),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      void queryClient.invalidateQueries({ queryKey: ['sales-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['sales-invoice-detail'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoice-detail'] });
      void queryClient.invalidateQueries({ queryKey: ['sales-returns'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-returns'] });
      void queryClient.invalidateQueries({ queryKey: ['open-debt-invoices'] });
      message.success('Đã xóa phiếu thu/chi và đồng bộ lại công nợ / hóa đơn.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const openCreateModal = (type: VoucherType) => {
    setCreateType(type);
    setAutoAllocateFifo(true);
    form.resetFields();
    form.setFieldsValue({
      voucherType: type,
      category: type === 'Receipt' ? 'CustomerDebtCollection' : 'OperatingExpense',
      paymentMethod: 'Cash',
      voucherDate: dayjs(),
      amount: 0,
    });
    setCreateOpen(true);
  };

  const selectedCategory = Form.useWatch('category', form) as VoucherCategory | undefined;
  const selectedPartnerId = Form.useWatch('partnerId', form) as string | undefined;

  const selectedPartner = useMemo(
    () => (partnersQuery.data ?? []).find((p) => p.id === selectedPartnerId) ?? null,
    [partnersQuery.data, selectedPartnerId],
  );

  const isDebtCategory =
    selectedCategory === 'CustomerDebtCollection' || selectedCategory === 'SupplierDebtPayment';

  const categoryOptions =
    createType === 'Receipt'
      ? [
          { value: 'CustomerDebtCollection', label: 'Thu nợ khách hàng' },
          ...(canViewCost ? [{ value: 'OtherIncome', label: 'Thu nhập khác' }] : []),
        ]
      : [
          { value: 'OperatingExpense', label: 'Chi phí vận hành (điện, lương, thuê kho...)' },
          { value: 'SupplierDebtPayment', label: 'Trả nợ nhà cung cấp' },
          { value: 'OtherExpense', label: 'Chi phí khác' },
        ];

  const columns: ColumnsType<CashVoucherDto> = [
    {
      title: 'Mã phiếu',
      dataIndex: 'code',
      key: 'code',
      width: 140,
      render: (code: string, r) => (
        <span
          className={`font-semibold ${
            r.voucherType === 'Receipt' ? 'text-emerald-700' : 'text-red-600'
          }`}
        >
          {code}
        </span>
      ),
    },
    {
      title: 'Thời gian',
      dataIndex: 'voucherDate',
      key: 'voucherDate',
      width: 140,
      render: (iso: string) => (
        <span className="tabular-nums text-xs text-slate-600">{formatDateTime(iso)}</span>
      ),
    },
    {
      title: 'Loại',
      dataIndex: 'voucherTypeLabel',
      key: 'voucherTypeLabel',
      width: 95,
      render: (label: string, r) => (
        <Tag color={r.voucherType === 'Receipt' ? 'green' : 'red'} className="m-0">
          {label}
        </Tag>
      ),
    },
    {
      title: 'Hạng mục',
      dataIndex: 'categoryLabel',
      key: 'categoryLabel',
      width: 170,
    },
    {
      title: 'Đối tác',
      dataIndex: 'partnerName',
      key: 'partnerName',
      render: (val: string | null, r) =>
        val ? `${r.partnerCode} — ${val}` : <span className="text-slate-400">—</span>,
    },
    {
      title: 'Chứng từ gắn',
      dataIndex: 'referenceInvoiceCode',
      key: 'referenceInvoiceCode',
      width: 145,
      render: (refCode: string | null) =>
        refCode ? <Tag color="blue" className="m-0">{refCode}</Tag> : <span className="text-slate-400">—</span>,
    },
    {
      title: 'Phương thức',
      dataIndex: 'paymentMethodLabel',
      key: 'paymentMethodLabel',
      width: 115,
    },
    {
      title: <div className="text-right">Giá trị</div>,
      dataIndex: 'amount',
      key: 'amount',
      width: 130,
      align: 'right',
      render: (val: number) => renderMoneyCell(val, { strong: true }),
    },
    {
      title: 'Trạng thái',
      dataIndex: 'status',
      key: 'status',
      width: 105,
      render: (st: InvoiceStatus) =>
        st === 'Cancelled' ? (
          <Tag color="default" className="m-0">Đã hủy</Tag>
        ) : (
          <Tag color="blue" className="m-0">Hoàn thành</Tag>
        ),
    },
  ];

  const summary = cashQuery.data;

  return (
    <ManagementPageShell
      title="Sổ quỹ Tiền mặt & Ngân hàng"
      subtitle="Quản lý phiếu thu/chi công nợ gắn hóa đơn, chi phí vận hành, tồn quỹ theo kỳ và in chứng từ A5."
      filterTitle="Lọc Sổ quỹ"
      onResetFilters={() => {
        setDateRange(null);
        setVoucherType('ALL');
        setCategoryFilter(undefined);
        setPaymentMethod('ALL');
        setStatusFilter('Completed');
        setSearch('');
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
              onChange={(vals) =>
                setDateRange(vals && vals[0] && vals[1] ? [vals[0], vals[1]] : null)
              }
            />
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Loại phiếu</div>
            <Radio.Group
              value={voucherType}
              onChange={(e) => setVoucherType(e.target.value)}
              className="flex flex-col gap-1.5"
            >
              <Radio value="ALL" className="text-xs">Tất cả</Radio>
              <Radio value="Receipt" className="text-xs">Phiếu thu</Radio>
              <Radio value="Payment" className="text-xs">Phiếu chi</Radio>
            </Radio.Group>
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Danh mục thu / chi</div>
            <Select
              allowClear
              size="small"
              className="w-full"
              placeholder="Tất cả hạng mục"
              value={categoryFilter}
              onChange={setCategoryFilter}
              options={
                canViewCost
                  ? CATEGORY_FILTER_OPTIONS
                  : CATEGORY_FILTER_OPTIONS.filter(
                      (o) => o.value === 'CustomerDebtCollection' || o.value === 'SalesRefund',
                    )
              }
            />
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Phương thức</div>
            <Radio.Group
              value={paymentMethod}
              onChange={(e) => setPaymentMethod(e.target.value)}
              className="flex flex-col gap-1.5"
            >
              <Radio value="ALL" className="text-xs">Tất cả</Radio>
              <Radio value="Cash" className="text-xs">Tiền mặt</Radio>
              <Radio value="BankTransfer" className="text-xs">Chuyển khoản</Radio>
            </Radio.Group>
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Trạng thái</div>
            <Radio.Group
              value={statusFilter}
              onChange={(e) => setStatusFilter(e.target.value)}
              className="flex flex-col gap-1.5"
            >
              <Radio value="Completed" className="text-xs">Hoàn thành</Radio>
              <Radio value="Cancelled" className="text-xs">Đã hủy</Radio>
              <Radio value="ALL" className="text-xs">Tất cả</Radio>
            </Radio.Group>
          </div>
        </>
      }
      toolbar={
        <div className="space-y-3">
          {/* 4 KPI Cards: Quỹ đầu kỳ, Tổng thu, Tổng chi, Tồn quỹ cuối kỳ */}
          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3">
            <Card size="small" className="border-slate-200">
              <div className="text-xs text-slate-500">
                Quỹ đầu kỳ ({dateRange ? 'trước kỳ lọc' : 'đầu sổ'})
              </div>
              <div className="text-base font-bold text-slate-800 tabular-nums mt-0.5">
                {formatVnd(summary?.openingBalance ?? 0)}
              </div>
            </Card>
            <Card size="small" className="border-slate-200">
              <div className="text-xs text-slate-500">Tổng thu ({summary?.receiptCount ?? 0} phiếu)</div>
              <div className="text-base font-bold text-emerald-700 tabular-nums mt-0.5">
                {formatVnd(summary?.totalReceipt ?? 0)}
              </div>
            </Card>
            <Card size="small" className="border-slate-200">
              <div className="text-xs text-slate-500">Tổng chi ({summary?.paymentCount ?? 0} phiếu)</div>
              <div className="text-base font-bold text-red-600 tabular-nums mt-0.5">
                {formatVnd(summary?.totalPayment ?? 0)}
              </div>
            </Card>
            <Card size="small" className="border-slate-200">
              <div className="text-xs text-slate-500">Tồn quỹ cuối kỳ</div>
              <div className="text-base font-bold text-[#0070F4] tabular-nums mt-0.5">
                {formatVnd(summary?.closingBalance ?? 0)}
              </div>
            </Card>
          </div>

          <TableToolbar
            searchPlaceholder="Tìm theo mã phiếu, mã hóa đơn gắn kèm, diễn giải, tên đối tác..."
            searchValue={search}
            onSearchChange={setSearch}
            onExportExcel={() => void apiEndpoints.exportCashbookExcel(queryParams)}
            extraActions={
              <Space size={8}>
                <Button
                  type="primary"
                  icon={<PlusOutlined />}
                  onClick={() => openCreateModal('Receipt')}
                >
                  Lập Phiếu thu
                </Button>
                {canViewCost && (
                  <Button
                    danger
                    icon={<MinusOutlined />}
                    onClick={() => openCreateModal('Payment')}
                  >
                    Lập Phiếu chi
                  </Button>
                )}
              </Space>
            }
          />
        </div>
      }
    >
      <CompactDataTable<CashVoucherDto>
        rowKey="id"
        loading={cashQuery.isLoading}
        columns={columns}
        dataSource={summary?.items ?? []}
        pagination={{
          current: page,
          pageSize,
          total: summary?.totalCount ?? summary?.items.length ?? 0,
          showSizeChanger: true,
          pageSizeOptions: ['20', '50', '100', '200'],
          onChange: (nextPage, nextSize) => {
            setPage(nextSize !== pageSize ? 1 : nextPage);
            setPageSize(nextSize);
          },
        }}
        locale={{ emptyText: 'Chưa có chứng từ thu/chi nào phù hợp bộ lọc.' }}
        expandable={{
          expandedRowRender: (record) => (
            <div className="space-y-2.5 bg-slate-50/70 p-2.5 rounded border border-slate-200">
              <Descriptions size="small" column={{ xs: 1, sm: 2, md: 3 }}>
                <Descriptions.Item label="Diễn giải">{record.description || '—'}</Descriptions.Item>
                <Descriptions.Item label="Người lập">{record.createdBy}</Descriptions.Item>
                <Descriptions.Item label="Hóa đơn tham chiếu">
                  {record.referenceInvoiceCode || '—'}
                </Descriptions.Item>
                {record.status === 'Cancelled' && (
                  <>
                    <Descriptions.Item label="Lý do hủy">{record.cancelReason || '—'}</Descriptions.Item>
                    <Descriptions.Item label="Người hủy">{record.cancelledBy || '—'}</Descriptions.Item>
                  </>
                )}
              </Descriptions>

              {record.allocations && record.allocations.length > 0 && (
                <div className="flex flex-wrap items-center gap-1.5 text-xs">
                  <span className="font-semibold text-slate-700">Phân bổ hóa đơn:</span>
                  {record.allocations.map((alloc) => (
                    <Tag key={alloc.id} color="blue" className="m-0 tabular-nums">
                      {alloc.invoiceCode}: {formatVnd(alloc.allocatedAmount)}
                    </Tag>
                  ))}
                </div>
              )}

              <Space size={8} wrap>
                <Dropdown.Button
                  size="small"
                  icon={<DownOutlined />}
                  onClick={() =>
                    void printCashVoucherDocument(record, settingsQuery.data, 'A5Landscape').then(
                      (res) => message.info(res.message),
                    )
                  }
                  menu={{
                    items: [
                      {
                        key: 'preview-pdf',
                        icon: <EyeOutlined />,
                        label: 'Xem trước / Lưu PDF',
                      },
                    ],
                    onClick: () =>
                      void printCashVoucherDocument(record, settingsQuery.data, 'A5Landscape', {
                        forcePreview: true,
                      }).then((res) => message.info(res.message)),
                  }}
                >
                  <PrinterOutlined /> In phiếu (A5)
                </Dropdown.Button>

                {canCancel && record.status === 'Completed' && (
                  <Button
                    size="small"
                    danger
                    icon={<StopOutlined />}
                    onClick={() => {
                      setCancelTarget(record);
                      setCancelReason('');
                    }}
                  >
                    Hủy phiếu
                  </Button>
                )}

                {canCancel && (
                  <Popconfirm
                    title={`Xóa ${record.voucherTypeLabel.toLowerCase()} ${record.code}?`}
                    description="Hoàn tác phân bổ hóa đơn, công nợ đối tác và tồn quỹ liên quan (nếu chưa khóa sổ)."
                    okText="Xóa phiếu"
                    cancelText="Đóng"
                    okButtonProps={{ danger: true }}
                    onConfirm={() => deleteMutation.mutate(record.id)}
                    disabled={isDateInLockedPeriod(
                      record.voucherDate,
                      periodLockQuery.data?.currentLockDate,
                    )}
                  >
                    <Tooltip
                      title={
                        isDateInLockedPeriod(
                          record.voucherDate,
                          periodLockQuery.data?.currentLockDate,
                        )
                          ? `Đã khóa sổ đến hết ngày ${formatLockDateVn(periodLockQuery.data?.currentLockDate)}`
                          : undefined
                      }
                    >
                      <Button
                        size="small"
                        danger
                        icon={<DeleteOutlined />}
                        loading={deleteMutation.isPending}
                        disabled={isDateInLockedPeriod(
                          record.voucherDate,
                          periodLockQuery.data?.currentLockDate,
                        )}
                      >
                        Xóa phiếu
                      </Button>
                    </Tooltip>
                  </Popconfirm>
                )}
              </Space>
            </div>
          ),
        }}
      />

      <Modal
        title={createType === 'Receipt' ? 'Lập Phiếu thu mới' : 'Lập Phiếu chi mới'}
        open={createOpen}
        onCancel={() => setCreateOpen(false)}
        onOk={() => form.submit()}
        confirmLoading={createMutation.isPending}
        okText="Lưu chứng từ"
        cancelText="Hủy"
      >
        <Form
          form={form}
          layout="vertical"
          className="pt-2"
          onFinish={(vals) =>
            createMutation.mutate({
              voucherType: createType,
              category: vals.category,
              partnerId: vals.partnerId || null,
              amount: vals.amount,
              paymentMethod: vals.paymentMethod,
              voucherDate: (vals.voucherDate as Dayjs).toISOString(),
              description: vals.description || null,
              autoAllocateFifo: isDebtCategory ? autoAllocateFifo : false,
            })
          }
        >
          <Form.Item name="category" label="Hạng mục thu / chi" rules={[{ required: true }]}>
            <Select options={categoryOptions} />
          </Form.Item>

          <Form.Item
            name="partnerId"
            label="Đối tác liên quan"
            rules={
              isDebtCategory
                ? [{ required: true, message: 'Vui lòng chọn đối tác thu/chi nợ' }]
                : []
            }
          >
            <Select
              allowClear
              showSearch
              optionFilterProp="label"
              placeholder="Chọn khách hàng / nhà cung cấp (nếu có)..."
              options={(partnersQuery.data ?? []).map((p) => ({
                value: p.id,
                label: `${p.code} — ${p.name}`,
              }))}
            />
          </Form.Item>

          {isDebtCategory && selectedPartner && (
            <div className="mb-3 p-2.5 rounded bg-slate-50 border border-slate-200 space-y-2 text-xs">
              <div className="flex items-center justify-between">
                <span className="text-slate-600">
                  {selectedCategory === 'CustomerDebtCollection'
                    ? 'Nợ phải thu hiện tại:'
                    : 'Nợ phải trả NCC hiện tại:'}{' '}
                  <strong className="text-red-600 tabular-nums">
                    {formatVnd(
                      selectedCategory === 'CustomerDebtCollection'
                        ? selectedPartner.currentReceivable
                        : (selectedPartner.currentPayable ?? 0),
                    )}
                  </strong>
                </span>
                <Button
                  size="small"
                  type="link"
                  className="px-0 h-auto"
                  onClick={() => {
                    setCreateOpen(false);
                    setSettleTarget({
                      partner: selectedPartner,
                      debtType:
                        selectedCategory === 'CustomerDebtCollection' ? 'Receivable' : 'Payable',
                    });
                  }}
                >
                  Chọn từng hóa đơn...
                </Button>
              </div>
              <div className="flex items-center gap-2">
                <Switch
                  size="small"
                  checked={autoAllocateFifo}
                  onChange={setAutoAllocateFifo}
                />
                <span className="text-slate-700 inline-flex items-center gap-1">
                  <ThunderboltOutlined className="text-[#0070F4]" />
                  Tự động phân bổ FIFO vào các hóa đơn còn nợ của đối tác
                </span>
              </div>
            </div>
          )}

          {selectedCategory === 'OperatingExpense' && (
            <div className="mb-3">
              <div className="text-[11px] font-medium text-slate-600 mb-1">Gợi ý nhanh chi phí:</div>
              <div className="flex flex-wrap gap-1.5">
                {OPERATING_EXPENSE_PRESETS.map((preset) => (
                  <Tag
                    key={preset}
                    className="cursor-pointer m-0 hover:border-[#0070F4] hover:text-[#0070F4]"
                    onClick={() => form.setFieldValue('description', preset)}
                  >
                    {preset}
                  </Tag>
                ))}
              </div>
            </div>
          )}

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-x-4">
            <Form.Item
              name="amount"
              label="Số tiền"
              rules={[{ required: true, message: 'Nhập số tiền' }]}
            >
              <CurrencyInput min={1} />
            </Form.Item>

            <Form.Item name="paymentMethod" label="Phương thức" rules={[{ required: true }]}>
              <Select
                options={[
                  { value: 'Cash', label: 'Tiền mặt' },
                  { value: 'BankTransfer', label: 'Chuyển khoản ngân hàng' },
                ]}
              />
            </Form.Item>
          </div>

          <Form.Item name="voucherDate" label="Ngày chứng từ" rules={[{ required: true }]}>
            <DatePicker showTime format="DD/MM/YYYY HH:mm" className="w-full" />
          </Form.Item>

          <Form.Item name="description" label="Diễn giải">
            <Input.TextArea rows={2} placeholder="Nội dung thu / chi..." />
          </Form.Item>
        </Form>
      </Modal>

      <DebtSettlementModal
        partner={settleTarget?.partner ?? null}
        initialDebtType={settleTarget?.debtType ?? 'Receivable'}
        open={Boolean(settleTarget)}
        onClose={() => setSettleTarget(null)}
      />

      <Modal
        title={cancelTarget ? `Hủy chứng từ ${cancelTarget.code}` : 'Hủy chứng từ'}
        open={Boolean(cancelTarget)}
        onCancel={() => setCancelTarget(null)}
        okText="Xác nhận hủy"
        cancelText="Đóng"
        okButtonProps={{ danger: true, disabled: !cancelReason.trim() }}
        confirmLoading={cancelMutation.isPending}
        onOk={() =>
          cancelTarget &&
          cancelMutation.mutate({ id: cancelTarget.id, reason: cancelReason.trim() })
        }
      >
        <div className="space-y-2 py-2">
          <p className="text-xs text-slate-600 m-0">
            Hệ thống sẽ giữ lại chứng từ ở trạng thái <strong>Đã hủy</strong>, tự động sinh bút
            toán đảo công nợ và hoàn lại số dư chưa thanh toán trên hóa đơn gắn kèm (nếu có).
          </p>
          <Input.TextArea
            rows={3}
            placeholder="Nhập lý do hủy phiếu (bắt buộc)..."
            value={cancelReason}
            onChange={(e) => setCancelReason(e.target.value)}
          />
        </div>
      </Modal>
    </ManagementPageShell>
  );
}
