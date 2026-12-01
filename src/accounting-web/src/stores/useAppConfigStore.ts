import { create } from 'zustand';
import { desktopBridge, type DesktopAppConfig } from '../bridge/desktopBridge';
import { usePrintSettingsStore } from './usePrintSettingsStore';

interface AppConfigState {
  isHydrated: boolean;
  isDesktopShell: boolean;
  mode: 'Server' | 'Client';
  serverUrl: string;
  machineName: string;
  companyName: string;
  printers: string[];
  defaultPrinter: string | null;
  hydrate: () => Promise<DesktopAppConfig>;
  setServerUrl: (url: string) => Promise<void>;
  setCompanyName: (name: string) => void;
  refreshPrinters: () => Promise<void>;
}

export const useAppConfigStore = create<AppConfigState>((set) => ({
  isHydrated: false,
  isDesktopShell: false,
  mode: 'Server',
  serverUrl: (import.meta.env.VITE_API_BASE_URL as string | undefined) ?? 'http://localhost:5000',
  machineName: 'LOCAL',
  companyName: 'Công ty TNHH FinDesk Demo',
  printers: [],
  defaultPrinter: null,

  hydrate: async () => {
    const config = await desktopBridge.getAppConfig();
    const printersRes = await desktopBridge.getInstalledPrinters().catch(() => ({
      defaultPrinter: null,
      printers: [],
    }));

    set({
      isHydrated: true,
      isDesktopShell: config.isDesktopShell,
      mode: config.mode,
      serverUrl: config.serverUrl,
      machineName: config.machineName,
      printers: printersRes.printers,
      defaultPrinter: printersRes.defaultPrinter,
    });

    usePrintSettingsStore.getState().hydrateFromDesktopConfig(config);

    return config;
  },

  setServerUrl: async (url: string) => {
    const res = await desktopBridge.saveServerUrl(url);
    set({ serverUrl: res.serverUrl });
  },

  setCompanyName: (companyName: string) => {
    set({ companyName: companyName || 'Công ty TNHH FinDesk Demo' });
  },

  refreshPrinters: async () => {
    const printersRes = await desktopBridge.getInstalledPrinters();
    set({
      printers: printersRes.printers,
      defaultPrinter: printersRes.defaultPrinter,
    });
  },
}));
