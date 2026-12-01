import { Navigate, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { Button } from 'antd';
import { LockOutlined } from '@ant-design/icons';
import { useAuthStore } from '../stores/useAuthStore';
import type { UserRoleName } from '../types/api';
import { formatRoleLabel } from '../utils/formatters';

interface RoleGuardProps {
  allowedRoles?: UserRoleName[];
  requireCostPermission?: boolean;
}

export function RequireAuth() {
  const isAuthenticated = useAuthStore((s) => s.isAuthenticated);
  const location = useLocation();

  if (!isAuthenticated) {
    return <Navigate to="/login" state={{ from: location }} replace />;
  }

  return <Outlet />;
}

export function RoleGuard({ allowedRoles, requireCostPermission }: RoleGuardProps) {
  const user = useAuthStore((s) => s.user);
  const navigate = useNavigate();

  if (!user) {
    return <Navigate to="/login" replace />;
  }

  const roleAllowed =
    !allowedRoles || allowedRoles.includes(user.role as UserRoleName);
  const costAllowed = !requireCostPermission || user.canViewCostAndProfit;

  if (!roleAllowed || !costAllowed) {
    return (
      <div className="bg-white border border-slate-200 rounded-md p-10 flex flex-col items-center justify-center text-center max-w-lg mx-auto mt-6">
        <div className="w-12 h-12 rounded-full bg-[#EFF6FF] border border-blue-200 text-[#0070F4] flex items-center justify-center text-xl mb-4">
          <LockOutlined />
        </div>
        <h2 className="text-lg font-semibold text-slate-900 m-0">
          Không đủ quyền truy cập
        </h2>
        <p className="text-sm text-slate-600 mt-1.5 mb-5">
          Tài khoản <strong>{user.username}</strong> ({formatRoleLabel(user.role)}) không được phép truy cập mục dữ liệu này.
        </p>
        <Button type="primary" onClick={() => navigate('/')}>
          Quay về Tổng quan
        </Button>
      </div>
    );
  }

  return <Outlet />;
}
