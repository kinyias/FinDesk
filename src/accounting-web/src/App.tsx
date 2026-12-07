import { useEffect } from 'react';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { QueryClientProvider } from '@tanstack/react-query';
import { App as AntdApp, ConfigProvider, Spin } from 'antd';
import viVN from 'antd/locale/vi_VN';
import dayjs from 'dayjs';
import 'dayjs/locale/vi';
import utc from 'dayjs/plugin/utc';
import timezone from 'dayjs/plugin/timezone';
import { queryClient } from './api/queryClient';
import { RequireAuth, RoleGuard } from './components/RoleGuard';
import { LoginPage } from './features/auth/LoginPage';
import { CashbookPage } from './features/cashbook/CashbookPage';
import { OverviewPage } from './features/overview/OverviewPage';
import { PartnersPage } from './features/partners/PartnersPage';
import { ProductsPage } from './features/products/ProductsPage';
import { PurchaseInvoicesPage } from './features/purchases/PurchaseInvoicesPage';
import { PurchaseOrderEditorPage } from './features/purchases/PurchaseOrderEditorPage';
import { PurchaseReturnEditorPage } from './features/purchases/PurchaseReturnEditorPage';
import { ReturnsPage } from './features/purchases/ReturnsPage';
import { DebtReportPage } from './features/reports/DebtReportPage';
import { InventoryReportPage } from './features/reports/InventoryReportPage';
import { ProfitReportPage } from './features/reports/ProfitReportPage';
import { PosPage } from './features/sales/PosPage';
import { SalesInvoicesPage } from './features/sales/SalesInvoicesPage';
import { SalesReturnEditorPage } from './features/sales/SalesReturnEditorPage';
import { SettingsPage } from './features/settings/SettingsPage';
import { StocktakeEditorPage } from './features/stocktakes/StocktakeEditorPage';
import { StocktakesPage } from './features/stocktakes/StocktakesPage';
import { FinDeskLayout } from './layouts/FinDeskLayout';
import { useAppConfigStore } from './stores/useAppConfigStore';

dayjs.extend(utc);
dayjs.extend(timezone);
dayjs.tz.setDefault('Asia/Ho_Chi_Minh');
dayjs.locale('vi');

function AppRoutes() {
  const isHydrated = useAppConfigStore((s) => s.isHydrated);
  const hydrate = useAppConfigStore((s) => s.hydrate);

  useEffect(() => {
    void hydrate();
  }, [hydrate]);

  if (!isHydrated) {
    return (
      <div className="min-h-screen flex flex-col gap-2 items-center justify-center bg-[#F4F6F8] text-xs text-slate-600">
        <Spin size="large" />
        <span>Đang khởi tạo FinDesk...</span>
      </div>
    );
  }

  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />

      <Route element={<RequireAuth />}>
        <Route element={<FinDeskLayout />}>
          <Route path="/" element={<OverviewPage />} />
          <Route path="/products" element={<ProductsPage />} />
          <Route path="/settings" element={<SettingsPage />} />

          <Route path="/pos" element={<PosPage />} />
          <Route path="/purchases" element={<PurchaseInvoicesPage />} />
          <Route element={<RoleGuard allowedRoles={['Admin', 'Accountant']} requireCostPermission />}>
            <Route path="/purchases/new" element={<PurchaseOrderEditorPage />} />
            <Route path="/purchases/:id/edit" element={<PurchaseOrderEditorPage />} />
          </Route>
          <Route path="/sales-invoices" element={<SalesInvoicesPage />} />
          <Route path="/returns" element={<ReturnsPage />} />
          <Route path="/returns/sales/new" element={<SalesReturnEditorPage />} />
          <Route element={<RoleGuard allowedRoles={['Admin', 'Accountant']} requireCostPermission />}>
            <Route path="/returns/purchases/new" element={<PurchaseReturnEditorPage />} />
          </Route>
          <Route path="/stocktakes" element={<StocktakesPage />} />
          <Route element={<RoleGuard allowedRoles={['Admin', 'Accountant']} requireCostPermission />}>
            <Route path="/stocktakes/new" element={<StocktakeEditorPage />} />
            <Route path="/stocktakes/:id/edit" element={<StocktakeEditorPage />} />
          </Route>
          <Route path="/partners/customers" element={<PartnersPage defaultMode="Customer" />} />
          <Route path="/partners/suppliers" element={<PartnersPage defaultMode="Supplier" />} />
          <Route path="/cashbook" element={<CashbookPage />} />
          <Route path="/reports/debt" element={<DebtReportPage />} />
          <Route path="/reports/inventory" element={<InventoryReportPage />} />

          <Route element={<RoleGuard allowedRoles={['Admin', 'Accountant']} requireCostPermission />}>
            <Route path="/reports/profit" element={<ProfitReportPage />} />
          </Route>
        </Route>
      </Route>

      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}

export function App() {
  return (
    <ConfigProvider
      locale={viVN}
      theme={{
        token: {
          colorPrimary: '#0070F4',
          colorPrimaryHover: '#0052CC',
          colorBgLayout: '#F4F6F8',
          borderRadius: 6,
          fontFamily: '"Be Vietnam Pro", "Inter", "Segoe UI", system-ui, -apple-system, sans-serif',
        },
      }}
    >
      <AntdApp>
        <QueryClientProvider client={queryClient}>
          <BrowserRouter>
            <AppRoutes />
          </BrowserRouter>
        </QueryClientProvider>
      </AntdApp>
    </ConfigProvider>
  );
}

export default App;
