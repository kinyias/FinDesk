import axios, { AxiosError, type InternalAxiosRequestConfig } from 'axios';
import { useAppConfigStore } from '../stores/useAppConfigStore';
import { useAuthStore } from '../stores/useAuthStore';
import type { ApiProblemDetails, AuthResponse } from '../types/api';

interface RetryableConfig extends InternalAxiosRequestConfig {
  _retry?: boolean;
}

export const httpClient = axios.create({
  timeout: 15000,
  headers: {
    'Content-Type': 'application/json',
  },
});

let refreshPromise: Promise<string | null> | null = null;

async function performTokenRefresh(): Promise<string | null> {
  const { refreshToken, setAuth, clearAuth } = useAuthStore.getState();
  const { serverUrl, machineName } = useAppConfigStore.getState();

  if (!refreshToken) {
    clearAuth();
    return null;
  }

  try {
    const response = await axios.post<AuthResponse>(
      `${serverUrl}/api/auth/refresh`,
      { refreshToken },
      {
        headers: {
          'Content-Type': 'application/json',
          'X-Machine-Name': machineName,
        },
      },
    );
    setAuth(response.data);
    return response.data.accessToken;
  } catch {
    clearAuth();
    return null;
  }
}

httpClient.interceptors.request.use((config) => {
  const { serverUrl, machineName } = useAppConfigStore.getState();
  const { accessToken } = useAuthStore.getState();

  config.baseURL = serverUrl;
  config.headers.set('X-Machine-Name', machineName);

  if (accessToken && !config.headers.has('Authorization')) {
    config.headers.set('Authorization', `Bearer ${accessToken}`);
  }

  return config;
});

httpClient.interceptors.response.use(
  (response) => response,
  async (error: AxiosError<ApiProblemDetails>) => {
    const originalRequest = error.config as RetryableConfig | undefined;
    const status = error.response?.status;

    if (
      status === 401 &&
      originalRequest &&
      !originalRequest._retry &&
      !originalRequest.url?.includes('/api/auth/login') &&
      !originalRequest.url?.includes('/api/auth/refresh') &&
      !originalRequest.url?.includes('/api/auth/forgot-password') &&
      !originalRequest.url?.includes('/api/auth/reset-password')
    ) {
      originalRequest._retry = true;

      if (!refreshPromise) {
        refreshPromise = performTokenRefresh().finally(() => {
          refreshPromise = null;
        });
      }

      const newAccessToken = await refreshPromise;
      if (newAccessToken) {
        originalRequest.headers.set('Authorization', `Bearer ${newAccessToken}`);
        return httpClient(originalRequest);
      }
    }

    return Promise.reject(error);
  },
);

export function getApiErrorMessage(error: unknown, fallback = 'Đã xảy ra lỗi kết nối máy chủ.'): string {
  if (axios.isAxiosError<ApiProblemDetails>(error)) {
    const data = error.response?.data;
    if (data?.errors) {
      const firstErrors = Object.values(data.errors).flat();
      if (firstErrors.length > 0) {
        return firstErrors[0];
      }
    }
    if (data?.detail) {
      return data.detail;
    }
    if (data?.title) {
      return data.title;
    }
    if (!error.response) {
      return 'Không thể kết nối tới máy chủ FinDesk LAN. Vui lòng kiểm tra IP hoặc mạng nội bộ.';
    }
  }
  if (error instanceof Error && error.message) {
    return error.message;
  }
  return fallback;
}
