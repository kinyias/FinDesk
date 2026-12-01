export type UserRoleName = 'Admin' | 'Accountant' | 'SalesStaff';

export interface CurrentUserDto {
  id: string;
  username: string;
  fullName: string;
  email: string | null;
  phone: string | null;
  role: UserRoleName | string;
  canViewCostAndProfit: boolean;
  isActive: boolean;
  lastLoginAt: string | null;
}

export interface AuthResponse {
  accessToken: string;
  refreshToken: string;
  expiresAt: string;
  user: CurrentUserDto;
}

export interface LoginRequest {
  username: string;
  password: string;
}

export interface RoleDto {
  id: string;
  name: string;
  roleCode: string;
  description: string | null;
  canViewCostAndProfit: boolean;
}

export interface UserDto {
  id: string;
  username: string;
  fullName: string;
  email: string | null;
  phone: string | null;
  roleId: string;
  roleName: string;
  canViewCostAndProfit: boolean;
  isActive: boolean;
  lastLoginAt: string | null;
  createdAt: string;
}

export interface CreateUserRequest {
  username: string;
  password: string;
  fullName: string;
  email?: string | null;
  phone?: string | null;
  roleId: string;
  isActive: boolean;
}

export interface UpdateUserRequest {
  fullName: string;
  email?: string | null;
  phone?: string | null;
  roleId: string;
  isActive: boolean;
}

export interface SystemSettingDto {
  id: string;
  key: string;
  value: string;
  dataType: string;
  description: string | null;
  updatedAt: string;
  updatedBy: string;
}

export interface ProductSummaryDto {
  id: string;
  sku: string;
  barcode: string | null;
  name: string;
  categoryId: string | null;
  categoryName: string | null;
  unitId: string;
  unitName: string;
  defaultSalePrice: number;
  currentAvgCost?: number;
  currentStock: number;
  minStock: number;
  specification: string | null;
  isActive: boolean;
}

export interface ConnectedClientDto {
  connectionId: string;
  userId: string | null;
  userName: string;
  fullName: string;
  role: string;
  machineName: string;
  ipAddress: string;
  connectedAtUtc: string;
}

export interface LanClientsResponse {
  serverMachineName: string;
  serverLanIps: string[];
  clientCount: number;
  clients: ConnectedClientDto[];
}

export interface HealthResponse {
  status: string;
  service: string;
  timestampUtc: string;
  machineName: string;
}

export interface ApiProblemDetails {
  title?: string;
  detail?: string;
  status?: number;
  errorCode?: string;
  errors?: Record<string, string[]>;
}
