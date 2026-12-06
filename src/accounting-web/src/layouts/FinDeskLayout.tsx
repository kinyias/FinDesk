import { useEffect, useState } from 'react';
import { Outlet, useLocation, useNavigate } from 'react-router-dom';
import {
  Badge,
  Button,
  Dropdown,
  Popover,
  Space,
  Tag,
  type MenuProps,
} from 'antd';
import {
  AppstoreOutlined,
  BarChartOutlined,
  BellOutlined,
  DesktopOutlined,
  DownOutlined,
  LogoutOutlined,
  SettingOutlined,
  ShoppingCartOutlined,
  ShopOutlined,
  SwapOutlined,
  TeamOutlined,
  UserOutlined,
  WalletOutlined,
} from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { apiEndpoints } from '../api/endpoints';
import { lanSignalRClient } from '../api/signalrClient';
import { desktopBridge } from '../bridge/desktopBridge';
import { useAppConfigStore } from '../stores/useAppConfigStore';
import { useAuthStore } from '../stores/useAuthStore';
import { useLanStatusStore } from '../stores/useLanStatusStore';
import { formatDateTime, formatRoleLabel, formatServerDisplayLabel } from '../utils/formatters';

export function FinDeskLayout() {
  const location = useLocation();
  const navigate = useNavigate();

  const user = useAuthStore((s) => s.user);
  const refreshToken = useAuthStore((s) => s.refreshToken);
  const clearAuth = useAuthStore((s) => s.clearAuth);

  const mode = useAppConfigStore((s) => s.mode);
  const serverUrl = useAppConfigStore((s) => s.serverUrl);
  const machineName = useAppConfigStore((s) => s.machineName);
  const isDesktopShell = useAppConfigStore((s) => s.isDesktopShell);
  const companyName = useAppConfigStore((s) => s.companyName);
  const setCompanyName = useAppConfigStore((s) => s.setCompanyName);

  const lanStatus = useLanStatusStore((s) => s.status);
  const serverIpLabel = useLanStatusStore((s) => s.serverIpLabel);
  const onlineClients = useLanStatusStore((s) => s.onlineClients);
  const lastError = useLanStatusStore((s) => s.lastError);

  const [mobileMenuOpen, setMobileMenuOpen] = useState(false);

  const settingsQuery = useQuery({
    queryKey: ['system-settings'],
    queryFn: apiEndpoints.getSystemSettings,
    enabled: Boolean(user),
  });

  useEffect(() => {
    const companySetting = settingsQuery.data?.find((s) => s.key === 'Company.Name');
    if (companySetting?.value) {
      setCompanyName(companySetting.value);
    }
  }, [settingsQuery.data, setCompanyName]);

  useEffect(() => {
    if (!user) {
      return;
    }
    void lanSignalRClient.start();
    return () => {
      void lanSignalRClient.stop();
    };
  }, [user, serverUrl]);

  const handleLogout = async () => {
    await lanSignalRClient.stop();
    if (refreshToken) {
      await apiEndpoints.logout(refreshToken).catch(() => undefined);
    }
    clearAuth();
    navigate('/login', { replace: true });
  };

  const handleOpenLanSettings = async () => {
    if (isDesktopShell) {
      await desktopBridge.openLanConfig();
    } else {
      navigate('/settings');
    }
  };

  const hostDisplay = formatServerDisplayLabel(
    serverIpLabel && serverIpLabel !== 'localhost:5000' ? serverIpLabel : serverUrl,
    mode,
  );
  const statusIndicator = (() => {
    if (lanStatus === 'connected') {
      return {
        dotClass: 'bg-emerald-500',
        textClass: 'text-emerald-700',
        pillClass: 'bg-emerald-50 border-emerald-200',
        label: `Đã kết nối · ${hostDisplay}`,
      };
    }
    if (lanStatus === 'reconnecting') {
      return {
        dotClass: 'bg-amber-500 animate-pulse',
        textClass: 'text-amber-700',
        pillClass: 'bg-amber-50 border-amber-200',
        label: `Đang kết nối lại · ${hostDisplay}`,
      };
    }
    return {
      dotClass: 'bg-red-500',
      textClass: 'text-red-700',
      pillClass: 'bg-red-50 border-red-200',
      label: `Mất kết nối · ${hostDisplay}`,
    };
  })();

  const lanPopoverContent = (
    <div className="w-80 space-y-2.5">
      <div className="flex items-center justify-between border-b border-slate-100 pb-2">
        <div>
          <div className="text-xs font-semibold text-slate-800">
            Máy trạm đang kết nối LAN ({onlineClients.length})
          </div>
          <div className="text-[11px] text-slate-500">
            Máy hiện tại: <span className="font-medium text-slate-700">{machineName}</span>
          </div>
        </div>
        <Button size="small" type="link" onClick={handleOpenLanSettings}>
          Cấu hình
        </Button>
      </div>

      {lastError && (
        <div className="text-xs text-red-600 bg-red-50 border border-red-200 rounded px-2 py-1.5">
          {lastError}
        </div>
      )}

      {onlineClients.length === 0 ? (
        <div className="text-xs text-slate-500 py-2">
          Chưa có máy trạm nào đang kết nối.
        </div>
      ) : (
        <div className="max-h-56 overflow-y-auto divide-y divide-slate-100">
          {onlineClients.map((c) => (
            <div key={c.connectionId} className="py-1.5 flex items-center justify-between gap-2">
              <div className="min-w-0">
                <div className="text-xs font-medium text-slate-800 truncate">
                  {c.machineName} · {c.fullName}
                </div>
                <div className="text-[11px] text-slate-500 truncate">
                  {c.userName} ({c.ipAddress}) · {formatDateTime(c.connectedAtUtc)}
                </div>
              </div>
              <Tag color="blue" className="m-0 text-[10px]">
                {formatRoleLabel(c.role)}
              </Tag>
            </div>
          ))}
        </div>
      )}
    </div>
  );

  const userMenuItems: MenuProps['items'] = [
    {
      key: 'profile',
      label: (
        <div className="py-0.5">
          <div className="font-semibold text-slate-900 text-xs">{user?.fullName}</div>
          <div className="text-[11px] text-slate-500">
            {user?.username} · {formatRoleLabel(user?.role)}
          </div>
        </div>
      ),
      disabled: true,
    },
    { type: 'divider' },
    {
      key: 'lan',
      icon: <DesktopOutlined />,
      label: 'Cấu hình máy trạm LAN',
      onClick: () => void handleOpenLanSettings(),
    },
    {
      key: 'settings',
      icon: <SettingOutlined />,
      label: 'Thiết lập hệ thống',
      onClick: () => navigate('/settings'),
    },
    { type: 'divider' },
    {
      key: 'logout',
      icon: <LogoutOutlined />,
      label: 'Đăng xuất',
      danger: true,
      onClick: () => void handleLogout(),
    },
  ];

  const transactionMenu: MenuProps['items'] = [
    { key: '/purchases', label: 'Nhập hàng (PN)', onClick: () => navigate('/purchases') },
    { key: '/sales-invoices', label: 'Hóa đơn bán hàng (HD)', onClick: () => navigate('/sales-invoices') },
    { key: '/returns', label: 'Trả hàng nhập / bán', onClick: () => navigate('/returns') },
    { key: '/stocktakes', label: 'Kiểm kê kho (KK)', onClick: () => navigate('/stocktakes') },
  ];

  const partnerMenu: MenuProps['items'] = [
    { key: '/partners/customers', label: 'Khách hàng', onClick: () => navigate('/partners/customers') },
    { key: '/partners/suppliers', label: 'Nhà cung cấp', onClick: () => navigate('/partners/suppliers') },
  ];

  const reportMenu: MenuProps['items'] = [
    { key: '/reports/debt', label: 'Báo cáo Công nợ', onClick: () => navigate('/reports/debt') },
    { key: '/reports/inventory', label: 'Báo cáo Xuất – Nhập – Tồn', onClick: () => navigate('/reports/inventory') },
    ...(user?.canViewCostAndProfit
      ? [{ key: '/reports/profit', label: 'Báo cáo Lợi nhuận', onClick: () => navigate('/reports/profit') }]
      : []),
  ];

  const isActive = (prefix: string) =>
    prefix === '/' ? location.pathname === '/' : location.pathname.startsWith(prefix);

  const navBtnClass = (active: boolean) =>
    `px-3 py-2 text-[13px] font-medium rounded transition-colors duration-150 flex items-center gap-1.5 border-0 cursor-pointer whitespace-nowrap ${
      active
        ? 'bg-[#0052CC] text-white'
        : 'bg-transparent text-white/95 hover:bg-[#0052CC]/80 hover:text-white'
    }`;

  return (
    <div className="min-h-screen flex flex-col bg-[#F4F6F8]">
      {/* Tầng 1: Thanh tiện ích mỏng */}
      <header className="bg-white border-b border-slate-200">
        <div className="max-w-[1600px] mx-auto px-4 lg:px-6 h-11 flex items-center justify-between gap-3">
          <div className="flex items-center gap-3 min-w-0">
            <button
              type="button"
              onClick={() => navigate('/')}
              className="flex items-center gap-2 bg-transparent border-0 p-0 cursor-pointer shrink-0"
            >
              <span className="w-6 h-6 rounded bg-[#0070F4] text-white font-bold text-xs flex items-center justify-center">
                FD
              </span>
              <span className="font-bold text-[15px] tracking-tight text-slate-900">
                FinDesk
              </span>
            </button>

            {companyName && companyName !== 'FinDesk' && (
              <>
                <span className="hidden sm:inline-block text-slate-300">|</span>
                <span className="hidden sm:inline-block text-xs font-medium text-slate-700 truncate max-w-[260px] xl:max-w-[360px]">
                  {companyName}
                </span>
              </>
            )}

            <Popover
              content={lanPopoverContent}
              trigger="click"
              placement="bottomLeft"
            >
              <button
                type="button"
                className={`inline-flex items-center gap-1.5 px-2.5 py-0.5 rounded-full border text-[11.5px] font-medium cursor-pointer transition-colors ${statusIndicator.pillClass} ${statusIndicator.textClass}`}
                title="Xem danh sách máy trạm đang kết nối LAN"
              >
                <span className={`w-2 h-2 rounded-full ${statusIndicator.dotClass}`} />
                <span className="truncate max-w-[190px] sm:max-w-none">
                  {statusIndicator.label}
                </span>
              </button>
            </Popover>
          </div>

          <Space size={8} className="shrink-0">
            <Button
              type="primary"
              size="small"
              icon={<ShoppingCartOutlined />}
              onClick={() => navigate('/pos')}
              className="font-medium"
            >
              <span className="hidden sm:inline">Bán hàng</span>
            </Button>

            <Popover
              content={lanPopoverContent}
              trigger="click"
              placement="bottomRight"
            >
              <Badge count={onlineClients.length} size="small" color="#0070F4">
                <Button
                  size="small"
                  type="text"
                  icon={<BellOutlined className="text-slate-600" />}
                  aria-label="Thông báo kết nối LAN"
                />
              </Badge>
            </Popover>

            <Dropdown menu={{ items: userMenuItems }} trigger={['click']} placement="bottomRight">
              <Button size="small" type="text" className="flex items-center gap-1.5 px-2">
                <UserOutlined className="text-slate-600" />
                <span className="hidden md:inline text-xs font-medium text-slate-800">
                  {user?.fullName || user?.username}
                </span>
                <DownOutlined className="text-[10px] text-slate-400" />
              </Button>
            </Dropdown>
          </Space>
        </div>
      </header>

      {/* Tầng 2: Thanh điều hướng chính xanh dương KiotViet (#0070F4) */}
      <nav className="bg-[#0070F4] shadow-sm">
        <div className="max-w-[1600px] mx-auto px-4 lg:px-6 h-11 flex items-center justify-between gap-2 overflow-x-auto">
          <div className="flex items-center gap-1">
            <button
              type="button"
              onClick={() => navigate('/')}
              className={navBtnClass(isActive('/'))}
            >
              <AppstoreOutlined />
              <span>Tổng quan</span>
            </button>

            <button
              type="button"
              onClick={() => navigate('/products')}
              className={navBtnClass(isActive('/products'))}
            >
              <ShopOutlined />
              <span>Hàng hóa</span>
            </button>

            <Dropdown menu={{ items: transactionMenu }} trigger={['hover', 'click']}>
              <button
                type="button"
                className={navBtnClass(
                  isActive('/purchases') ||
                    isActive('/sales-invoices') ||
                    isActive('/returns') ||
                    isActive('/stocktakes'),
                )}
              >
                <SwapOutlined />
                <span>Giao dịch</span>
                <DownOutlined className="text-[10px] opacity-80" />
              </button>
            </Dropdown>

            <Dropdown menu={{ items: partnerMenu }} trigger={['hover', 'click']}>
              <button type="button" className={navBtnClass(isActive('/partners'))}>
                <TeamOutlined />
                <span>Đối tác</span>
                <DownOutlined className="text-[10px] opacity-80" />
              </button>
            </Dropdown>

            <button
              type="button"
              onClick={() => navigate('/cashbook')}
              className={navBtnClass(isActive('/cashbook'))}
            >
              <WalletOutlined />
              <span>Sổ quỹ</span>
            </button>

            <Dropdown menu={{ items: reportMenu }} trigger={['hover', 'click']}>
              <button type="button" className={navBtnClass(isActive('/reports'))}>
                <BarChartOutlined />
                <span>Báo cáo</span>
                <DownOutlined className="text-[10px] opacity-80" />
              </button>
            </Dropdown>

            <button
              type="button"
              onClick={() => navigate('/settings')}
              className={navBtnClass(isActive('/settings'))}
            >
              <SettingOutlined />
              <span>Thiết lập</span>
            </button>
          </div>

          <button
            type="button"
            onClick={() => setMobileMenuOpen(!mobileMenuOpen)}
            className="hidden"
            aria-hidden="true"
          />
        </div>
      </nav>

      {/* Khu vực nội dung chính */}
      <main className="flex-1 max-w-[1600px] w-full mx-auto px-4 lg:px-6 py-4">
        <Outlet />
      </main>
    </div>
  );
}
