import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { Button, Card, Space, Tag } from 'antd';
import {
  DesktopOutlined,
  SettingOutlined,
  ShopOutlined,
  ShoppingCartOutlined,
} from '@ant-design/icons';
import { apiEndpoints } from '../../api/endpoints';
import { CompactDataTable } from '../../components/layout/CompactDataTable';
import { CurrencyInput } from '../../components/CurrencyInput';
import { useAppConfigStore } from '../../stores/useAppConfigStore';
import { useAuthStore } from '../../stores/useAuthStore';
import { useLanStatusStore } from '../../stores/useLanStatusStore';
import type { ConnectedClientDto } from '../../types/api';
import { extractHostLabel, formatDateTime, formatVnd } from '../../utils/formatters';

export function OverviewPage() {
  const navigate = useNavigate();
  const user = useAuthStore((s) => s.user);
  const serverUrl = useAppConfigStore((s) => s.serverUrl);
  const machineName = useAppConfigStore((s) => s.machineName);
  const isDesktopShell = useAppConfigStore((s) => s.isDesktopShell);
  const lanStatus = useLanStatusStore((s) => s.status);
  const onlineClients = useLanStatusStore((s) => s.onlineClients);

  const [previewAmount, setPreviewAmount] = useState<number>(1250000);

  const productsQuery = useQuery({
    queryKey: ['products'],
    queryFn: () => apiEndpoints.getProducts(),
  });

  const lanQuery = useQuery({
    queryKey: ['lan-clients'],
    queryFn: apiEndpoints.getOnlineLanClients,
    refetchInterval: 15000,
  });

  const settingsQuery = useQuery({
    queryKey: ['system-settings'],
    queryFn: apiEndpoints.getSystemSettings,
  });

  const allowNegativeStock =
    settingsQuery.data?.find((s) => s.key === 'AllowNegativeStock')?.value === 'true';

  const clientsToDisplay =
    onlineClients.length > 0 ? onlineClients : (lanQuery.data?.clients ?? []);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="text-lg font-semibold text-slate-900 m-0">
            Tổng quan vận hành FinDesk
          </h1>
          <p className="text-xs text-slate-500 m-0 mt-0.5">
            Phiên làm việc: <strong>{user?.fullName}</strong> ({user?.role}) trên máy trạm{' '}
            <strong>{machineName}</strong>
          </p>
        </div>

        <Space wrap size={8}>
          <Button
            type="primary"
            icon={<ShoppingCartOutlined />}
            onClick={() => navigate('/pos')}
          >
            Mở màn hình Bán hàng
          </Button>
          <Button icon={<ShopOutlined />} onClick={() => navigate('/products')}>
            Danh mục Hàng hóa
          </Button>
          <Button icon={<SettingOutlined />} onClick={() => navigate('/settings')}>
            Thiết lập LAN & Quyền
          </Button>
        </Space>
      </div>

      {/* Thẻ trạng thái vận hành LAN & Dữ liệu nền */}
      <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3">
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
                ? 'LAN Online'
                : lanStatus === 'reconnecting'
                  ? 'Đang kết nối lại'
                  : 'Chưa kết nối'}
            </span>
          </div>
          <div className="text-[11px] text-slate-500 mt-1">
            {extractHostLabel(serverUrl)} ({isDesktopShell ? 'WebView2 Desktop' : 'Trình duyệt Web'})
          </div>
        </Card>

        <Card size="small" className="border-slate-200">
          <div className="text-xs text-slate-500">Máy trạm đang Online</div>
          <div className="mt-1.5 text-xl font-bold text-slate-900 tabular-nums">
            {clientsToDisplay.length}
          </div>
          <div className="text-[11px] text-slate-500 mt-1">
            Máy chủ: {lanQuery.data?.serverMachineName ?? '—'}
          </div>
        </Card>

        <Card size="small" className="border-slate-200">
          <div className="text-xs text-slate-500">Hàng hóa trong kho</div>
          <div className="mt-1.5 text-xl font-bold text-slate-900 tabular-nums">
            {productsQuery.data?.length ?? 0}
          </div>
          <div className="text-[11px] text-slate-500 mt-1">
            Chính sách xuất âm:{' '}
            <strong className={allowNegativeStock ? 'text-amber-600' : 'text-emerald-700'}>
              {allowNegativeStock ? 'Cho phép' : 'Đang chặn'}
            </strong>
          </div>
        </Card>

        <Card size="small" className="border-slate-200">
          <div className="text-xs text-slate-500">Quyền xem Giá vốn & Lợi nhuận</div>
          <div className="mt-1.5">
            {user?.canViewCostAndProfit ? (
              <Tag color="blue" className="m-0 font-medium">
                Được phép (Admin / Kế toán)
              </Tag>
            ) : (
              <Tag color="default" className="m-0 font-medium">
                Ẩn tuyệt đối (Nhân viên bán hàng)
              </Tag>
            )}
          </div>
          <div className="text-[11px] text-slate-500 mt-1.5">
            Backend tự động lọc trường nhạy cảm khỏi JSON.
          </div>
        </Card>
      </div>

      {/* Bảng máy trạm LAN & Kiểm tra nhanh component tiền tệ VNĐ */}
      <div className="grid grid-cols-1 lg:grid-cols-3 gap-4">
        <div className="lg:col-span-2 space-y-2">
          <div className="flex items-center justify-between">
            <h2 className="text-sm font-semibold text-slate-800 m-0 flex items-center gap-1.5">
              <DesktopOutlined className="text-[#0070F4]" />
              <span>Danh sách phiên kết nối SignalR LAN</span>
            </h2>
            {lanQuery.data?.serverLanIps && lanQuery.data.serverLanIps.length > 0 && (
              <span className="text-xs text-slate-500">
                IP LAN máy chủ: <strong>{lanQuery.data.serverLanIps.join(', ')}</strong>
              </span>
            )}
          </div>

          <CompactDataTable<ConnectedClientDto>
            rowKey="connectionId"
            loading={lanQuery.isLoading}
            dataSource={clientsToDisplay}
            pagination={false}
            locale={{ emptyText: 'Chưa có máy trạm nào kết nối.' }}
            columns={[
              {
                title: 'Máy trạm',
                dataIndex: 'machineName',
                key: 'machineName',
                render: (val: string) => <span className="font-medium text-slate-900">{val}</span>,
              },
              {
                title: 'Người dùng',
                dataIndex: 'fullName',
                key: 'fullName',
                render: (val: string, record) => (
                  <span>
                    {val} <span className="text-slate-400">({record.userName})</span>
                  </span>
                ),
              },
              {
                title: 'Vai trò',
                dataIndex: 'role',
                key: 'role',
                render: (role: string) => <Tag color="blue">{role}</Tag>,
              },
              {
                title: 'Địa chỉ IP',
                dataIndex: 'ipAddress',
                key: 'ipAddress',
                render: (ip: string) => <span className="tabular-nums text-slate-600">{ip}</span>,
              },
              {
                title: 'Thời điểm kết nối',
                dataIndex: 'connectedAtUtc',
                key: 'connectedAtUtc',
                render: (iso: string) => (
                  <span className="tabular-nums text-xs text-slate-500">
                    {formatDateTime(iso)}
                  </span>
                ),
              },
            ]}
          />
        </div>

        <Card
          size="small"
          title={<span className="text-sm font-semibold">Kiểm thử nhanh Định dạng Tiền tệ VNĐ</span>}
          className="border-slate-200"
        >
          <div className="space-y-3">
            <div>
              <label className="block text-xs text-slate-600 mb-1">
                Nhập số tiền (tự động phân cách dấu chấm):
              </label>
              <CurrencyInput
                value={previewAmount}
                onChange={(val) => setPreviewAmount(val ?? 0)}
              />
            </div>
            <div className="bg-slate-50 border border-slate-200 rounded p-2.5 flex items-center justify-between">
              <span className="text-xs text-slate-600">Hiển thị chuẩn:</span>
              <span className="text-sm font-bold text-slate-900 tabular-nums">
                {formatVnd(previewAmount)}
              </span>
            </div>
            <p className="text-[11px] text-slate-500 m-0">
              Dữ liệu tài chính phía Backend lưu chuẩn <code>NUMERIC(18,2)</code> và đơn giá{' '}
              <code>NUMERIC(18,4)</code>.
            </p>
          </div>
        </Card>
      </div>
    </div>
  );
}
