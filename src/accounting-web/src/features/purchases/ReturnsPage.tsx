import { useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import {
  Alert,
  DatePicker,
  Descriptions,
  Select,
  Spin,
  Table,
  Tabs,
  Tag,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import type { Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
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
} from '../../types/api';
import {
  formatDateTime,
  formatQty,
  formatUnitPrice,
  formatVnd,
} from '../../utils/formatters';

function ExpandedReturnRow({
  returnId,
  canViewCost,
}: {
  returnId: string;
  canViewCost: boolean;
}) {
  const detailQuery = useQuery({
    queryKey: ['purchase-return-detail', returnId],
    queryFn: () => apiEndpoints.getPurchaseReturnById(returnId),
  });

  if (detailQuery.isLoading) {
    return (
      <div className="py-4 flex justify-center">
        <Spin size="small" tip="Đang tải chi tiết phiếu trả hàng..." />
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

export function ReturnsPage() {
  const navigate = useNavigate();
  const user = useAuthStore((s) => s.user);
  const canViewCost = Boolean(user?.canViewCostAndProfit);
  const canManagePurchases = user?.role === 'Admin' || user?.role === 'Accountant';

  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs] | null>(null);
  const [supplierId, setSupplierId] = useState<string | undefined>(undefined);
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [visibleColumns, setVisibleColumns] = useState<string[]>([
    'code',
    'returnDate',
    'purchaseInvoiceCode',
    'supplierName',
    'totalQuantity',
    'totalAmount',
    'refundedAmount',
    'status',
  ]);

  const suppliersQuery = useQuery({
    queryKey: ['partners', 'suppliers-returns-filter'],
    queryFn: () => apiEndpoints.getPartners({ partnerType: 'Supplier', isActive: true }),
  });

  const returnsQuery = useQuery({
    queryKey: [
      'purchase-returns',
      {
        from: dateRange?.[0]?.toISOString(),
        to: dateRange?.[1]?.toISOString(),
        supplierId,
        search,
        page,
        pageSize,
      },
    ],
    queryFn: () =>
      apiEndpoints.getPurchaseReturns({
        fromDate: dateRange?.[0]?.startOf('day').toISOString(),
        toDate: dateRange?.[1]?.endOf('day').toISOString(),
        supplierId,
        search: search || undefined,
        page,
        pageSize,
      }),
  });

  const columnOptions: ColumnOption[] = useMemo(() => {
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

  const columns: ColumnsType<PurchaseReturnSummaryDto> = useMemo(() => {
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

  return (
    <ManagementPageShell
      title="Trả hàng Nhập (Nhà cung cấp)"
      subtitle={`Xuất trả hàng nhập theo đúng giá vốn lô gốc, giảm công nợ NCC hoặc thu tiền hoàn và tự động cập nhật Giá vốn MAC. Tổng cộng ${formatVnd(
        (returnsQuery.data?.items ?? []).reduce((acc, x) => acc + (x.totalAmount ?? 0), 0),
      )} trang hiện tại.`}
      filterTitle="Lọc Phiếu trả"
      onResetFilters={() => {
        setDateRange(null);
        setSupplierId(undefined);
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

          <Alert
            type="info"
            showIcon
            className="text-[11px]"
            message="Khách trả hàng bán (Sales Return) sẽ mở ở Phase 4 — Sprint 6 cùng nghiệp vụ Bán hàng."
          />
        </>
      }
      toolbar={
        <TableToolbar
          searchPlaceholder="Tìm theo mã phiếu trả (THN-...), mã phiếu nhập gốc, tên NCC..."
          searchValue={search}
          onSearchChange={(val) => {
            setSearch(val);
            setPage(1);
          }}
          addLabel="Trả hàng nhập"
          onAdd={canManagePurchases ? () => navigate('/returns/purchases/new') : undefined}
          columnOptions={columnOptions}
          visibleColumnKeys={visibleColumns}
          onVisibleColumnsChange={setVisibleColumns}
        />
      }
    >
      <CompactDataTable<PurchaseReturnSummaryDto>
        rowKey="id"
        loading={returnsQuery.isLoading}
        columns={columns}
        visibleColumnKeys={visibleColumns}
        dataSource={returnsQuery.data?.items ?? []}
        pagination={{
          current: page,
          pageSize,
          total: returnsQuery.data?.totalCount ?? 0,
          onChange: (nextPage, nextSize) => {
            setPage(nextPage);
            setPageSize(nextSize);
          },
        }}
        locale={{ emptyText: 'Chưa có phiếu trả hàng nhập nào phù hợp bộ lọc.' }}
        expandable={{
          expandedRowRender: (record) => (
            <ExpandedReturnRow returnId={record.id} canViewCost={canViewCost} />
          ),
        }}
      />
    </ManagementPageShell>
  );
}
