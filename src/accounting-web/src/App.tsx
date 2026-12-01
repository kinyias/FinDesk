import { useEffect } from 'react';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { QueryClientProvider } from '@tanstack/react-query';
import { ConfigProvider, Spin } from 'antd';
import viVN from 'antd/locale/vi_VN';
import dayjs from 'dayjs';
import 'dayjs/locale/vi';
import { queryClient } from './api/queryClient';
import { RequireAuth, RoleGuard } from './components/RoleGuard';
import { LoginPage } from './features/auth/LoginPage';
import { ModulePlaceholderPage } from './features/common/ModulePlaceholderPage';
import { OverviewPage } from './features/overview/OverviewPage';
import { ProductsPage } from './features/products/ProductsPage';
import { SettingsPage } from './features/settings/SettingsPage';
import { FinDeskLayout } from './layouts/FinDeskLayout';
import { useAppConfigStore } from './stores/useAppConfigStore';

dayjs.locale('vi');

function AppRoutes() {
  const isHydrated = useAppConfigStore((s) => s.isHydrated);
  const hydrate = useAppConfigStore((s) => s.hydrate);

  useEffect(() => {
    void hydrate();
  }, [hydrate]);

  if (!isHydrated) {
    return (
      <div className="min-h-screen flex items-center justify-center bg-[#F4F6F8]">
        <Spin size="large" tip="Đang khởi tạo FinDesk..." />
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

          <Route
            path="/pos"
            element={
              <ModulePlaceholderPage
                title="Màn hình Bán hàng (POS đa tab)"
                sprintLabel="Phase 4 · Sprint 6–7"
                description="Lập hóa đơn bán hàng tốc độ cao (F3/F4/F9), khóa tồn kho đồng thời trên LAN và In Kép (Phiếu giao hàng ẩn giá + Phiếu tính tiền)."
              />
            }
          />
          <Route
            path="/purchases"
            element={
              <ModulePlaceholderPage
                title="Nhập hàng & Phân bổ chi phí"
                sprintLabel="Phase 3 · Sprint 4–5"
                description="Lập hóa đơn mua hàng, phân bổ chiết khấu/chi phí vận chuyển và tự động tính Giá vốn bình quân gia quyền di động (MAC)."
              />
            }
          />
          <Route
            path="/sales-invoices"
            element={
              <ModulePlaceholderPage
                title="Hóa đơn Bán hàng"
                sprintLabel="Phase 4 · Sprint 6–7"
                description="Quản lý hóa đơn bán hàng, tra cứu công nợ và in lại Phiếu giao hàng / Phiếu tính tiền."
              />
            }
          />
          <Route
            path="/returns"
            element={
              <ModulePlaceholderPage
                title="Trả hàng Nhập & Trả hàng Bán"
                sprintLabel="Phase 3 & 4"
                description="Xử lý hoàn trả hàng nhập NCC và khách trả hàng bán kèm tự động tính lại giá vốn."
              />
            }
          />
          <Route
            path="/partners/customers"
            element={
              <ModulePlaceholderPage
                title="Danh mục Khách hàng"
                sprintLabel="Phase 2 · Sprint 3"
                description="Quản lý hồ sơ khách hàng, công nợ đầu kỳ và lịch sử giao dịch."
              />
            }
          />
          <Route
            path="/partners/suppliers"
            element={
              <ModulePlaceholderPage
                title="Danh mục Nhà cung cấp"
                sprintLabel="Phase 2 · Sprint 3"
                description="Quản lý nhà cung cấp, công nợ phải trả và chứng từ nhập hàng."
              />
            }
          />
          <Route
            path="/cashbook"
            element={
              <ModulePlaceholderPage
                title="Sổ quỹ Tiền mặt & Ngân hàng"
                sprintLabel="Phase 2 & 5"
                description="Lập phiếu thu/chi công nợ, chi phí vận hành và theo dõi tồn quỹ."
              />
            }
          />
          <Route
            path="/reports/debt"
            element={
              <ModulePlaceholderPage
                title="Báo cáo Công nợ Phải thu / Phải trả"
                sprintLabel="Phase 5 · Sprint 9"
                description="Tổng hợp công nợ đầu kỳ, phát sinh, cuối kỳ và sổ chi tiết đối chiếu Excel."
              />
            }
          />
          <Route
            path="/reports/inventory"
            element={
              <ModulePlaceholderPage
                title="Báo cáo Xuất – Nhập – Tồn & Thẻ kho"
                sprintLabel="Phase 5 · Sprint 9"
                description="Theo dõi số lượng và giá trị tồn kho theo kỳ, tra cứu thẻ kho từng mã hàng."
              />
            }
          />

          <Route element={<RoleGuard allowedRoles={['Admin', 'Accountant']} requireCostPermission />}>
            <Route
              path="/reports/profit"
              element={
                <ModulePlaceholderPage
                  title="Báo cáo Lợi nhuận đa chiều"
                  sprintLabel="Phase 5 · Sprint 10"
                  description="Phân tích Doanh thu thuần, Giá vốn (COGS), Lợi nhuận gộp và Lợi nhuận ròng (chỉ dành cho Admin & Kế toán)."
                />
              }
            />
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
      <QueryClientProvider client={queryClient}>
        <BrowserRouter>
          <AppRoutes />
        </BrowserRouter>
      </QueryClientProvider>
    </ConfigProvider>
  );
}

export default App;
