import { useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button,
  Card,
  DatePicker,
  Descriptions,
  Form,
  Input,
  Modal,
  Radio,
  Select,
  Space,
  Tag,
  message,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { MinusOutlined, PlusOutlined, StopOutlined } from '@ant-design/icons';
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
import { useAuthStore } from '../../stores/useAuthStore';
import type {
  CashVoucherDto,
  CreateCashVoucherRequest,
  InvoiceStatus,
  PaymentMethod,
  VoucherCategory,
  VoucherType,
} from '../../types/api';
import { formatDateTime, formatVnd } from '../../utils/formatters';

export function CashbookPage() {
  const queryClient = useQueryClient();
  const user = useAuthStore((s) => s.user);
  const canCancel = user?.role === 'Admin' || user?.role === 'Accountant';

  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs] | null>(null);
  const [voucherType, setVoucherType] = useState<'ALL' | VoucherType>('ALL');
  const [paymentMethod, setPaymentMethod] = useState<'ALL' | PaymentMethod>('ALL');
  const [statusFilter, setStatusFilter] = useState<'ALL' | InvoiceStatus>('Completed');
  const [search, setSearch] = useState('');

  const [createOpen, setCreateOpen] = useState(false);
  const [createType, setCreateType] = useState<VoucherType>('Receipt');
  const [cancelTarget, setCancelTarget] = useState<CashVoucherDto | null>(null);
  const [cancelReason, setCancelReason] = useState('');

  const [form] = Form.useForm();

  const queryParams = useMemo(
    () => ({
      fromDate: dateRange?.[0]?.startOf('day').toISOString(),
      toDate: dateRange?.[1]?.endOf('day').toISOString(),
      voucherType: voucherType === 'ALL' ? undefined : voucherType,
      paymentMethod: paymentMethod === 'ALL' ? undefined : paymentMethod,
      status: statusFilter === 'ALL' ? undefined : statusFilter,
      search: search.trim() || undefined,
    }),
    [dateRange, voucherType, paymentMethod, statusFilter, search],
  );

  const cashQuery = useQuery({
    queryKey: ['cash-vouchers', queryParams],
    queryFn: () => apiEndpoints.getCashVouchers(queryParams),
  });

  const partnersQuery = useQuery({
    queryKey: ['partners', 'all-active'],
    queryFn: () => apiEndpoints.getPartners({ isActive: true }),
  });

  const createMutation = useMutation({
    mutationFn: (payload: CreateCashVoucherRequest) => apiEndpoints.createCashVoucher(payload),
    onSuccess: (created) => {
      void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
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
      message.success(`Đã hủy phiếu ${res.code}`);
      setCancelTarget(null);
      setCancelReason('');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const openCreateModal = (type: VoucherType) => {
    setCreateType(type);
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

  const categoryOptions =
    createType === 'Receipt'
      ? [
          { value: 'CustomerDebtCollection', label: 'Thu nợ khách hàng' },
          { value: 'OtherIncome', label: 'Thu nhập khác' },
          { value: 'PurchaseRefund', label: 'NCC hoàn tiền trả hàng' },
        ]
      : [
          { value: 'OperatingExpense', label: 'Chi phí vận hành (điện, lương, thuê kho...)' },
          { value: 'SupplierDebtPayment', label: 'Trả nợ nhà cung cấp' },
          { value: 'OtherExpense', label: 'Chi phí khác' },
          { value: 'SalesRefund', label: 'Chi hoàn tiền khách trả hàng' },
        ];

  const columns: ColumnsType<CashVoucherDto> = [
    {
      title: 'Mã phiếu',
      dataIndex: 'code',
      key: 'code',
      width: 140,
      render: (code: string, r) => (
        <span className={`font-semibold ${r.voucherType === 'Receipt' ? 'text-emerald-700' : 'text-red-600'}`}>
          {code}
        </span>
      ),
    },
    {
      title: 'Thời gian',
      dataIndex: 'voucherDate',
      key: 'voucherDate',
      width: 145,
      render: (iso: string) => <span className="tabular-nums text-xs text-slate-600">{formatDateTime(iso)}</span>,
    },
    {
      title: 'Loại',
      dataIndex: 'voucherTypeLabel',
      key: 'voucherTypeLabel',
      width: 100,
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
      width: 180,
    },
    {
      title: 'Đối tác',
      dataIndex: 'partnerName',
      key: 'partnerName',
      render: (val: string | null, r) =>
        val ? `${r.partnerCode} — ${val}` : <span className="text-slate-400">—</span>,
    },
    {
      title: 'Phương thức',
      dataIndex: 'paymentMethodLabel',
      key: 'paymentMethodLabel',
      width: 120,
    },
    {
      title: <div className="text-right">Giá trị</div>,
      dataIndex: 'amount',
      key: 'amount',
      width: 140,
      align: 'right',
      render: (val: number) => renderMoneyCell(val, { strong: true }),
    },
    {
      title: 'Trạng thái',
      dataIndex: 'status',
      key: 'status',
      width: 110,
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
      subtitle="Quản lý phiếu thu, phiếu chi công nợ và chi phí vận hành."
      filterTitle="Lọc Sổ quỹ"
      onResetFilters={() => {
        setDateRange(null);
        setVoucherType('ALL');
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
          <div className="grid grid-cols-1 sm:grid-cols-3 gap-3">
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
              <div className="text-xs text-slate-500">Chênh lệch Thu – Chi</div>
              <div className="text-base font-bold text-[#0070F4] tabular-nums mt-0.5">
                {formatVnd(summary?.netCashFlow ?? 0)}
              </div>
            </Card>
          </div>

          <TableToolbar
            searchPlaceholder="Tìm theo mã phiếu, diễn giải, tên đối tác..."
            searchValue={search}
            onSearchChange={setSearch}
            extraActions={
              <Space size={8}>
                <Button
                  type="primary"
                  icon={<PlusOutlined />}
                  onClick={() => openCreateModal('Receipt')}
                >
                  Lập Phiếu thu
                </Button>
                <Button
                  danger
                  icon={<MinusOutlined />}
                  onClick={() => openCreateModal('Payment')}
                >
                  Lập Phiếu chi
                </Button>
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
        locale={{ emptyText: 'Chưa có chứng từ thu/chi nào phù hợp bộ lọc.' }}
        expandable={{
          expandedRowRender: (record) => (
            <div className="space-y-2.5">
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
              selectedCategory === 'CustomerDebtCollection' ||
              selectedCategory === 'SupplierDebtPayment'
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
            Hệ thống sẽ giữ lại chứng từ ở trạng thái <strong>Đã hủy</strong> và tự động sinh bút toán đảo công nợ (nếu có).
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
