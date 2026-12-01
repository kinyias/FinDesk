import { create } from 'zustand';
import { createJSONStorage, persist, type StateStorage } from 'zustand/middleware';
import { desktopBridge } from '../bridge/desktopBridge';
import type { PaperSize } from '../print-templates/printTypes';

const memoryStorage: StateStorage = {
  getItem: () => null,
  setItem: () => undefined,
  removeItem: () => undefined,
};

function getSafeStorage(): StateStorage {
  if (typeof window !== 'undefined' && typeof window.localStorage !== 'undefined') {
    return window.localStorage;
  }
  return memoryStorage;
}

export function normalizePaperSize(raw: string | null | undefined, fallback: PaperSize = 'A4'): PaperSize {
  if (!raw) {
    return fallback;
  }
  const upper = raw.trim().toUpperCase();
  if (upper === 'A4') return 'A4';
  if (upper === 'A5' || upper === 'A5PORTRAIT') return 'A5';
  if (upper === 'A5LANDSCAPE' || upper === 'A5_LANDSCAPE' || upper === 'A5-LANDSCAPE') return 'A5Landscape';
  if (upper === 'K80' || upper === '80MM') return 'K80';
  return fallback;
}

export interface PrintSettingsState {
  deliveryPrinterName: string;
  deliveryPaperSize: PaperSize;
  invoicePrinterName: string;
  invoicePaperSize: PaperSize;
  autoPrintBothOnF9: boolean;

  hydrateFromDesktopConfig: (cfg: {
    isDesktopShell: boolean;
    deliveryPrinterName?: string;
    deliveryPaperSize?: string;
    invoicePrinterName?: string;
    invoicePaperSize?: string;
  }) => void;

  saveLocalPrintSettings: (patch: {
    deliveryPrinterName: string;
    deliveryPaperSize: PaperSize;
    invoicePrinterName: string;
    invoicePaperSize: PaperSize;
    autoPrintBothOnF9: boolean;
  }) => Promise<void>;
}

export const usePrintSettingsStore = create<PrintSettingsState>()(
  persist(
    (set) => ({
      deliveryPrinterName: '',
      deliveryPaperSize: 'A5',
      invoicePrinterName: '',
      invoicePaperSize: 'A4',
      autoPrintBothOnF9: true,

      hydrateFromDesktopConfig: (cfg) => {
        if (!cfg.isDesktopShell) {
          return;
        }
        set((state) => ({
          deliveryPrinterName: cfg.deliveryPrinterName ?? state.deliveryPrinterName,
          deliveryPaperSize: cfg.deliveryPaperSize
            ? normalizePaperSize(cfg.deliveryPaperSize, 'A5')
            : state.deliveryPaperSize,
          invoicePrinterName: cfg.invoicePrinterName ?? state.invoicePrinterName,
          invoicePaperSize: cfg.invoicePaperSize
            ? normalizePaperSize(cfg.invoicePaperSize, 'A4')
            : state.invoicePaperSize,
        }));
      },

      saveLocalPrintSettings: async (patch) => {
        const deliveryPaperSize = normalizePaperSize(patch.deliveryPaperSize, 'A5');
        const invoicePaperSize = normalizePaperSize(patch.invoicePaperSize, 'A4');

        set({
          deliveryPrinterName: patch.deliveryPrinterName,
          deliveryPaperSize,
          invoicePrinterName: patch.invoicePrinterName,
          invoicePaperSize,
          autoPrintBothOnF9: patch.autoPrintBothOnF9,
        });

        await desktopBridge.savePrinterConfig({
          deliveryPrinterName: patch.deliveryPrinterName,
          deliveryPaperSize,
          invoicePrinterName: patch.invoicePrinterName,
          invoicePaperSize,
        });
      },
    }),
    {
      name: 'findesk-print-settings-v1',
      storage: createJSONStorage(getSafeStorage),
    },
  ),
);
