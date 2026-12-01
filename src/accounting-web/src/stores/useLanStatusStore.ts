import { create } from 'zustand';
import type { ConnectedClientDto } from '../types/api';

export type LanConnectionStatus = 'connected' | 'reconnecting' | 'disconnected';

interface LanStatusState {
  status: LanConnectionStatus;
  serverIpLabel: string;
  onlineClients: ConnectedClientDto[];
  lastError: string | null;
  lastSyncedAt: string | null;
  setStatus: (status: LanConnectionStatus, serverIpLabel: string, error?: string | null) => void;
  setOnlineClients: (clients: ConnectedClientDto[]) => void;
  reset: () => void;
}

export const useLanStatusStore = create<LanStatusState>((set) => ({
  status: 'disconnected',
  serverIpLabel: 'localhost:5000',
  onlineClients: [],
  lastError: null,
  lastSyncedAt: null,

  setStatus: (status, serverIpLabel, error = null) =>
    set({
      status,
      serverIpLabel,
      lastError: error,
      lastSyncedAt: status === 'connected' ? new Date().toISOString() : undefined,
    }),

  setOnlineClients: (clients) =>
    set({
      onlineClients: clients,
      lastSyncedAt: new Date().toISOString(),
    }),

  reset: () =>
    set({
      status: 'disconnected',
      onlineClients: [],
      lastError: null,
    }),
}));
