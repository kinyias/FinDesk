import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import {
  Button,
  Card,
  Checkbox,
  DatePicker,
  Drawer,
  Select,
  Spin,
  Table,
  Tag,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  CheckCircleOutlined,
  DownloadOutlined,
  ProfileOutlined,
} from '@ant-design/icons';
import dayjs, { type Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import {
  renderMoneyCell,
  renderQtyCell,
} from '../../components/layout/CompactDataTable';
import { ManagementPageShell } from '../../components/layout/ManagementPageShell';
import { TableToolbar } from '../../components/layout/TableToolbar';
import { useAuthStore } from '../../stores/useAuthStore';
import type {
  InventorySummaryRowDto,
  StockCardEntryDto,
} from '../../types/api';
import {
  formatDateTime,
  formatQty,
  formatUnitPrice,
  formatVnd,
} from '../../utils/formatters';

export function InventoryReportPage() {
  const user = useAuthStore((s) => s.user);
  const canViewCost = Boolean(user?.canViewCostAndProfit);

  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs]>([
    dayjs().startOf('month'),
    dayjs().endOf('day'),
  ]);
  const [categoryId, setCategoryId] = useState<string | undefined>(undefined);
  const [onlyWithActivity, setOnlyWithActivity] = useState(false);
  const [search, setSearch] = useState('');

  const [selectedProductRow, setSelectedProductRow] = useState<InventorySummaryRowDto | null>(null);

  const categoriesQuery = useQuery({
    queryKey: ['categories-report-filter'],
    queryFn: () => apiEndpoints.getCategories(false),
  });

  const queryParams = useMemo(
    () => ({
      fromDate: dateRange[0].startOf('day').toISOString(),
      toDate: dateRange[1].endOf('day').toISOString(),
      categoryId,
      onlyWithActivity,
      search: search.trim() || undefined,
    }),
    [dateRange, categoryId, onlyWithActivity, search],
  );

  const summaryQuery = useQuery({
    queryKey: ['inventory-summary-report', queryParams],
    queryFn: () => apiEndpoints.getInventorySummaryReport(queryParams),
  });

  const stockCardQuery = useQuery({
    queryKey: [
      'product-stock-card',
      selectedProductRow?.productId,
      queryParams.fromDate,
      queryParams.toDate,
    ],
    queryFn: () =>
      apiEndpoints.getProductStockCard(selectedProductRow!.productId, {
        fromDate: queryParams.fromDate,
        toDate: queryParams.toDate,
      }),
    enabled: Boolean(selectedProductRow?.productId),
  });

  const columns: ColumnsType<InventorySummaryRowDto> = useMemo(() => {
    const baseCols: ColumnsType<InventorySummaryRowDto> = [
      {
        title: 'Mã SKU',
        dataIndex: 'sku',
        key: 'sku',
        width: 115,
        fixed: 'left',
        render: (sku: string, row) => (
          <button
            type="button"
            className="font-semibold text-[#0070F4] hover:underline bg-transparent border-0 p-0 cursor-pointer"
            onClick={() => setSelectedProductRow(row)}
          >
            {sku}
          </button>
        ),
      },
      {
        title: 'Tên hàng hóa',
        dataIndex: 'productName',
        key: 'productName',
        width: 220,
        render: (name: string, row) => (
          <button
            type="button"
            className="text-left bg-transparent border-0 p-0 cursor-pointer group"
            onClick={() => setSelectedProductRow(row)}
          >
            <div className="font-medium text-slate-900 group-hover:text-[#0070F4]">{name}</div>
            <div className="text-[11px] text-slate-500">
              {row.unitName}
              {row.categoryName ? ` · ${row.categoryName}` : ''}
            </div>
          </button>
        ),
      },
    ];

    if (canViewCost) {
      baseCols.push(
        {
          title: 'Tồn đầu kỳ',
          children: [
            {
              title: <div className="text-right">SL</div>,
              dataIndex: 'openingQty',
              key: 'openingQty',
              width: 85,
              align: 'right',
              render: (v: number) => renderQtyCell(v),
            },
            {
              title: <div className="text-right">Giá trị</div>,
              dataIndex: 'openingValue',
              key: 'openingValue',
              width: 115,
              align: 'right',
              render: (v?: number | null) => renderMoneyCell(v, { muted: (v ?? 0) === 0 }),
            },
          ],
        },
        {
          title: 'Nhập trong kỳ',
          children: [
            {
              title: <div className="text-right">SL</div>,
              dataIndex: 'inQty',
              key: 'inQty',
              width: 85,
              align: 'right',
              render: (v: number) => renderQtyCell(v),
            },
            {
              title: <div className="text-right">Giá trị</div>,
              dataIndex: 'inValue',
              key: 'inValue',
              width: 115,
              align: 'right',
              render: (v?: number | null) => renderMoneyCell(v, { muted: (v ?? 0) === 0 }),
            },
          ],
        },
        {
          title: 'Xuất trong kỳ',
          children: [
            {
              title: <div className="text-right">SL</div>,
              dataIndex: 'outQty',
              key: 'outQty',
              width: 85,
              align: 'right',
              render: (v: number) => renderQtyCell(v),
            },
            {
              title: <div className="text-right">Giá trị</div>,
              dataIndex: 'outValue',
              key: 'outValue',
              width: 115,
              align: 'right',
              render: (v?: number | null) => renderMoneyCell(v, { muted: (v ?? 0) === 0 }),
            },
          ],
        },
        {
          title: 'Tồn cuối kỳ',
          children: [
            {
              title: <div className="text-right">SL</div>,
              dataIndex: 'closingQty',
              key: 'closingQty',
              width: 85,
              align: 'right',
              render: (v: number) => (
                <span className="tabular-nums font-bold text-[#0070F4]">{formatQty(v)}</span>
              ),
            },
            {
              title: <div className="text-right">Giá trị</div>,
              dataIndex: 'closingValue',
              key: 'closingValue',
              width: 120,
              align: 'right',
              render: (v?: number | null) => renderMoneyCell(v, { strong: true }),
            },
          ],
        },
      );
    } else {
      baseCols.push(
        {
          title: <div className="text-right">Tồn đầu (SL)</div>,
          dataIndex: 'openingQty',
          key: 'openingQty',
          width: 110,
          align: 'right',
          render: (v: number) => renderQtyCell(v),
        },
        {
          title: <div className="text-right">Nhập (SL)</div>,
          dataIndex: 'inQty',
          key: 'inQty',
          width: 105,
          align: 'right',
          render: (v: number) => renderQtyCell(v),
        },
        {
          title: <div className="text-right">Xuất (SL)</div>,
          dataIndex: 'outQty',
          key: 'outQty',
          width: 105,
          align: 'right',
          render: (v: number) => renderQtyCell(v),
        },
        {
          title: <div className="text-right">Tồn cuối (SL)</div>,
          dataIndex: 'closingQty',
          key: 'closingQty',
          width: 115,
          align: 'right',
          render: (v: number) => (
            <span className="tabular-nums font-bold text-[#0070F4]">{formatQty(v)}</span>
          ),
        },
      );
    }

    baseCols.push({
      title: '',
      key: 'card',
      width: 95,
      align: 'right',
      render: (_: unknown, row) => (
        <Button
          size="small"
          type="link"
          icon={<ProfileOutlined />}
          onClick={() => setSelectedProductRow(row)}
        >
          Thẻ kho
        </Button>
      ),
    });

    return baseCols;
  }, [canViewCost]);

  const cardColumns: ColumnsType<StockCardEntryDto> = useMemo(() => {
    const base: ColumnsType<StockCardEntryDto> = [
      {
        title: 'Ngày chứng từ',
        dataIndex: 'transactionDate',
        key: 'transactionDate',
        width: 135,
        render: (d: string) => (
          <span className="tabular-nums text-xs text-slate-600">{formatDateTime(d)}</span>
        ),
      },
      {
        title: 'Mã chứng từ',
        dataIndex: 'refCode',
        key: 'refCode',
        width: 145,
        render: (code: string, r) => (
          <div>
            <div className="font-semibold text-[#0070F4]">{code}</div>
            <div className="text-[11px] text-slate-500">{r.refTypeLabel}</div>
          </div>
        ),
      },
      {
        title: <div className="text-right">SL Nhập</div>,
        dataIndex: 'inQty',
        key: 'inQty',
        width: 85,
        align: 'right',
        render: (v: number) =>
          v > 0 ? (
            <span className="tabular-nums text-emerald-700 font-medium">+{formatQty(v)}</span>
          ) : (
            <span className="tabular-nums text-slate-400">0</span>
          ),
      },
      {
        title: <div className="text-right">SL Xuất</div>,
        dataIndex: 'outQty',
        key: 'outQty',
        width: 85,
        align: 'right',
        render: (v: number) =>
          v > 0 ? (
            <span className="tabular-nums text-amber-700 font-medium">-{formatQty(v)}</span>
          ) : (
            <span className="tabular-nums text-slate-400">0</span>
          ),
      },
      {
        title: <div className="text-right">Tồn sau GD</div>,
        dataIndex: 'balanceQtyAfter',
        key: 'balanceQtyAfter',
        width: 95,
        align: 'right',
        render: (v: number) => (
          <span className="tabular-nums font-bold text-slate-900">{formatQty(v)}</span>
        ),
      },
    ];

    if (canViewCost) {
      base.push(
        {
          title: <div className="text-right">Đơn giá vốn</div>,
          dataIndex: 'unitCost',
          key: 'unitCost',
          width: 115,
          align: 'right',
          render: (v?: number | null) =>
            v !== undefined && v !== null ? (
              <span className="tabular-nums text-xs">{formatUnitPrice(v)}</span>
            ) : (
              '—'
            ),
        },
        {
          title: <div className="text-right">MAC sau GD</div>,
          dataIndex: 'avgCostAfter',
          key: 'avgCostAfter',
          width: 115,
          align: 'right',
          render: (v?: number | null) =>
            v !== undefined && v !== null ? (
              <span className="tabular-nums text-xs font-medium">{formatUnitPrice(v)}</span>
            ) : (
              '—'
            ),
        },
      );
    }

    base.push({
      title: 'Diễn giải',
      dataIndex: 'notes',
      key: 'notes',
      render: (n: string | null) => <span className="text-xs text-slate-600">{n || '—'}</span>,
    });

    return base;
  }, [canViewCost]);

  const report = summaryQuery.data;
  const stockCard = stockCardQuery.data;

  return (
    <ManagementPageShell
      title="Báo cáo Xuất – Nhập – Tồn & Thẻ kho"
      subtitle="Tổng hợp số lượng và giá trị tồn kho theo kỳ từ Sổ kho Ledger; nhấn từng mã hàng để tra soát Thẻ kho chi tiết."
      filterTitle="Lọc Tồn kho"
      onResetFilters={() => {
        setDateRange([dayjs().startOf('month'), dayjs().endOf('day')]);
        setCategoryId(undefined);
        setOnlyWithActivity(false);
        setSearch('');
      }}
      filters={
        <>
          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Khoảng ngày</div>
            <DatePicker.RangePicker
              size="small"
              allowClear={false}
              className="w-full"
              format="DD/MM/YYYY"
              value={dateRange}
              onChange={(vals) => {
                if (vals && vals[0] && vals[1]) {
                  setDateRange([vals[0], vals[1]]);
                }
              }}
            />
            <div className="flex flex-wrap gap-1 mt-2">
              <Button
                size="small"
                onClick={() => setDateRange([dayjs().startOf('month'), dayjs().endOf('day')])}
              >
                Tháng này
              </Button>
              <Button
                size="small"
                onClick={() => setDateRange([dayjs().startOf('year'), dayjs().endOf('day')])}
              >
                Năm nay
              </Button>
            </div>
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Nhóm hàng hóa</div>
            <Select
              allowClear
              showSearch
              size="small"
              className="w-full"
              optionFilterProp="label"
              placeholder="Tất cả nhóm hàng"
              value={categoryId}
              onChange={setCategoryId}
              options={(categoriesQuery.data ?? []).map((c) => ({
                value: c.id,
                label: c.name,
              }))}
            />
          </div>

          <div>
            <Checkbox
              checked={onlyWithActivity}
              onChange={(e) => setOnlyWithActivity(e.target.checked)}
              className="text-xs text-slate-700"
            >
              Chỉ hiện hàng có tồn hoặc phát sinh
            </Checkbox>
          </div>
        </>
      }
      toolbar={
        <div className="space-y-3">
          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3">
            <Card size="small" className="border-slate-200">
              <div className="text-xs text-slate-500">Tồn đầu kỳ</div>
              <div className="text-base font-bold text-slate-800 tabular-nums mt-0.5">
                {formatQty(report?.totalOpeningQty ?? 0)}
              </div>
              {canViewCost && (
                <div className="text-xs text-slate-500 tabular-nums">
                  {formatVnd(report?.totalOpeningValue ?? 0)}
                </div>
              )}
            </Card>
            <Card size="small" className="border-slate-200">
              <div className="text-xs text-slate-500">Nhập trong kỳ</div>
              <div className="text-base font-bold text-emerald-700 tabular-nums mt-0.5">
                +{formatQty(report?.totalInQty ?? 0)}
              </div>
              {canViewCost && (
                <div className="text-xs text-emerald-700 tabular-nums">
                  {formatVnd(report?.totalInValue ?? 0)}
                </div>
              )}
            </Card>
            <Card size="small" className="border-slate-200">
              <div className="text-xs text-slate-500">Xuất trong kỳ</div>
              <div className="text-base font-bold text-amber-700 tabular-nums mt-0.5">
                -{formatQty(report?.totalOutQty ?? 0)}
              </div>
              {canViewCost && (
                <div className="text-xs text-amber-700 tabular-nums">
                  {formatVnd(report?.totalOutValue ?? 0)}
                </div>
              )}
            </Card>
            <Card size="small" className="border-slate-200">
              <div className="flex items-center justify-between">
                <span className="text-xs text-slate-500">Tồn cuối kỳ</span>
                {report?.isReconciled && (
                  <Tag color="green" icon={<CheckCircleOutlined />} className="m-0 text-[10px]">
                    Khớp XNT
                  </Tag>
                )}
              </div>
              <div className="text-base font-bold text-[#0070F4] tabular-nums mt-0.5">
                {formatQty(report?.totalClosingQty ?? 0)}
              </div>
              {canViewCost && (
                <div className="text-xs font-semibold text-[#0070F4] tabular-nums">
                  {formatVnd(report?.totalClosingValue ?? 0)}
                </div>
              )}
            </Card>
          </div>

          <TableToolbar
            searchPlaceholder="Tìm theo mã SKU, Barcode, tên hàng (không dấu)..."
            searchValue={search}
            onSearchChange={setSearch}
            onExportExcel={() => void apiEndpoints.exportInventorySummaryExcel(queryParams)}
          />
        </div>
      }
    >
      <div className="bg-white border border-slate-200 rounded-md overflow-x-auto">
        <Table<InventorySummaryRowDto>
          size="small"
          bordered
          rowKey="productId"
          loading={summaryQuery.isLoading}
          columns={columns}
          dataSource={report?.items ?? []}
          scroll={{ x: canViewCost ? 1150 : 760 }}
          className="findesk-compact-table"
          pagination={{
            size: 'small',
            defaultPageSize: 20,
            showSizeChanger: true,
            pageSizeOptions: ['20', '50', '100'],
            showTotal: (total, range) => `${range[0]}–${range[1]} / ${total} mặt hàng`,
          }}
          locale={{ emptyText: 'Chưa có dữ liệu tồn kho phù hợp bộ lọc.' }}
        />
      </div>

      <Drawer
        title={
          selectedProductRow
            ? `Thẻ kho — ${selectedProductRow.sku} · ${selectedProductRow.productName}`
            : 'Thẻ kho chi tiết'
        }
        open={Boolean(selectedProductRow)}
        onClose={() => setSelectedProductRow(null)}
        width={940}
        extra={
          selectedProductRow && (
            <Button
              size="small"
              icon={<DownloadOutlined />}
              onClick={() =>
                void apiEndpoints.exportProductStockCardExcel(selectedProductRow.productId, {
                  fromDate: queryParams.fromDate,
                  toDate: queryParams.toDate,
                })
              }
            >
              Xuất Thẻ kho Excel
            </Button>
          )
        }
      >
        {stockCardQuery.isLoading ? (
          <div className="py-12 flex items-center justify-center gap-2 text-xs text-slate-500">
            <Spin size="small" />
            <span>Đang tải thẻ kho...</span>
          </div>
        ) : stockCard ? (
          <div className="space-y-3">
            <div className="grid grid-cols-2 sm:grid-cols-4 gap-2.5 bg-slate-50 border border-slate-200 rounded p-3 text-xs">
              <div>
                <div className="text-slate-500">Tồn đầu kỳ ({stockCard.unitName})</div>
                <div className="font-bold text-slate-800 tabular-nums mt-0.5">
                  {formatQty(stockCard.openingQty)}
                </div>
                {canViewCost && (
                  <div className="text-[11px] text-slate-500 tabular-nums">
                    {formatVnd(stockCard.openingValue ?? 0)}
                  </div>
                )}
              </div>
              <div>
                <div className="text-slate-500">Tổng nhập</div>
                <div className="font-bold text-emerald-700 tabular-nums mt-0.5">
                  +{formatQty(stockCard.inQty)}
                </div>
                {canViewCost && (
                  <div className="text-[11px] text-emerald-700 tabular-nums">
                    {formatVnd(stockCard.inValue ?? 0)}
                  </div>
                )}
              </div>
              <div>
                <div className="text-slate-500">Tổng xuất</div>
                <div className="font-bold text-amber-700 tabular-nums mt-0.5">
                  -{formatQty(stockCard.outQty)}
                </div>
                {canViewCost && (
                  <div className="text-[11px] text-amber-700 tabular-nums">
                    {formatVnd(stockCard.outValue ?? 0)}
                  </div>
                )}
              </div>
              <div>
                <div className="text-slate-500">Tồn cuối kỳ</div>
                <div className="font-bold text-[#0070F4] tabular-nums mt-0.5">
                  {formatQty(stockCard.closingQty)}
                </div>
                {canViewCost && (
                  <div className="text-[11px] font-semibold text-[#0070F4] tabular-nums">
                    {formatVnd(stockCard.closingValue ?? 0)}
                  </div>
                )}
              </div>
            </div>

            <Table<StockCardEntryDto>
              size="small"
              rowKey="id"
              pagination={{ pageSize: 50, size: 'small' }}
              dataSource={stockCard.entries}
              columns={cardColumns}
              locale={{ emptyText: 'Không có biến động kho trong khoảng thời gian đã chọn.' }}
              className="border border-slate-200 rounded findesk-compact-table"
            />
          </div>
        ) : null}
      </Drawer>
    </ManagementPageShell>
  );
}
