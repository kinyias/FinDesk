import { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button,
  Checkbox,
  Descriptions,
  Form,
  Input,
  Modal,
  Popconfirm,
  Radio,
  Select,
  Space,
  Switch,
  Tag,
  message,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  CheckCircleOutlined,
  DeleteOutlined,
  DollarOutlined,
  EditOutlined,
} from '@ant-design/icons';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { CurrencyInput } from '../../components/CurrencyInput';
import {
  CompactDataTable,
  renderMoneyCell,
} from '../../components/layout/CompactDataTable';
import { ManagementPageShell } from '../../components/layout/ManagementPageShell';
import { TableToolbar, type ColumnOption } from '../../components/layout/TableToolbar';
import { useAuthStore } from '../../stores/useAuthStore';
import { DebtSettlementModal } from '../cashbook/DebtSettlementModal';
import type {
  CreatePartnerRequest,
  DebtType,
  PartnerDto,
  PartnerType,
  UpdatePartnerRequest,
} from '../../types/api';

interface PartnersPageProps {
  defaultMode: 'Customer' | 'Supplier';
}

export function PartnersPage({ defaultMode }: PartnersPageProps) {
  const queryClient = useQueryClient();
  const user = useAuthStore((s) => s.user);
  const canManageOpeningDebt = user?.role === 'Admin' || user?.role === 'Accountant';
  const canViewCost = Boolean(user?.canViewCostAndProfit);

  const [partnerTypeFilter, setPartnerTypeFilter] = useState<'ALL' | PartnerType>(defaultMode);
  const [search, setSearch] = useState('');
  const [hasDebtOnly, setHasDebtOnly] = useState(false);
  const [statusFilter, setStatusFilter] = useState<'active' | 'inactive' | 'all'>('active');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(50);

  const [formOpen, setFormOpen] = useState(false);
  const [editingPartner, setEditingPartner] = useState<PartnerDto | null>(null);
  const [openingDebtPartner, setOpeningDebtPartner] = useState<PartnerDto | null>(null);
  const [settleTarget, setSettleTarget] = useState<{
    partner: PartnerDto;
    debtType: DebtType;
  } | null>(null);

  const [form] = Form.useForm();
  const [debtForm] = Form.useForm();

  useEffect(() => {
    setPartnerTypeFilter(defaultMode);
  }, [defaultMode]);

  useEffect(() => {
    setPage(1);
  }, [partnerTypeFilter, search, hasDebtOnly, statusFilter]);

  const queryParams = useMemo(
    () => ({
      partnerType: partnerTypeFilter === 'ALL' ? undefined : partnerTypeFilter,
      search: search.trim() || undefined,
      hasDebt: hasDebtOnly ? true : undefined,
      isActive: statusFilter === 'all' ? undefined : statusFilter === 'active',
      page,
      pageSize,
    }),
    [partnerTypeFilter, search, hasDebtOnly, statusFilter, page, pageSize],
  );

  const partnersQuery = useQuery({
    queryKey: ['partners', 'paged', queryParams],
    queryFn: () => apiEndpoints.getPartnersPaged(queryParams),
  });

  const createMutation = useMutation({
    mutationFn: (payload: CreatePartnerRequest) => apiEndpoints.createPartner(payload),
    onSuccess: (created) => {
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      message.success(`Đã tạo đối tác ${created.code} — ${created.name}`);
      setFormOpen(false);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, payload }: { id: string; payload: UpdatePartnerRequest }) =>
      apiEndpoints.updatePartner(id, payload),
    onSuccess: (updated) => {
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      message.success(`Đã cập nhật đối tác ${updated.code}`);
      setFormOpen(false);
      setEditingPartner(null);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => apiEndpoints.deletePartner(id),
    onSuccess: (res) => {
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      message.success(res.message);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const openingDebtMutation = useMutation({
    mutationFn: ({ id, debtType, amount, notes }: { id: string; debtType: DebtType; amount: number; notes?: string }) =>
      apiEndpoints.setPartnerOpeningDebt(id, { debtType, amount, notes }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      message.success('Đã cập nhật công nợ đầu kỳ.');
      setOpeningDebtPartner(null);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const openCreateModal = () => {
    setEditingPartner(null);
    form.resetFields();
    form.setFieldsValue({
      partnerType: partnerTypeFilter === 'ALL' ? defaultMode : partnerTypeFilter,
      openingReceivable: 0,
      openingPayable: 0,
      isActive: true,
    });
    setFormOpen(true);
  };

  const openEditModal = (partner: PartnerDto) => {
    setEditingPartner(partner);
    form.setFieldsValue({
      code: partner.code,
      name: partner.name,
      partnerType: partner.partnerType,
      phone: partner.phone ?? '',
      address: partner.address ?? '',
      taxCode: partner.taxCode ?? '',
      email: partner.email ?? '',
      notes: partner.notes ?? '',
      isActive: partner.isActive,
    });
    setFormOpen(true);
  };

  const openDebtModal = (partner: PartnerDto) => {
    setOpeningDebtPartner(partner);
    const defaultType: DebtType = partner.partnerType === 'Supplier' ? 'Payable' : 'Receivable';
    debtForm.setFieldsValue({
      debtType: defaultType,
      amount: defaultType === 'Receivable' ? partner.currentReceivable : (partner.currentPayable ?? 0),
      notes: 'Nhập công nợ đầu kỳ',
    });
  };

  const columnOptions: ColumnOption[] = [
    { key: 'code', label: 'Mã đối tác', locked: true },
    { key: 'name', label: 'Tên đối tác', locked: true },
    { key: 'partnerTypeLabel', label: 'Loại' },
    { key: 'phone', label: 'Điện thoại' },
    { key: 'currentReceivable', label: 'Nợ cần thu (KH)' },
    ...(canViewCost ? [{ key: 'currentPayable', label: 'Nợ cần trả (NCC)' }] : []),
    { key: 'isActive', label: 'Trạng thái' },
  ];

  const [visibleColumns, setVisibleColumns] = useState<string[]>(
    columnOptions.map((c) => c.key),
  );

  const columns: ColumnsType<PartnerDto> = [
    {
      title: 'Mã đối tác',
      dataIndex: 'code',
      key: 'code',
      width: 120,
      render: (code: string) => <span className="font-semibold text-[#0070F4]">{code}</span>,
    },
    {
      title: 'Tên đối tác',
      dataIndex: 'name',
      key: 'name',
      render: (name: string, r) => (
        <div>
          <div className="font-medium text-slate-900">{name}</div>
          {r.address && <div className="text-[11px] text-slate-500">{r.address}</div>}
        </div>
      ),
    },
    {
      title: 'Phân loại',
      dataIndex: 'partnerTypeLabel',
      key: 'partnerTypeLabel',
      width: 120,
      render: (label: string, r) => (
        <Tag color={r.partnerType === 'Supplier' ? 'orange' : 'blue'} className="m-0">
          {label}
        </Tag>
      ),
    },
    {
      title: 'Điện thoại',
      dataIndex: 'phone',
      key: 'phone',
      width: 130,
      render: (v: string | null) => v || '—',
    },
    {
      title: <div className="text-right">Nợ cần thu</div>,
      dataIndex: 'currentReceivable',
      key: 'currentReceivable',
      width: 140,
      align: 'right',
      render: (val: number) => renderMoneyCell(val, { strong: val > 0, muted: val === 0 }),
    },
    ...(canViewCost
      ? [
          {
            title: <div className="text-right">Nợ cần trả</div>,
            dataIndex: 'currentPayable',
            key: 'currentPayable',
            width: 140,
            align: 'right' as const,
            render: (val: number | null | undefined) =>
              renderMoneyCell(val ?? 0, { strong: (val ?? 0) > 0, muted: (val ?? 0) === 0 }),
          },
        ]
      : []),
    {
      title: 'Trạng thái',
      dataIndex: 'isActive',
      key: 'isActive',
      width: 110,
      render: (active: boolean) =>
        active ? <Tag color="green" className="m-0">Hoạt động</Tag> : <Tag className="m-0">Ngừng</Tag>,
    },
  ];

  const watchedPartnerType = Form.useWatch('partnerType', form) as PartnerType | undefined;

  return (
    <ManagementPageShell
      title={defaultMode === 'Supplier' ? 'Danh mục Nhà cung cấp' : 'Danh mục Khách hàng'}
      subtitle="Theo dõi thông tin đối tác và số dư công nợ phải thu / phải trả."
      filterTitle="Lọc đối tác"
      onResetFilters={() => {
        setSearch('');
        setPartnerTypeFilter(defaultMode);
        setHasDebtOnly(false);
        setStatusFilter('active');
      }}
      filters={
        <>
          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Phân loại</div>
            <Radio.Group
              value={partnerTypeFilter}
              onChange={(e) => setPartnerTypeFilter(e.target.value)}
              className="flex flex-col gap-1.5"
            >
              <Radio value="Customer" className="text-xs">Khách hàng</Radio>
              <Radio value="Supplier" className="text-xs">Nhà cung cấp</Radio>
              <Radio value="Both" className="text-xs">Vừa KH vừa NCC</Radio>
              <Radio value="ALL" className="text-xs">Tất cả đối tác</Radio>
            </Radio.Group>
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Công nợ</div>
            <Checkbox checked={hasDebtOnly} onChange={(e) => setHasDebtOnly(e.target.checked)}>
              <span className="text-xs">Chỉ hiện đang có nợ</span>
            </Checkbox>
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Trạng thái</div>
            <Radio.Group
              value={statusFilter}
              onChange={(e) => setStatusFilter(e.target.value)}
              className="flex flex-col gap-1.5"
            >
              <Radio value="active" className="text-xs">Đang hoạt động</Radio>
              <Radio value="inactive" className="text-xs">Ngừng hoạt động</Radio>
              <Radio value="all" className="text-xs">Tất cả</Radio>
            </Radio.Group>
          </div>
        </>
      }
      toolbar={
        <TableToolbar
          searchPlaceholder="Tìm theo mã, tên đối tác, SĐT..."
          searchValue={search}
          onSearchChange={setSearch}
          addLabel={defaultMode === 'Supplier' ? 'Thêm Nhà cung cấp' : 'Thêm Khách hàng'}
          onAdd={openCreateModal}
          onExportExcel={() => void apiEndpoints.exportPartnersExcel(queryParams)}
          columnOptions={columnOptions}
          visibleColumnKeys={visibleColumns}
          onVisibleColumnsChange={setVisibleColumns}
        />
      }
    >
      <CompactDataTable<PartnerDto>
        rowKey="id"
        loading={partnersQuery.isLoading}
        columns={columns}
        visibleColumnKeys={visibleColumns}
        dataSource={partnersQuery.data?.items ?? []}
        pagination={{
          current: page,
          pageSize,
          total: partnersQuery.data?.totalCount ?? 0,
          showSizeChanger: true,
          pageSizeOptions: ['20', '50', '100', '200'],
          onChange: (nextPage, nextSize) => {
            setPage(nextSize !== pageSize ? 1 : nextPage);
            setPageSize(nextSize);
          },
        }}
        locale={{ emptyText: 'Chưa có đối tác nào phù hợp bộ lọc.' }}
        expandable={{
          expandedRowRender: (record) => (
            <div className="space-y-3">
              <Descriptions size="small" column={{ xs: 1, sm: 2, md: 3 }}>
                <Descriptions.Item label="Mã số thuế">{record.taxCode || '—'}</Descriptions.Item>
                <Descriptions.Item label="Email">{record.email || '—'}</Descriptions.Item>
                <Descriptions.Item label="Ghi chú">{record.notes || '—'}</Descriptions.Item>
              </Descriptions>
              <Space wrap size={8}>
                {record.partnerType !== 'Supplier' && (
                  <Button
                    size="small"
                    type="primary"
                    icon={<CheckCircleOutlined />}
                    onClick={() => setSettleTarget({ partner: record, debtType: 'Receivable' })}
                  >
                    Thu nợ KH
                  </Button>
                )}
                {canViewCost && record.partnerType !== 'Customer' && (
                  <Button
                    size="small"
                    type="primary"
                    ghost
                    icon={<CheckCircleOutlined />}
                    onClick={() => setSettleTarget({ partner: record, debtType: 'Payable' })}
                  >
                    Trả nợ NCC
                  </Button>
                )}
                {(canViewCost || record.partnerType === 'Customer') && (
                  <Button size="small" icon={<EditOutlined />} onClick={() => openEditModal(record)}>
                    Sửa thông tin
                  </Button>
                )}
                {canManageOpeningDebt && (
                  <>
                    <Button size="small" icon={<DollarOutlined />} onClick={() => openDebtModal(record)}>
                      Nhập công nợ đầu kỳ
                    </Button>
                    <Popconfirm
                      title="Xóa / Ngừng hoạt động đối tác này?"
                      onConfirm={() => deleteMutation.mutate(record.id)}
                    >
                      <Button size="small" danger icon={<DeleteOutlined />}>
                        Xóa / Ngừng
                      </Button>
                    </Popconfirm>
                  </>
                )}
              </Space>
            </div>
          ),
        }}
      />

      <Modal
        title={editingPartner ? `Cập nhật Đối tác (${editingPartner.code})` : 'Thêm Đối tác mới'}
        open={formOpen}
        onCancel={() => setFormOpen(false)}
        onOk={() => form.submit()}
        confirmLoading={createMutation.isPending || updateMutation.isPending}
        okText={editingPartner ? 'Lưu thay đổi' : 'Tạo đối tác'}
        cancelText="Hủy"
        width={640}
      >
        <Form
          form={form}
          layout="vertical"
          className="pt-2"
          onFinish={(vals) => {
            if (editingPartner) {
              updateMutation.mutate({ id: editingPartner.id, payload: vals });
            } else {
              createMutation.mutate(vals);
            }
          }}
        >
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-x-4">
            <Form.Item
              name="code"
              label="Mã đối tác"
              rules={editingPartner ? [{ required: true, message: 'Nhập mã đối tác' }] : []}
            >
              <Input placeholder="Bỏ trống để tự sinh (KH-0001 / NCC-0001)" />
            </Form.Item>

            <Form.Item
              name="partnerType"
              label="Phân loại"
              rules={[{ required: true }]}
            >
              <Select
                disabled={!canViewCost}
                options={
                  canViewCost
                    ? [
                        { value: 'Customer', label: 'Khách hàng' },
                        { value: 'Supplier', label: 'Nhà cung cấp' },
                        { value: 'Both', label: 'Cả Khách hàng & NCC' },
                      ]
                    : [{ value: 'Customer', label: 'Khách hàng' }]
                }
              />
            </Form.Item>

            <Form.Item
              name="name"
              label="Tên đối tác"
              className="sm:col-span-2"
              rules={[{ required: true, message: 'Vui lòng nhập tên đối tác' }]}
            >
              <Input placeholder="VD: Công ty TNHH Xây dựng Minh Phát" />
            </Form.Item>

            <Form.Item name="phone" label="Số điện thoại">
              <Input />
            </Form.Item>

            <Form.Item name="taxCode" label="Mã số thuế">
              <Input />
            </Form.Item>

            <Form.Item name="address" label="Địa chỉ" className="sm:col-span-2">
              <Input />
            </Form.Item>

            {canManageOpeningDebt && !editingPartner && (watchedPartnerType === 'Customer' || watchedPartnerType === 'Both') && (
              <Form.Item name="openingReceivable" label="Nợ phải thu đầu kỳ">
                <CurrencyInput />
              </Form.Item>
            )}

            {canManageOpeningDebt && !editingPartner && (watchedPartnerType === 'Supplier' || watchedPartnerType === 'Both') && (
              <Form.Item name="openingPayable" label="Nợ phải trả đầu kỳ">
                <CurrencyInput />
              </Form.Item>
            )}

            {canManageOpeningDebt && editingPartner && (
              <Form.Item name="isActive" label="Đang hoạt động" valuePropName="checked">
                <Switch />
              </Form.Item>
            )}
          </div>
        </Form>
      </Modal>

      <Modal
        title={openingDebtPartner ? `Công nợ đầu kỳ — ${openingDebtPartner.name}` : 'Công nợ đầu kỳ'}
        open={Boolean(openingDebtPartner)}
        onCancel={() => setOpeningDebtPartner(null)}
        onOk={() => debtForm.submit()}
        confirmLoading={openingDebtMutation.isPending}
        okText="Lưu công nợ"
        cancelText="Hủy"
      >
        <Form
          form={debtForm}
          layout="vertical"
          className="pt-2"
          onFinish={(vals) =>
            openingDebtPartner &&
            openingDebtMutation.mutate({
              id: openingDebtPartner.id,
              debtType: vals.debtType,
              amount: vals.amount,
              notes: vals.notes,
            })
          }
        >
          <Form.Item name="debtType" label="Loại công nợ" rules={[{ required: true }]}>
            <Select
              options={[
                ...(openingDebtPartner?.partnerType !== 'Supplier'
                  ? [{ value: 'Receivable', label: 'Nợ cần thu (Khách hàng nợ ta)' }]
                  : []),
                ...(openingDebtPartner?.partnerType !== 'Customer'
                  ? [{ value: 'Payable', label: 'Nợ cần trả (Ta nợ Nhà cung cấp)' }]
                  : []),
              ]}
            />
          </Form.Item>
          <Form.Item name="amount" label="Số tiền đầu kỳ" rules={[{ required: true }]}>
            <CurrencyInput />
          </Form.Item>
          <Form.Item name="notes" label="Ghi chú">
            <Input />
          </Form.Item>
        </Form>
      </Modal>
      <DebtSettlementModal
        partner={settleTarget?.partner ?? null}
        initialDebtType={settleTarget?.debtType ?? 'Receivable'}
        open={Boolean(settleTarget)}
        onClose={() => setSettleTarget(null)}
      />
    </ManagementPageShell>
  );
}
