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
  Spin,
  Table,
  Tag,
  Tooltip,
  message,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  CheckCircleOutlined,
  DeleteOutlined,
  EditOutlined,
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
  StocktakeDetailDto,
  StocktakeItemDto,
  StocktakeSummaryDto,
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
    return <Tag color="green" className="m-0">Đã cân bằng kho</Tag>;
  }
  if (status === 'Cancelled') {
    return <Tag color="default" className="m-0">Đã hủy</Tag>;
  }
  return <Tag color="blue" className="m-0">Phiếu tạm</Tag>;
}

function renderVarianceTag(qty: number) {
  if (qty > 0) {
    return <span className="tabular-nums font-semibold text-emerald-700">+{formatQty(qty)}</span>;
  }
  if (qty < 0) {
    return <span className="tabular-nums font-semibold text-amber-700">{formatQty(qty)}</span>;
  }
  return <span className="tabular-nums text-slate-400">0</span>;
}

function ExpandedStocktakeRow({
  stocktakeId,
  canViewCost,
  canManage,
  currentLockDate,
  onEditDraft,
  onCompleteDraft,
  onDeleteStocktake,
  onRequestCancel,
  completing,
  deleting,
}: {
  stocktakeId: string;
  canViewCost: boolean;
  canManage: boolean;
  currentLockDate?: string | null;
  onEditDraft: (id: string) => void;
  onCompleteDraft: (id: string) => void;
  onDeleteStocktake: (id: string) => void;
  onRequestCancel: (detail: StocktakeDetailDto) => void;
  completing: boolean;
  deleting: boolean;
}) {
  const detailQuery = useQuery({
    queryKey: ['stocktake-detail', stocktakeId],
    queryFn: () => apiEndpoints.getStocktakeById(stocktakeId),
  });

  if (detailQuery.isLoading) {
    return (
      <div className="py-4 flex justify-center">
        <Spin size="small" tip="Đang tải chi tiết phiếu kiểm kê..." />
      </div>
    );
  }

  const detail: StocktakeDetailDto | undefined = detailQuery.data;
  if (!detail) {
    return <div className="text-xs text-slate-500">Không tải được chi tiết phiếu kiểm kê.</div>;
  }

  const isLocked = isDateInLockedPeriod(detail.stocktakeDate, currentLockDate);
  const lockMsg = isLocked
    ? `Chứng từ thuộc kỳ đã khóa sổ (đến hết ${formatLockDateVn(currentLockDate)}).`
    : undefined;

  const itemColumns: ColumnsType<StocktakeItemDto> = [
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
      title: <div className="text-right">Tồn sổ sách</div>,
      dataIndex: 'systemQty',
      key: 'systemQty',
      width: 105,
      align: 'right',
      render: (v: number) => renderQtyCell(v),
    },
    {
      title: <div className="text-right">Tồn thực tế</div>,
      dataIndex: 'actualQty',
      key: 'actualQty',
      width: 105,
      align: 'right',
      render: (v: number) => <span className="tabular-nums font-semibold text-slate-900">{formatQty(v)}</span>,
    },
    {
      title: <div className="text-right">Chênh lệch</div>,
      dataIndex: 'varianceQty',
      key: 'varianceQty',
      width: 105,
      align: 'right',
      render: (v: number) => renderVarianceTag(v),
    },
    ...(canViewCost
      ? ([
          {
            title: <div className="text-right">Đơn giá vốn</div>,
            dataIndex: 'unitCost',
            key: 'unitCost',
            width: 120,
            align: 'right',
            render: (v?: number | null) => (
              <span className="tabular-nums">{formatUnitPrice(v)}</span>
            ),
          },
          {
            title: <div className="text-right">Giá trị lệch</div>,
            dataIndex: 'varianceValue',
            key: 'varianceValue',
            width: 130,
            align: 'right',
            render: (v?: number | null) => {
              const val = v ?? 0;
              if (val > 0) {
                return <span className="tabular-nums font-semibold text-emerald-700">+{formatVnd(val)}</span>;
              }
              if (val < 0) {
                return <span className="tabular-nums font-semibold text-amber-700">{formatVnd(val)}</span>;
              }
              return renderMoneyCell(0, { muted: true });
            },
          },
        ] as ColumnsType<StocktakeItemDto>)
      : []),
    {
      title: 'Ghi chú',
      dataIndex: 'notes',
      key: 'notes',
      render: (v: string | null) => <span className="text-xs text-slate-600">{v || '—'}</span>,
    },
  ];

  return (
    <div className="bg-white border border-slate-200 rounded p-3 space-y-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <Descriptions size="small" column={{ xs: 1, sm: 3, lg: 4 }} className="flex-1">
          <Descriptions.Item label="Mã phiếu">{detail.code}</Descriptions.Item>
          <Descriptions.Item label="Ngày kiểm kê">{formatDateTime(detail.stocktakeDate)}</Descriptions.Item>
          <Descriptions.Item label="Người tạo">{detail.createdBy}</Descriptions.Item>
          <Descriptions.Item label="Trạng thái">{renderStatusTag(detail.status)}</Descriptions.Item>
          <Descriptions.Item label="Tổng SL tăng">
            <span className="font-semibold text-emerald-700 tabular-nums">
              +{formatQty(detail.totalIncreaseQty)}
            </span>
          </Descriptions.Item>
          <Descriptions.Item label="Tổng SL giảm">
            <span className="font-semibold text-amber-700 tabular-nums">
              -{formatQty(detail.totalDecreaseQty)}
            </span>
          </Descriptions.Item>
          {canViewCost && (
            <Descriptions.Item label="Giá trị chênh lệch ròng">
              <span className="font-semibold tabular-nums text-[#0070F4]">
                {formatVnd(detail.netVarianceValue ?? 0)}
              </span>
            </Descriptions.Item>
          )}
          <Descriptions.Item label="Ghi chú">{detail.notes || '—'}</Descriptions.Item>
          {detail.status === 'Cancelled' && (
            <Descriptions.Item label="Lý do hủy" span={2}>
              <span className="text-red-600">
                {detail.cancelReason || '—'} ({detail.cancelledBy} · {formatDateTime(detail.cancelledAt)})
              </span>
            </Descriptions.Item>
          )}
        </Descriptions>
      </div>

      <Table<StocktakeItemDto>
        size="small"
        bordered
        rowKey="id"
        pagination={false}
        columns={itemColumns}
        dataSource={detail.items}
        className="findesk-compact-table"
      />

      {canManage && (
        <div className="flex flex-wrap items-center justify-end gap-2 pt-1">
          {detail.status === 'Draft' && (
            <>
              <Tooltip title={lockMsg}>
                <Button
                  size="small"
                  icon={<EditOutlined />}
                  disabled={isLocked}
                  onClick={() => onEditDraft(detail.id)}
                >
                  Sửa phiếu tạm
                </Button>
              </Tooltip>

              <Popconfirm
                title={`Hoàn thành & cân bằng kho theo phiếu ${detail.code}?`}
                description="Hệ thống sẽ ghi nhận chênh lệch vào sổ kho và tự động tính lại giá vốn MAC nếu cần."
                okText="Cân bằng kho"
                cancelText="Hủy"
                disabled={isLocked}
                onConfirm={() => onCompleteDraft(detail.id)}
              >
                <Tooltip title={lockMsg}>
                  <Button
                    size="small"
                    type="primary"
                    icon={<CheckCircleOutlined />}
                    loading={completing}
                    disabled={isLocked}
                  >
                    Cân bằng kho
                  </Button>
                </Tooltip>
              </Popconfirm>
            </>
          )}

          {detail.status === 'Completed' && (
            <Tooltip title={lockMsg}>
              <Button
                size="small"
                danger
                icon={<StopOutlined />}
                disabled={isLocked}
                onClick={() => onRequestCancel(detail)}
              >
                Hủy phiếu kiểm kê
              </Button>
            </Tooltip>
          )}

          <Popconfirm
            title={`Xóa vĩnh viễn phiếu kiểm kê ${detail.code}?`}
            description={
              detail.status === 'Completed'
                ? 'Hành động này sẽ hoàn tác biến động kho và tính lại giá vốn MAC cho các sản phẩm liên quan.'
                : 'Phiếu sẽ bị xóa khỏi hệ thống.'
            }
            okText="Xóa"
            cancelText="Đóng"
            okButtonProps={{ danger: true }}
            disabled={isLocked}
            onConfirm={() => onDeleteStocktake(detail.id)}
          >
            <Tooltip title={lockMsg}>
              <Button
                size="small"
                danger
                icon={<DeleteOutlined />}
                loading={deleting}
                disabled={isLocked}
              >
                Xóa phiếu
              </Button>
            </Tooltip>
          </Popconfirm>
        </div>
      )}
    </div>
  );
}

export function StocktakesPage() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const user = useAuthStore((s) => s.user);
  const canViewCost = Boolean(user?.canViewCostAndProfit);
  const canManage = user?.role === 'Admin' || user?.role === 'Accountant';

  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs] | null>(null);
  const [statusFilter, setStatusFilter] = useState<InvoiceStatus | 'ALL'>('ALL');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);

  const [cancelTarget, setCancelTarget] = useState<StocktakeDetailDto | null>(null);
  const [cancelReason, setCancelReason] = useState('');

  const columnOptions: ColumnOption[] = useMemo(
    () => [
      { key: 'code', label: 'Mã phiếu', locked: true },
      { key: 'stocktakeDate', label: 'Ngày kiểm kê' },
      { key: 'itemCount', label: 'Số mặt hàng' },
      { key: 'totalIncreaseQty', label: 'SL tăng (+)' },
      { key: 'totalDecreaseQty', label: 'SL giảm (-)' },
      ...(canViewCost ? [{ key: 'netVarianceValue', label: 'Chênh lệch giá trị' }] : []),
      { key: 'status', label: 'Trạng thái' },
      { key: 'createdBy', label: 'Người tạo' },
    ],
    [canViewCost],
  );

  const [visibleColumns, setVisibleColumns] = useState<string[]>([
    'code',
    'stocktakeDate',
    'itemCount',
    'totalIncreaseQty',
    'totalDecreaseQty',
    'netVarianceValue',
    'status',
    'createdBy',
  ]);

  const queryParams = useMemo(
    () => ({
      fromDate: dateRange ? dateRange[0].startOf('day').toISOString() : undefined,
      toDate: dateRange ? dateRange[1].endOf('day').toISOString() : undefined,
      status: statusFilter === 'ALL' ? undefined : statusFilter,
      search: search.trim() || undefined,
      page,
      pageSize,
    }),
    [dateRange, statusFilter, search, page, pageSize],
  );

  const stocktakesQuery = useQuery({
    queryKey: ['stocktakes', queryParams],
    queryFn: () => apiEndpoints.getStocktakes(queryParams),
  });

  const periodLockQuery = useQuery({
    queryKey: ['period-lock-status'],
    queryFn: apiEndpoints.getPeriodLockStatus,
  });

  const invalidateRelated = () => {
    void queryClient.invalidateQueries({ queryKey: ['stocktakes'] });
    void queryClient.invalidateQueries({ queryKey: ['stocktake-detail'] });
    void queryClient.invalidateQueries({ queryKey: ['products'] });
    void queryClient.invalidateQueries({ queryKey: ['products-quick-search'] });
    void queryClient.invalidateQueries({ queryKey: ['inventory-summary-report'] });
    void queryClient.invalidateQueries({ queryKey: ['product-stock-card'] });
  };

  const completeMutation = useMutation({
    mutationFn: (id: string) => apiEndpoints.completeStocktake(id),
    onSuccess: (res) => {
      invalidateRelated();
      message.success(`Đã hoàn thành phiếu kiểm kê ${res.code} và cân bằng kho.`);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => apiEndpoints.deleteStocktake(id),
    onSuccess: () => {
      invalidateRelated();
      message.success('Đã xóa phiếu kiểm kê kho.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const cancelMutation = useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) =>
      apiEndpoints.cancelStocktake(id, reason),
    onSuccess: (res) => {
      invalidateRelated();
      setCancelTarget(null);
      setCancelReason('');
      message.success(`Đã hủy phiếu kiểm kê ${res.code} và tính lại tồn kho / MAC.`);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const columns: ColumnsType<StocktakeSummaryDto> = useMemo(() => {
    const base: ColumnsType<StocktakeSummaryDto> = [
      {
        title: 'Mã phiếu',
        dataIndex: 'code',
        key: 'code',
        width: 145,
        render: (code: string) => <span className="font-semibold text-[#0070F4]">{code}</span>,
      },
      {
        title: 'Ngày kiểm kê',
        dataIndex: 'stocktakeDate',
        key: 'stocktakeDate',
        width: 140,
        render: (d: string) => <span className="tabular-nums text-xs">{formatDateTime(d)}</span>,
      },
      {
        title: <div className="text-right">Số mặt hàng</div>,
        dataIndex: 'itemCount',
        key: 'itemCount',
        width: 115,
        align: 'right',
        render: (count: number, row) => (
          <span className="tabular-nums text-xs">
            <strong>{count}</strong>
            <span className="text-slate-400 ml-1">
              (+{row.increaseItemCount}/-{row.decreaseItemCount})
            </span>
          </span>
        ),
      },
      {
        title: <div className="text-right">SL tăng (+)</div>,
        dataIndex: 'totalIncreaseQty',
        key: 'totalIncreaseQty',
        width: 105,
        align: 'right',
        render: (v: number) =>
          v > 0 ? (
            <span className="tabular-nums font-semibold text-emerald-700">+{formatQty(v)}</span>
          ) : (
            <span className="tabular-nums text-slate-400">0</span>
          ),
      },
      {
        title: <div className="text-right">SL giảm (-)</div>,
        dataIndex: 'totalDecreaseQty',
        key: 'totalDecreaseQty',
        width: 105,
        align: 'right',
        render: (v: number) =>
          v > 0 ? (
            <span className="tabular-nums font-semibold text-amber-700">-{formatQty(v)}</span>
          ) : (
            <span className="tabular-nums text-slate-400">0</span>
          ),
      },
    ];

    if (canViewCost) {
      base.push({
        title: <div className="text-right">Chênh lệch giá trị</div>,
        dataIndex: 'netVarianceValue',
        key: 'netVarianceValue',
        width: 140,
        align: 'right',
        render: (v?: number | null) => {
          const val = v ?? 0;
          if (val > 0) {
            return <span className="tabular-nums font-semibold text-emerald-700">+{formatVnd(val)}</span>;
          }
          if (val < 0) {
            return <span className="tabular-nums font-semibold text-amber-700">{formatVnd(val)}</span>;
          }
          return renderMoneyCell(0, { muted: true });
        },
      });
    }

    base.push(
      {
        title: 'Trạng thái',
        dataIndex: 'status',
        key: 'status',
        width: 135,
        render: (status: InvoiceStatus) => renderStatusTag(status),
      },
      {
        title: 'Người tạo',
        dataIndex: 'createdBy',
        key: 'createdBy',
        width: 110,
      },
    );

    return base;
  }, [canViewCost]);

  return (
    <ManagementPageShell
      title="Phiếu Kiểm kê & Điều chỉnh kho"
      subtitle="Kiểm đếm tồn kho thực tế, ghi nhận chênh lệch thừa/thiếu và tự động đồng bộ sổ kho & giá vốn MAC."
      filterTitle="Lọc Phiếu kiểm kê"
      onResetFilters={() => {
        setDateRange(null);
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
              <Radio value="Completed" className="text-xs">Đã cân bằng kho</Radio>
              <Radio value="Draft" className="text-xs">Phiếu tạm</Radio>
              <Radio value="Cancelled" className="text-xs">Đã hủy</Radio>
            </Radio.Group>
          </div>
        </>
      }
      toolbar={
        <TableToolbar
          searchPlaceholder="Tìm theo mã phiếu (KK-...), mã SKU, tên hàng, ghi chú..."
          searchValue={search}
          onSearchChange={(val) => {
            setSearch(val);
            setPage(1);
          }}
          addLabel="Tạo phiếu kiểm kê"
          onAdd={canManage ? () => navigate('/stocktakes/new') : undefined}
          columnOptions={columnOptions}
          visibleColumnKeys={visibleColumns}
          onVisibleColumnsChange={setVisibleColumns}
        />
      }
    >
      <CompactDataTable<StocktakeSummaryDto>
        rowKey="id"
        loading={stocktakesQuery.isLoading}
        columns={columns}
        visibleColumnKeys={visibleColumns}
        dataSource={stocktakesQuery.data?.items ?? []}
        pagination={{
          current: page,
          pageSize,
          total: stocktakesQuery.data?.totalCount ?? 0,
          onChange: (nextPage, nextSize) => {
            setPage(nextPage);
            setPageSize(nextSize);
          },
        }}
        locale={{ emptyText: 'Chưa có phiếu kiểm kê kho nào phù hợp bộ lọc.' }}
        expandable={{
          expandedRowRender: (record) => (
            <ExpandedStocktakeRow
              stocktakeId={record.id}
              canViewCost={canViewCost}
              canManage={canManage}
              currentLockDate={periodLockQuery.data?.currentLockDate}
              onEditDraft={(id) => navigate(`/stocktakes/${id}/edit`)}
              onCompleteDraft={(id) => completeMutation.mutate(id)}
              onDeleteStocktake={(id) => deleteMutation.mutate(id)}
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
        title={cancelTarget ? `Hủy phiếu kiểm kê ${cancelTarget.code}` : 'Hủy phiếu kiểm kê'}
        open={Boolean(cancelTarget)}
        onCancel={() => setCancelTarget(null)}
        okText="Xác nhận hủy phiếu & Tính lại kho"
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
            message="Cảnh báo hoàn tác tồn kho & giá vốn"
            description="Hệ thống sẽ hủy bút toán kiểm kê kho tương ứng và tự động tính lại tồn kho, giá vốn MAC cho các giao dịch phát sinh từ thời điểm kiểm kê đến hiện tại."
          />
          <div>
            <label className="block text-xs font-semibold text-slate-700 mb-1">
              Lý do hủy phiếu <span className="text-red-500">*</span>
            </label>
            <Input.TextArea
              rows={3}
              placeholder="Nhập lý do hủy phiếu kiểm kê (bắt buộc)..."
              value={cancelReason}
              onChange={(e) => setCancelReason(e.target.value)}
            />
          </div>
        </div>
      </Modal>
    </ManagementPageShell>
  );
}
