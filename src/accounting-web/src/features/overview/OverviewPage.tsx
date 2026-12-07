import { useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { Button, Card, Segmented, Space, Table, Tag } from 'antd';
import {
  AlertOutlined,
  BarChartOutlined,
  DesktopOutlined,
  LineChartOutlined,
  ShopOutlined,
  ShoppingCartOutlined,
  TrophyOutlined,
  UserOutlined,
} from '@ant-design/icons';
import { apiEndpoints } from '../../api/endpoints';
import { CompactDataTable } from '../../components/layout/CompactDataTable';
import { useAppConfigStore } from '../../stores/useAppConfigStore';
import { useAuthStore } from '../../stores/useAuthStore';
import { useLanStatusStore } from '../../stores/useLanStatusStore';
import type {
  ConnectedClientDto,
  LowStockAlertDto,
  TopDebtCustomerDto,
  TopSellingProductDto,
} from '../../types/api';
import { formatDateTime, formatQty, formatRoleLabel, formatServerDisplayLabel, formatVnd } from '../../utils/formatters';
import { RevenueProfitBarChart, type ChartDataPoint } from '../reports/RevenueProfitBarChart';

export function OverviewPage() {
  const navigate = useNavigate();
  const user = useAuthStore((s) => s.user);
  const canViewCost = Boolean(user?.canViewCostAndProfit);

  const mode = useAppConfigStore((s) => s.mode);
  const serverUrl = useAppConfigStore((s) => s.serverUrl);
  const machineName = useAppConfigStore((s) => s.machineName);
  const lanStatus = useLanStatusStore((s) => s.status);
  const onlineClients = useLanStatusStore((s) => s.onlineClients);

  const [trendDays, setTrendDays] = useState<7 | 30>(7);

  const overviewQuery = useQuery({
    queryKey: ['dashboard-overview', trendDays],
    queryFn: () => apiEndpoints.getOverviewDashboard(trendDays),
  });

  const lanQuery = useQuery({
    queryKey: ['lan-clients'],
    queryFn: apiEndpoints.getOnlineLanClients,
    refetchInterval: 15000,
  });

  const overview = overviewQuery.data;
  const clientsToDisplay =
    onlineClients.length > 0 ? onlineClients : (lanQuery.data?.clients ?? []);

  const chartData: ChartDataPoint[] = useMemo(
    () =>
      (overview?.dailyTrend ?? []).map((p) => ({
        key: p.dateKey,
        label: p.label,
        revenue: p.revenue,
        grossProfit: p.grossProfit ?? null,
        orderCount: p.orderCount,
      })),
    [overview?.dailyTrend],
  );

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="text-lg font-semibold text-slate-900 m-0">
            Tổng quan Kinh doanh & Vận hành
          </h1>
          <p className="text-xs text-slate-500 m-0 mt-0.5">
            Phiên làm việc: <strong>{user?.fullName}</strong> ({formatRoleLabel(user?.role)}) · Máy trạm{' '}
            <strong>{machineName}</strong>
          </p>
        </div>

        <Space wrap size={8}>
          <Button
            type="primary"
            icon={<ShoppingCartOutlined />}
            onClick={() => navigate('/pos')}
          >
            Bán hàng nhanh
          </Button>
          {canViewCost && (
            <Button icon={<LineChartOutlined />} onClick={() => navigate('/reports/profit')}>
              Báo cáo Lợi nhuận
            </Button>
          )}
          <Button icon={<ShopOutlined />} onClick={() => navigate('/reports/inventory')}>
            Xuất–Nhập–Tồn
          </Button>
        </Space>
      </div>

      {/* Hàng 1: 4 thẻ KPI điều hành trọng yếu */}
      <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3">
        <Card size="small" className="border-slate-200" loading={overviewQuery.isLoading}>
          <div className="flex items-center justify-between">
            <span className="text-xs text-slate-500">Doanh thu hôm nay</span>
            <Tag color="blue" className="m-0 text-[10px] tabular-nums">
              {overview?.todayOrderCount ?? 0} đơn
            </Tag>
          </div>
          <div className="mt-1 text-xl font-bold text-[#0070F4] tabular-nums">
            {formatVnd(overview?.todayRevenue ?? 0)}
          </div>
          {canViewCost &&
            overview?.todayGrossProfit !== undefined &&
            overview?.todayGrossProfit !== null && (
              <div className="text-[11px] text-emerald-700 mt-1 tabular-nums font-medium">
                Lợi nhuận gộp hôm nay: {formatVnd(overview.todayGrossProfit)}
              </div>
            )}
          {!canViewCost && (
            <div className="text-[11px] text-slate-400 mt-1">
              Theo dõi doanh thu bán hàng trực tiếp
            </div>
          )}
        </Card>

        <Card size="small" className="border-slate-200" loading={overviewQuery.isLoading}>
          <div className="flex items-center justify-between">
            <span className="text-xs text-slate-500">Tổng công nợ hiện tại</span>
            <button
              type="button"
              onClick={() => navigate('/reports/debt')}
              className="text-[11px] text-[#0070F4] hover:underline bg-transparent border-0 p-0 cursor-pointer"
            >
              Chi tiết
            </button>
          </div>
          <div className="mt-1 text-xl font-bold text-slate-900 tabular-nums">
            {formatVnd(overview?.totalReceivables ?? 0)}
          </div>
          {canViewCost && overview?.totalPayables !== undefined && overview?.totalPayables !== null && (
            <div className="text-[11px] text-slate-500 mt-1 tabular-nums">
              Phải trả NCC: <strong className="text-slate-700">{formatVnd(overview.totalPayables)}</strong>
            </div>
          )}
        </Card>

        <Card size="small" className="border-slate-200" loading={overviewQuery.isLoading}>
          <div className="flex items-center justify-between">
            <span className="text-xs text-slate-500">Cảnh báo Tồn kho thấp</span>
            {(overview?.lowStockCount ?? 0) > 0 && (
              <Tag color="orange" className="m-0 text-[10px]">
                Dưới định mức
              </Tag>
            )}
          </div>
          <div
            className={`mt-1 text-xl font-bold tabular-nums ${
              (overview?.lowStockCount ?? 0) > 0 ? 'text-amber-600' : 'text-emerald-700'
            }`}
          >
            {overview?.lowStockCount ?? 0} mặt hàng
          </div>
          <div className="text-[11px] text-slate-500 mt-1">
            Sản phẩm có tồn kho &le; mức tối thiểu
          </div>
        </Card>

        <Card size="small" className="border-slate-200">
          <div className="text-xs text-slate-500">Kết nối Máy chủ LAN</div>
          <div className="mt-1.5 flex items-center gap-2">
            <span
              className={`w-2.5 h-2.5 rounded-full ${
                lanStatus === 'connected'
                  ? 'bg-emerald-500'
                  : lanStatus === 'reconnecting'
                    ? 'bg-amber-500'
                    : 'bg-red-500'
              }`}
            />
            <span className="text-base font-semibold text-slate-900">
              {lanStatus === 'connected'
                ? 'Đã kết nối'
                : lanStatus === 'reconnecting'
                  ? 'Đang kết nối lại'
                  : 'Chưa kết nối'}
            </span>
          </div>
          <div className="text-[11px] text-slate-500 mt-1">
            {clientsToDisplay.length} máy trạm đang hoạt động · {formatServerDisplayLabel(serverUrl, mode)}
          </div>
        </Card>
      </div>

      {/* Hàng 2: Biểu đồ Doanh thu 7/30 ngày & Danh sách Cảnh báo tồn kho thấp */}
      <div className="grid grid-cols-1 lg:grid-cols-3 gap-4">
        <Card
          size="small"
          className="lg:col-span-2 border-slate-200"
          loading={overviewQuery.isLoading}
          title={
            <div className="flex flex-wrap items-center justify-between gap-2">
              <span className="text-sm font-semibold text-slate-800 flex items-center gap-1.5">
                <BarChartOutlined className="text-[#0070F4]" />
                <span>
                  Biểu đồ Doanh thu {trendDays} ngày gần nhất
                  {canViewCost ? ' & Lợi nhuận gộp' : ''}
                </span>
              </span>
              <Segmented
                size="small"
                value={trendDays}
                onChange={(val) => setTrendDays(val as 7 | 30)}
                options={[
                  { label: '7 ngày', value: 7 },
                  { label: '30 ngày', value: 30 },
                ]}
              />
            </div>
          }
        >
          <RevenueProfitBarChart
            data={chartData}
            showProfit={canViewCost}
            height={230}
            emptyText="Chưa phát sinh doanh thu trong khoảng ngày đã chọn."
          />
        </Card>

        <Card
          size="small"
          className="border-slate-200"
          title={
            <div className="flex items-center justify-between">
              <span className="text-sm font-semibold text-slate-800 flex items-center gap-1.5">
                <AlertOutlined className="text-amber-600" />
                <span>Cảnh báo tồn kho thấp</span>
              </span>
              <Button
                size="small"
                type="link"
                className="p-0 h-auto text-xs"
                onClick={() => navigate('/products')}
              >
                Kho hàng
              </Button>
            </div>
          }
        >
          <Table<LowStockAlertDto>
            size="small"
            rowKey="productId"
            loading={overviewQuery.isLoading}
            pagination={false}
            scroll={{ y: 240 }}
            dataSource={overview?.lowStockProducts ?? []}
            locale={{ emptyText: 'Tất cả hàng hóa đều đạt tồn tối thiểu.' }}
            className="findesk-compact-table"
            columns={[
              {
                title: 'Hàng hóa',
                dataIndex: 'productName',
                key: 'productName',
                render: (name: string, r) => (
                  <div className="min-w-0">
                    <div className="text-xs font-medium text-slate-900 truncate max-w-[165px]">
                      {name}
                    </div>
                    <div className="text-[11px] text-slate-500">{r.sku}</div>
                  </div>
                ),
              },
              {
                title: <div className="text-right">Tồn / Min</div>,
                key: 'stock',
                align: 'right',
                render: (_: unknown, r) => (
                  <span
                    className={`tabular-nums text-xs font-semibold ${
                      r.currentStock <= 0 ? 'text-red-600' : 'text-amber-700'
                    }`}
                  >
                    {formatQty(r.currentStock)} / {formatQty(r.minStock)} {r.unitName}
                  </span>
                ),
              },
            ]}
          />
        </Card>
      </div>

      {/* Hàng 3: Top 5 Khách hàng nợ cao, Top 5 Hàng bán chạy & Máy trạm LAN */}
      <div className="grid grid-cols-1 lg:grid-cols-3 gap-4">
        <Card
          size="small"
          className="border-slate-200"
          title={
            <span className="text-sm font-semibold text-slate-800 flex items-center gap-1.5">
              <UserOutlined className="text-[#0070F4]" />
              <span>Top 5 Khách hàng công nợ cao</span>
            </span>
          }
        >
          <Table<TopDebtCustomerDto>
            size="small"
            rowKey="partnerId"
            loading={overviewQuery.isLoading}
            pagination={false}
            dataSource={overview?.topDebtCustomers ?? []}
            locale={{ emptyText: 'Không có khách hàng đang dư nợ phải thu.' }}
            className="findesk-compact-table"
            columns={[
              {
                title: 'Khách hàng',
                dataIndex: 'name',
                key: 'name',
                render: (name: string, r) => (
                  <div>
                    <div className="text-xs font-medium text-slate-900">{name}</div>
                    <div className="text-[11px] text-slate-500">
                      {r.code}
                      {r.phone ? ` · ${r.phone}` : ''}
                    </div>
                  </div>
                ),
              },
              {
                title: <div className="text-right">Dư nợ</div>,
                dataIndex: 'currentReceivable',
                key: 'currentReceivable',
                align: 'right',
                render: (val: number) => (
                  <span className="tabular-nums text-xs font-bold text-[#0070F4]">
                    {formatVnd(val)}
                  </span>
                ),
              },
            ]}
          />
        </Card>

        <Card
          size="small"
          className="border-slate-200"
          title={
            <span className="text-sm font-semibold text-slate-800 flex items-center gap-1.5">
              <TrophyOutlined className="text-emerald-600" />
              <span>Top 5 Hàng bán chạy (30 ngày)</span>
            </span>
          }
        >
          <Table<TopSellingProductDto>
            size="small"
            rowKey="productId"
            loading={overviewQuery.isLoading}
            pagination={false}
            dataSource={overview?.topSellingProducts ?? []}
            locale={{ emptyText: 'Chưa có dữ liệu bán hàng 30 ngày qua.' }}
            className="findesk-compact-table"
            columns={[
              {
                title: 'Sản phẩm',
                dataIndex: 'productName',
                key: 'productName',
                render: (name: string, r) => (
                  <div>
                    <div className="text-xs font-medium text-slate-900 truncate max-w-[165px]">
                      {name}
                    </div>
                    <div className="text-[11px] text-slate-500">
                      {r.sku} · {formatQty(r.quantitySold)} {r.unitName}
                    </div>
                  </div>
                ),
              },
              {
                title: <div className="text-right">Doanh số</div>,
                dataIndex: 'revenue',
                key: 'revenue',
                align: 'right',
                render: (val: number) => (
                  <span className="tabular-nums text-xs font-semibold text-slate-800">
                    {formatVnd(val)}
                  </span>
                ),
              },
            ]}
          />
        </Card>

        <Card
          size="small"
          className="border-slate-200"
          title={
            <div className="flex items-center justify-between">
              <span className="text-sm font-semibold text-slate-800 flex items-center gap-1.5">
                <DesktopOutlined className="text-[#0070F4]" />
                <span>Máy trạm LAN đang kết nối</span>
              </span>
              {lanQuery.data?.serverLanIps && lanQuery.data.serverLanIps.length > 0 && (
                <span className="text-[11px] text-slate-500">
                  {lanQuery.data.serverLanIps[0]}
                </span>
              )}
            </div>
          }
        >
          <CompactDataTable<ConnectedClientDto>
            rowKey="connectionId"
            loading={lanQuery.isLoading}
            dataSource={clientsToDisplay}
            pagination={false}
            scroll={{ y: 240 }}
            locale={{ emptyText: 'Chưa có máy trạm nào kết nối.' }}
            columns={[
              {
                title: 'Máy trạm',
                dataIndex: 'machineName',
                key: 'machineName',
                render: (val: string, record) => (
                  <div>
                    <div className="text-xs font-medium text-slate-900">{val}</div>
                    <div className="text-[11px] text-slate-500">
                      {record.fullName} · {record.ipAddress}
                    </div>
                  </div>
                ),
              },
              {
                title: 'Kết nối',
                dataIndex: 'connectedAtUtc',
                key: 'connectedAtUtc',
                align: 'right',
                render: (iso: string, record) => (
                  <div className="text-right">
                    <Tag color="blue" className="m-0 text-[10px]">
                      {formatRoleLabel(record.role)}
                    </Tag>
                    <div className="text-[10px] text-slate-400 tabular-nums mt-0.5">
                      {formatDateTime(iso)}
                    </div>
                  </div>
                ),
              },
            ]}
          />
        </Card>
      </div>
    </div>
  );
}
