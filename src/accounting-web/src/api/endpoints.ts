import { httpClient } from './httpClient';
import type {
  AuthResponse,
  CreateUserRequest,
  CurrentUserDto,
  HealthResponse,
  LanClientsResponse,
  LoginRequest,
  ProductSummaryDto,
  RoleDto,
  SystemSettingDto,
  UpdateUserRequest,
  UserDto,
} from '../types/api';

export const apiEndpoints = {
  health: async () => (await httpClient.get<HealthResponse>('/api/health')).data,

  login: async (payload: LoginRequest) =>
    (await httpClient.post<AuthResponse>('/api/auth/login', payload)).data,

  logout: async (refreshToken: string) => {
    await httpClient.post('/api/auth/logout', { refreshToken });
  },

  getMe: async () => (await httpClient.get<CurrentUserDto>('/api/auth/me')).data,

  getProducts: async () => (await httpClient.get<ProductSummaryDto[]>('/api/products')).data,

  getUsers: async () => (await httpClient.get<UserDto[]>('/api/users')).data,

  getRoles: async () => (await httpClient.get<RoleDto[]>('/api/roles')).data,

  createUser: async (payload: CreateUserRequest) =>
    (await httpClient.post<UserDto>('/api/users', payload)).data,

  updateUser: async (id: string, payload: UpdateUserRequest) =>
    (await httpClient.put<UserDto>(`/api/users/${id}`, payload)).data,

  resetUserPassword: async (id: string, newPassword: string) => {
    await httpClient.post(`/api/users/${id}/reset-password`, { newPassword });
  },

  getSystemSettings: async () =>
    (await httpClient.get<SystemSettingDto[]>('/api/system-settings')).data,

  upsertSystemSetting: async (
    key: string,
    payload: { value: string; dataType?: string; description?: string },
  ) => (await httpClient.put<SystemSettingDto>(`/api/system-settings/${encodeURIComponent(key)}`, payload)).data,

  getOnlineLanClients: async () =>
    (await httpClient.get<LanClientsResponse>('/api/lan/clients')).data,
};
