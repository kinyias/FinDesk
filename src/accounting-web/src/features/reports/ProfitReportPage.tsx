import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Button, Card, DatePicker, Segmented, Select, Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { BarChartOutlined } from '@ant-design/icons';
import dayjs, { type Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { renderMoneyCell, renderQtyCell } from '../../components/layout/CompactDataTable';
import { ManagementPageShell } from '../../components/layout/ManagementPageShell';
import { TableToolbar } from '../../components/layout/TableToolbar';
import type {
  ProfitReportDimension,
  ProfitReportRowDto,
  ProfitTimeGranularity,
} from '../../types/api';
import { formatDateTime, formatVnd } from '../../utils/formatters';
import { RevenueProfitBarChart, type ChartDataPoint } from './RevenueProfitBarChart';

export function ProfitReportPage() {
  const [dimension, setDimension] = useState<ProfitReportDimension>('Time');
  const [granularity, setGranularity] = useState<ProfitTimeGranularity>('Day');
  const [groupProductsByCategory, setGroupProductsByCategory] = useState(false);
  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs]>([
    dayjs().startOf('month'),
    dayjs().endOf('day'),
  ]);
  const [categoryId, setCategoryId] = useState<string | undefined>(undefined);
  const [customerId, setCustomerId] = useState<string | undefined>(undefined);
  const [search, setSearch] = useState('');

  const categoriesQuery = useQuery({
    queryKey: ['categories-profit-filter'],
    queryFn: () => apiEndpoints.getCategories(false),
  });

  const customersQuery = useQuery({
    queryKey: ['customers-profit-filter'],
    queryFn: () => apiEndpoints.getPartners({ partnerType: 'Customer' }),
  });

  const queryParams = useMemo(
    () => ({
      dimension,
      granularity,
      groupProductsByCategory,
      fromDate: dateRange[0].startOf('day').toISOString(),
      toDate: dateRange[1].endOf('day').toISOString(),
      categoryId: dimension === 'Product' || dimension === 'Time' ? categoryId : undefined,
      customerId,
      search: search.trim() || undefined,
    }),
    [dimension, granularity, groupProductsByCategory, dateRange, categoryId, customerId, search],
  );

  const profitQuery = useQuery({
    queryKey: ['profit-report', queryParams],
    queryFn: () => apiEndpoints.getProfitReport(queryParams),
  });

  const report = profitQuery.data;
  const summary = report?.summary;

  const chartData: ChartDataPoint[] = useMemo(() => {
    const rows = report?.items ?? [];
    if (dimension === 'Time') {
      return [...rows]
        .reverse()
        .slice(-30)
        .map((r) => ({
          key: r.key,
          label: r.label.replace('Tháng ', ''),
          revenue: r.netRevenue,
          grossProfit: r.grossProfit,
          orderCount: r.documentCount,
        }));
    }
    return rows.slice(0, 10).map((r) => ({
      key: r.key,
      label: r.label,
      revenue: r.netRevenue,
      grossProfit: r.grossProfit,
      orderCount: r.documentCount,
    }));
  }, [report?.items, dimension]);

  const columns: ColumnsType<ProfitReportRowDto> = useMemo(() => {
    const cols: ColumnsType<ProfitReportRowDto> = [
      {
        title:
          dimension === 'Time'
            ? granularity === 'Month'
              ? 'Tháng'
              : 'Ngày'
            : dimension === 'Invoice'
              ? 'Mã hóa đơn'
              : dimension === 'Customer'
                ? 'Khách hàng'
                : groupProductsByCategory
                  ? 'Nhóm hàng hóa'
                  : 'Hàng hóa',
        dataIndex: 'label',
        key: 'label',
        width: 230,
        fixed: 'left',
        render: (label: string, row) => (
          <div>
            <div className="font-semibold text-slate-900">{label}</div>
            <div className="text-[11px] text-slate-500 truncate max-w-[210px]">
              {row.documentDate ? `${formatDateTime(row.documentDate)} · ` : ''}
              {row.subLabel ?? '—'}
            </div>
          </div>
        ),
      },
      {
        title: <div className="text-right">SL bán</div>,
        dataIndex: 'quantitySold',
        key: 'quantitySold',
        width: 85,
        align: 'right',
        render: (v: number) => renderQtyCell(v),
      },
      {
        title: <div className="text-right">Tổng bán hàng</div>,
        dataIndex: 'grossSales',
        key: 'grossSales',
        width: 130,
        align: 'right',
        render: (v: number) => renderMoneyCell(v, { muted: v === 0 }),
      },
      {
        title: <div className="text-right">Chiết khấu & Trả lại</div>,
        key: 'deductions',
        width: 135,
        align: 'right',
        render: (_: unknown, row) => {
          const totalDeduction = row.invoiceDiscount + row.returnsAmount;
          return totalDeduction > 0 ? (
            <span className="tabular-nums text-xs text-amber-700">
              -{formatVnd(totalDeduction)}
            </span>
          ) : (
            <span className="tabular-nums text-xs text-slate-400">0 ₫</span>
          );
        },
      },
      {
        title: <div className="text-right">Doanh thu thuần</div>,
        dataIndex: 'netRevenue',
        key: 'netRevenue',
        width: 140,
        align: 'right',
        render: (v: number) => renderMoneyCell(v, { strong: true }),
      },
      {
        title: <div className="text-right">Giá vốn (COGS)</div>,
        dataIndex: 'netCogs',
        key: 'netCogs',
        width: 135,
        align: 'right',
        render: (v: number) => renderMoneyCell(v, { muted: v === 0 }),
      },
      {
        title: <div className="text-right">Lợi nhuận gộp</div>,
        dataIndex: 'grossProfit',
        key: 'grossProfit',
        width: 140,
        align: 'right',
        render: (v: number) => (
          <span
            className={`tabular-nums font-bold ${
              v < 0 ? 'text-red-600' : 'text-emerald-700'
            }`}
          >
            {formatVnd(v)}
          </span>
        ),
      },
      {
        title: <div className="text-right">Tỷ suất %</div>,
        dataIndex: 'grossMarginPercent',
        key: 'grossMarginPercent',
        width: 92,
        align: 'right',
        render: (pct: number) => (
          <Tag
            color={pct >= 20 ? 'green' : pct > 0 ? 'blue' : 'red'}
            className="m-0 tabular-nums font-medium"
          >
            {pct.toFixed(2)}%
          </Tag>
        ),
      },
    ];

    if (dimension === 'Time') {
      cols.push(
        {
          title: <div className="text-right">Chi phí HĐ</div>,
          dataIndex: 'operatingExpenses',
          key: 'operatingExpenses',
          width: 125,
          align: 'right',
          render: (v: number) => renderMoneyCell(v, { muted: v === 0 }),
        },
        {
          title: <div className="text-right">Lợi nhuận ròng</div>,
          dataIndex: 'netProfit',
          key: 'netProfit',
          width: 140,
          align: 'right',
          render: (v: number) => (
            <span
              className={`tabular-nums font-bold ${
                v < 0 ? 'text-red-600' : 'text-[#0070F4]'
              }`}
            >
              {formatVnd(v)}
            </span>
          ),
        },
      );
    }

    return cols;
  }, [dimension, granularity, groupProductsByCategory]);

  return (
    <ManagementPageShell
      title="Báo cáo Lợi nhuận đa chiều"
      subtitle="Phân tích Doanh thu thuần, Giá vốn (COGS), Lợi nhuận gộp và Lợi nhuận ròng (dành cho Quản trị viên & Kế toán)."
      headerExtra={
        <Segmented
          value={dimension}
          onChange={(val) => setDimension(val as ProfitReportDimension)}
          options={[
            { label: 'Theo Thời gian', value: 'Time' },
            { label: 'Theo Hóa đơn', value: 'Invoice' },
            { label: 'Theo Nhóm / SP', value: 'Product' },
            { label: 'Theo Khách hàng', value: 'Customer' },
          ]}
        />
      }
      filterTitle="Lọc Báo cáo Lợi nhuận"
      onResetFilters={() => {
        setDateRange([dayjs().startOf('month'), dayjs().endOf('day')]);
        setCategoryId(undefined);
        setCustomerId(undefined);
        setSearch('');
        setGranularity('Day');
        setGroupProductsByCategory(false);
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
                onClick={() => {
                  const prev = dayjs().subtract(1, 'month');
                  setDateRange([prev.startOf('month'), prev.endOf('month')]);
                }}
              >
                Tháng trước
              </Button>
              <Button
                size="small"
                onClick={() => setDateRange([dayjs().startOf('year'), dayjs().endOf('day')])}
              >
                Năm nay
              </Button>
            </div>
          </div>

          {dimension === 'Time' && (
            <div>
              <div className="text-xs font-semibold text-slate-700 mb-1.5">Chu kỳ gộp</div>
              <Segmented
                block
                size="small"
                value={granularity}
                onChange={(val) => setGranularity(val as ProfitTimeGranularity)}
                options={[
                  { label: 'Theo Ngày', value: 'Day' },
                  { label: 'Theo Tháng', value: 'Month' },
                ]}
              />
            </div>
          )}

          {dimension === 'Product' && (
            <div>
              <div className="text-xs font-semibold text-slate-700 mb-1.5">Cấp độ hiển thị</div>
              <Segmented
                block
                size="small"
                value={groupProductsByCategory ? 'category' : 'product'}
                onChange={(val) => setGroupProductsByCategory(val === 'category')}
                options={[
                  { label: 'Sản phẩm', value: 'product' },
                  { label: 'Nhóm hàng', value: 'category' },
                ]}
              />
            </div>
          )}

          {(dimension === 'Product' || dimension === 'Time') && (
            <div>
              <div className="text-xs font-semibold text-slate-700 mb-1.5">Nhóm hàng</div>
              <Select
                size="small"
                allowClear
                showSearch
                optionFilterProp="label"
                placeholder="Tất cả nhóm hàng"
                className="w-full"
                value={categoryId}
                onChange={(val) => setCategoryId(val)}
                options={(categoriesQuery.data ?? []).map((c) => ({
                  label: c.name,
                  value: c.id,
                }))}
              />
            </div>
          )}

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Khách hàng</div>
            <Select
              size="small"
              allowClear
              showSearch
              optionFilterProp="label"
              placeholder="Tất cả khách hàng"
              className="w-full"
              value={customerId}
              onChange={(val) => setCustomerId(val)}
              options={(customersQuery.data ?? []).map((p) => ({
                label: `${p.code} — ${p.name}`,
                value: p.id,
              }))}
            />
          </div>
        </>
      }
      toolbar={
        <div className="space-y-3">
          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3">
            <Card size="small" className="border-slate-200">
              <div className="text-xs text-slate-500">Doanh thu thuần</div>
              <div className="text-base font-bold text-[#0070F4] tabular-nums mt-0.5">
                {formatVnd(summary?.netRevenue ?? 0)}
              </div>
              <div className="text-[11px] text-slate-500 tabular-nums">
                Bán {formatVnd(summary?.grossSales ?? 0)} · CK/Trả -
                {formatVnd((summary?.invoiceDiscount ?? 0) + (summary?.returnsAmount ?? 0))}
              </div>
            </Card>
            <Card size="small" className="border-slate-200">
              <div className="text-xs text-slate-500">Giá vốn hàng bán (COGS)</div>
              <div className="text-base font-bold text-slate-800 tabular-nums mt-0.5">
                {formatVnd(summary?.netCogs ?? 0)}
              </div>
              <div className="text-[11px] text-slate-500 tabular-nums">
                {summary?.invoiceCount ?? 0} hóa đơn · {summary?.returnCount ?? 0} phiếu trả
              </div>
            </Card>
            <Card size="small" className="border-slate-200">
              <div className="flex items-center justify-between">
                <span className="text-xs text-slate-500">Lợi nhuận gộp</span>
                <Tag color="green" className="m-0 text-[10px] tabular-nums font-medium">
                  {(summary?.grossMarginPercent ?? 0).toFixed(2)}%
                </Tag>
              </div>
              <div
                className={`text-base font-bold tabular-nums mt-0.5 ${
                  (summary?.grossProfit ?? 0) < 0 ? 'text-red-600' : 'text-emerald-700'
                }`}
              >
                {formatVnd(summary?.grossProfit ?? 0)}
              </div>
              <div className="text-[11px] text-slate-500">
                Doanh thu thuần − Giá vốn thực xuất
              </div>
            </Card>
            <Card size="small" className="border-slate-200">
              <div className="text-xs text-slate-500">Lợi nhuận ròng (sau Chi phí HĐ)</div>
              <div
                className={`text-base font-bold tabular-nums mt-0.5 ${
                  (summary?.netProfit ?? 0) < 0 ? 'text-red-600' : 'text-[#0052CC]'
                }`}
              >
                {formatVnd(summary?.netProfit ?? 0)}
              </div>
              <div className="text-[11px] text-slate-500 tabular-nums">
                Chi phí HĐ: -{formatVnd(summary?.operatingExpenses ?? 0)}
              </div>
            </Card>
          </div>

          <Card
            size="small"
            className="border-slate-200"
            title={
              <span className="text-xs font-semibold text-slate-800 flex items-center gap-1.5">
                <BarChartOutlined className="text-[#0070F4]" />
                <span>
                  {dimension === 'Time'
                    ? 'Xu hướng Doanh thu thuần vs Lợi nhuận gộp'
                    : 'So sánh Top 10 Doanh thu thuần vs Lợi nhuận gộp'}
                </span>
              </span>
            }
          >
            <RevenueProfitBarChart
              data={chartData}
              showProfit
              height={190}
              emptyText="Chưa có giao dịch bán hàng hoàn thành trong kỳ."
            />
          </Card>

          <TableToolbar
            searchPlaceholder={
              dimension === 'Time'
                ? 'Chuyển sang tab Hóa đơn / Sản phẩm / Khách hàng để tìm kiếm...'
                : 'Tìm theo mã chứng từ, tên hàng, tên khách hàng...'
            }
            searchValue={search}
            onSearchChange={setSearch}
            exportLabel="Xuất Excel 4 tab"
            onExportExcel={() =>
              void apiEndpoints.exportProfitWorkbook({
                granularity,
                groupProductsByCategory,
                fromDate: queryParams.fromDate,
                toDate: queryParams.toDate,
                categoryId: queryParams.categoryId,
                customerId: queryParams.customerId,
                search: queryParams.search,
              })
            }
          />
        </div>
      }
    >
      <div className="bg-white border border-slate-200 rounded-md overflow-x-auto">
        <Table<ProfitReportRowDto>
          size="small"
          bordered
          rowKey="key"
          loading={profitQuery.isLoading}
          columns={columns}
          dataSource={report?.items ?? []}
          scroll={{ x: dimension === 'Time' ? 1260 : 1020 }}
          className="findesk-compact-table"
          pagination={{
            size: 'small',
            defaultPageSize: 20,
            showSizeChanger: true,
            pageSizeOptions: ['20', '50', '100'],
            showTotal: (total, range) => `${range[0]}–${range[1]} / ${total} dòng`,
          }}
          locale={{ emptyText: 'Chưa có dữ liệu doanh thu / lợi nhuận phù hợp bộ lọc.' }}
        />
      </div>
    </ManagementPageShell>
  );
}
