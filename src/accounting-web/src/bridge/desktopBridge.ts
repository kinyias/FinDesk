export interface DesktopAppConfig {
  mode: 'Server' | 'Client';
  serverUrl: string;
  uiUrl: string;
  machineName: string;
  isDesktopShell: boolean;
  deliveryPrinterName: string;
  invoicePrinterName: string;
  deliveryPaperSize: 'A4' | 'A5' | 'A5Landscape' | 'K80' | string;
  invoicePaperSize: 'A4' | 'A5' | 'A5Landscape' | 'K80' | string;
  silentPrint: boolean;
}

export interface SavePrinterConfigPayload {
  deliveryPrinterName: string;
  deliveryPaperSize: string;
  invoicePrinterName: string;
  invoicePaperSize: string;
  silentPrint: boolean;
}

export interface SilentPrintBridgeResult {
  success: boolean;
  templateType: 'delivery' | 'invoice' | string;
  printerName: string;
  paperSize: string;
  printStatus: string;
  message: string;
}

export interface InstalledPrintersResult {
  defaultPrinter: string | null;
  printers: string[];
}

export interface BridgeHealthResult {
  isHealthy: boolean;
  message: string;
  serverMachineName: string | null;
}

interface HostBridgeComObject {
  getAppConfig(): Promise<string> | string;
  saveServerUrl(url: string): Promise<string> | string;
  savePrinterConfig(
    deliveryPrinterName: string,
    deliveryPaperSize: string,
    invoicePrinterName: string,
    invoicePaperSize: string,
    silentPrint: boolean,
  ): Promise<string> | string;
  silentPrint(templateType: string, htmlContent: string, paperSize: string): Promise<string> | string;
  showPrintPreview(): Promise<string> | string;
  getInstalledPrinters(): Promise<string> | string;
  getMachineName(): Promise<string> | string;
  openLanConfig(): Promise<void> | void;
  selectFolder(initialPath?: string): Promise<string> | string;
}

interface WebView2Api {
  hostObjects?: {
    findeskBridge?: HostBridgeComObject;
  };
  postMessage?: (message: unknown) => void;
  addEventListener?: (type: string, listener: (event: MessageEvent) => void) => void;
  removeEventListener?: (type: string, listener: (event: MessageEvent) => void) => void;
}

declare global {
  interface Window {
    chrome?: {
      webview?: WebView2Api;
    };
  }
}

const STORAGE_SERVER_URL_KEY = 'findesk_server_url';
const STORAGE_MACHINE_NAME_KEY = 'findesk_machine_name';

function normalizeUrl(raw: string): string {
  const trimmed = raw.trim();
  const withScheme = /^https?:\/\//i.test(trimmed) ? trimmed : `http://${trimmed}`;
  return withScheme.replace(/\/+$/, '');
}

function getWebView(): WebView2Api | undefined {
  return typeof window !== 'undefined' ? window.chrome?.webview : undefined;
}

function invokeWebMessage<T>(method: string, payload?: Record<string, unknown>): Promise<T> {
  const webview = getWebView();
  if (!webview?.postMessage || !webview.addEventListener || !webview.removeEventListener) {
    return Promise.reject(new Error('WebView2 postMessage is unavailable.'));
  }

  return new Promise<T>((resolve, reject) => {
    const id = `${Date.now()}-${Math.random().toString(36).slice(2, 9)}`;
    const timer = window.setTimeout(() => {
      webview.removeEventListener?.('message', onMessage);
      reject(new Error(`Timeout waiting for bridge response (${method}).`));
    }, 8000);

    const onMessage = (event: MessageEvent) => {
      let parsed: { id?: string; ok?: boolean; data?: T; error?: string } | null = null;
      try {
        parsed = typeof event.data === 'string' ? JSON.parse(event.data) : event.data;
      } catch {
        return;
      }

      if (!parsed || parsed.id !== id) {
        return;
      }

      window.clearTimeout(timer);
      webview.removeEventListener?.('message', onMessage);
      if (parsed.ok) {
        resolve(parsed.data as T);
      } else {
        reject(new Error(parsed.error || 'Lỗi giao tiếp DesktopShell Bridge.'));
      }
    };

    webview.addEventListener?.('message', onMessage);
    webview.postMessage?.({ id, method, payload });
  });
}

function getBrowserFallbackServerUrl(): string {
  const stored = localStorage.getItem(STORAGE_SERVER_URL_KEY);
  if (stored) {
    return normalizeUrl(stored);
  }
  const envUrl = import.meta.env.VITE_API_BASE_URL as string | undefined;
  if (envUrl) {
    return normalizeUrl(envUrl);
  }
  if (typeof window !== 'undefined' && window.location.port !== '5173') {
    return window.location.origin;
  }
  return 'http://localhost:5000';
}

function getBrowserFallbackMachineName(): string {
  const existing = localStorage.getItem(STORAGE_MACHINE_NAME_KEY);
  if (existing) {
    return existing;
  }
  const generated = `WEB-${Math.random().toString(36).slice(2, 6).toUpperCase()}`;
  localStorage.setItem(STORAGE_MACHINE_NAME_KEY, generated);
  return generated;
}

export const desktopBridge = {
  isDesktopShell(): boolean {
    const webview = getWebView();
    return Boolean(webview?.hostObjects?.findeskBridge || webview?.postMessage);
  },

  async getAppConfig(): Promise<DesktopAppConfig> {
    const host = getWebView()?.hostObjects?.findeskBridge;
    if (host) {
      const json = await host.getAppConfig();
      const parsed = JSON.parse(json) as Partial<DesktopAppConfig>;
      return {
        ...(parsed as DesktopAppConfig),
        silentPrint: typeof parsed.silentPrint === 'boolean' ? parsed.silentPrint : true,
      };
    }

    if (getWebView()?.postMessage) {
      const parsed = await invokeWebMessage<Partial<DesktopAppConfig>>('getAppConfig');
      return {
        ...(parsed as DesktopAppConfig),
        silentPrint: typeof parsed.silentPrint === 'boolean' ? parsed.silentPrint : true,
      };
    }

    const serverUrl = getBrowserFallbackServerUrl();
    return {
      mode: 'Client',
      serverUrl,
      uiUrl: typeof window !== 'undefined' ? window.location.origin : serverUrl,
      machineName: getBrowserFallbackMachineName(),
      isDesktopShell: false,
      deliveryPrinterName: '',
      invoicePrinterName: '',
      deliveryPaperSize: 'A5',
      invoicePaperSize: 'A4',
      silentPrint: true,
    };
  },

  async saveServerUrl(url: string): Promise<{ ok: boolean; serverUrl: string }> {
    const normalized = normalizeUrl(url);
    const host = getWebView()?.hostObjects?.findeskBridge;
    if (host) {
      const json = await host.saveServerUrl(normalized);
      return JSON.parse(json) as { ok: boolean; serverUrl: string };
    }

    if (getWebView()?.postMessage) {
      return invokeWebMessage<{ ok: boolean; serverUrl: string }>('saveServerUrl', {
        serverUrl: normalized,
      });
    }

    localStorage.setItem(STORAGE_SERVER_URL_KEY, normalized);
    return { ok: true, serverUrl: normalized };
  },

  async savePrinterConfig(payload: SavePrinterConfigPayload): Promise<SavePrinterConfigPayload & { ok: boolean }> {
    const webview = getWebView();
    if (webview?.postMessage) {
      return invokeWebMessage<SavePrinterConfigPayload & { ok: boolean }>('savePrinterConfig', {
        ...payload,
      });
    }

    const host = webview?.hostObjects?.findeskBridge;
    if (host) {
      const json = await host.savePrinterConfig(
        payload.deliveryPrinterName,
        payload.deliveryPaperSize,
        payload.invoicePrinterName,
        payload.invoicePaperSize,
        payload.silentPrint,
      );
      return JSON.parse(json) as SavePrinterConfigPayload & { ok: boolean };
    }

    return { ok: true, ...payload };
  },

  async showPrintPreview(): Promise<{ ok: boolean }> {
    const webview = getWebView();
    if (webview?.postMessage) {
      return invokeWebMessage<{ ok: boolean }>('showPrintPreview');
    }

    const host = webview?.hostObjects?.findeskBridge;
    if (host?.showPrintPreview) {
      const json = await host.showPrintPreview();
      return JSON.parse(json) as { ok: boolean };
    }

    return { ok: false };
  },

  async silentPrint(
    templateType: 'delivery' | 'invoice',
    htmlContent: string,
    paperSize: string,
  ): Promise<SilentPrintBridgeResult> {
    const webview = getWebView();
    if (webview?.postMessage) {
      return invokeWebMessage<SilentPrintBridgeResult>('silentPrint', {
        templateType,
        htmlContent,
        paperSize,
      });
    }

    const host = webview?.hostObjects?.findeskBridge;
    if (host) {
      const json = await host.silentPrint(templateType, htmlContent, paperSize);
      return JSON.parse(json) as SilentPrintBridgeResult;
    }

    return {
      success: false,
      templateType,
      printerName: '',
      paperSize,
      printStatus: 'BrowserFallbackRequired',
      message: 'Đang chạy trên trình duyệt ngoài WebView2.',
    };
  },

  async getInstalledPrinters(): Promise<InstalledPrintersResult> {
    const host = getWebView()?.hostObjects?.findeskBridge;
    if (host) {
      const json = await host.getInstalledPrinters();
      return JSON.parse(json) as InstalledPrintersResult;
    }

    if (getWebView()?.postMessage) {
      return invokeWebMessage<InstalledPrintersResult>('getInstalledPrinters');
    }

    return {
      defaultPrinter: null,
      printers: [],
    };
  },

  async getMachineName(): Promise<string> {
    const host = getWebView()?.hostObjects?.findeskBridge;
    if (host) {
      return await host.getMachineName();
    }

    if (getWebView()?.postMessage) {
      return invokeWebMessage<string>('getMachineName');
    }

    return getBrowserFallbackMachineName();
  },

  async openLanConfig(): Promise<void> {
    const host = getWebView()?.hostObjects?.findeskBridge;
    if (host) {
      await host.openLanConfig();
      return;
    }

    if (getWebView()?.postMessage) {
      await invokeWebMessage<boolean>('openLanConfig');
    }
  },

  async selectFolder(initialPath?: string): Promise<string | null> {
    if (getWebView()?.postMessage) {
      const res = await invokeWebMessage<{ folderPath?: string | null }>('selectFolder', {
        initialPath: initialPath ?? '',
      });
      return res.folderPath ?? null;
    }

    const host = getWebView()?.hostObjects?.findeskBridge;
    if (host) {
      const json = await host.selectFolder(initialPath ?? '');
      const parsed = JSON.parse(json) as { folderPath?: string | null };
      return parsed.folderPath ?? null;
    }

    return null;
  },

  async testServerConnection(url: string): Promise<BridgeHealthResult> {
    const normalized = normalizeUrl(url);
    if (getWebView()?.postMessage) {
      return invokeWebMessage<BridgeHealthResult>('testServerConnection', {
        serverUrl: normalized,
      });
    }

    try {
      const controller = new AbortController();
      const timeout = window.setTimeout(() => controller.abort(), 5000);
      const res = await fetch(`${normalized}/api/health`, { signal: controller.signal });
      window.clearTimeout(timeout);

      if (!res.ok) {
        return {
          isHealthy: false,
          message: `Máy chủ phản hồi mã lỗi HTTP ${res.status}.`,
          serverMachineName: null,
        };
      }

      const data = (await res.json()) as { machineName?: string };
      return {
        isHealthy: true,
        message: data.machineName
          ? `Kết nối thành công — Máy chủ: ${data.machineName}`
          : 'Kết nối máy chủ FinDesk thành công.',
        serverMachineName: data.machineName ?? null,
      };
    } catch (error) {
      return {
        isHealthy: false,
        message: `Không thể kết nối tới ${normalized}: ${error instanceof Error ? error.message : 'Lỗi mạng'}`,
        serverMachineName: null,
      };
    }
  },
};
