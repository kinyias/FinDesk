import { create } from 'zustand';
import type { AuthResponse, CurrentUserDto } from '../types/api';

const AUTH_STORAGE_KEY = 'findesk_auth_session';

interface StoredAuth {
  accessToken: string;
  refreshToken: string;
  expiresAt: string;
  user: CurrentUserDto;
}

function loadStoredAuth(): StoredAuth | null {
  try {
    const raw = localStorage.getItem(AUTH_STORAGE_KEY);
    if (!raw) {
      return null;
    }
    const parsed = JSON.parse(raw) as StoredAuth;
    if (!parsed.accessToken || !parsed.refreshToken || !parsed.user) {
      return null;
    }
    return parsed;
  } catch {
    return null;
  }
}

interface AuthState {
  accessToken: string | null;
  refreshToken: string | null;
  expiresAt: string | null;
  user: CurrentUserDto | null;
  isAuthenticated: boolean;
  setAuth: (auth: AuthResponse) => void;
  updateUser: (user: CurrentUserDto) => void;
  clearAuth: () => void;
}

const initial = typeof window !== 'undefined' ? loadStoredAuth() : null;

export const useAuthStore = create<AuthState>((set) => ({
  accessToken: initial?.accessToken ?? null,
  refreshToken: initial?.refreshToken ?? null,
  expiresAt: initial?.expiresAt ?? null,
  user: initial?.user ?? null,
  isAuthenticated: Boolean(initial?.accessToken && initial?.user),

  setAuth: (auth: AuthResponse) => {
    const stored: StoredAuth = {
      accessToken: auth.accessToken,
      refreshToken: auth.refreshToken,
      expiresAt: auth.expiresAt,
      user: auth.user,
    };
    localStorage.setItem(AUTH_STORAGE_KEY, JSON.stringify(stored));
    set({
      accessToken: auth.accessToken,
      refreshToken: auth.refreshToken,
      expiresAt: auth.expiresAt,
      user: auth.user,
      isAuthenticated: true,
    });
  },

  updateUser: (user: CurrentUserDto) => {
    set((state) => {
      if (state.accessToken && state.refreshToken && state.expiresAt) {
        localStorage.setItem(
          AUTH_STORAGE_KEY,
          JSON.stringify({
            accessToken: state.accessToken,
            refreshToken: state.refreshToken,
            expiresAt: state.expiresAt,
            user,
          }),
        );
      }
      return { user };
    });
  },

  clearAuth: () => {
    localStorage.removeItem(AUTH_STORAGE_KEY);
    set({
      accessToken: null,
      refreshToken: null,
      expiresAt: null,
      user: null,
      isAuthenticated: false,
    });
  },
}));
