import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import { useAppConfigStore } from '../stores/useAppConfigStore';
import { useAuthStore } from '../stores/useAuthStore';
import { useLanStatusStore } from '../stores/useLanStatusStore';
import { usePosStore } from '../stores/usePosStore';
import type {
  ConnectedClientDto,
  ProductStockDto,
  SalesInvoiceCreatedEventDto,
} from '../types/api';
import { extractHostLabel } from '../utils/formatters';
import { queryClient } from './queryClient';

class LanSignalRClient {
  private connection: HubConnection | null = null;
  private activeUrl: string | null = null;
  private startQueue: Promise<void> = Promise.resolve();
  private generation = 0;

  start(): Promise<void> {
    const myGen = ++this.generation;
    this.startQueue = this.startQueue.then(() => this.startInternal(myGen));
    return this.startQueue;
  }

  private async startInternal(myGen: number): Promise<void> {
    if (myGen !== this.generation) {
      return;
    }

    const { accessToken } = useAuthStore.getState();
    const { serverUrl, machineName } = useAppConfigStore.getState();
    const hostLabel = extractHostLabel(serverUrl);
    const lanStore = useLanStatusStore.getState();

    if (!accessToken) {
      await this.stopInternal();
      return;
    }

    if (
      this.connection &&
      this.activeUrl === serverUrl &&
      this.connection.state !== HubConnectionState.Disconnected
    ) {
      return;
    }

    await this.stopInternal();

    if (myGen !== this.generation) {
      return;
    }

    const hubUrl = `${serverUrl}/hubs/lan-sync?machineName=${encodeURIComponent(machineName)}`;
    const conn = new HubConnectionBuilder()
      .withUrl(hubUrl, {
        accessTokenFactory: () => useAuthStore.getState().accessToken ?? '',
      })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(LogLevel.Warning)
      .build();

    conn.on('ClientsUpdated', (clients: ConnectedClientDto[]) => {
      if (this.connection === conn) {
        useLanStatusStore.getState().setOnlineClients(clients);
      }
    });

    const handleStockChanges = (stocks?: ProductStockDto[]) => {
      if (this.connection !== conn) {
        return;
      }
      if (Array.isArray(stocks) && stocks.length > 0) {
        usePosStore.getState().syncStocks(stocks);
      }
      void queryClient.invalidateQueries({ queryKey: ['products'] });
      void queryClient.invalidateQueries({ queryKey: ['products-quick-search'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-returns'] });
      void queryClient.invalidateQueries({ queryKey: ['sales-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['sales-returns'] });
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
    };

    conn.on('OnStockChanged', (stocks?: ProductStockDto[]) => {
      handleStockChanges(stocks);
    });

    conn.on('StockUpdated', (stocks?: ProductStockDto[]) => {
      handleStockChanges(stocks);
    });

    conn.on('OnSalesInvoiceCreated', (evt?: SalesInvoiceCreatedEventDto) => {
      if (this.connection !== conn) {
        return;
      }
      if (evt) {
        usePosStore.getState().recordRemoteSale(evt);
      }
      void queryClient.invalidateQueries({ queryKey: ['sales-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
    });

    conn.onreconnecting((err) => {
      if (this.connection === conn) {
        useLanStatusStore
          .getState()
          .setStatus('reconnecting', hostLabel, err?.message ?? 'Đang kết nối lại máy chủ...');
      }
    });

    conn.onreconnected(async () => {
      if (this.connection !== conn) {
        return;
      }
      useLanStatusStore.getState().setStatus('connected', hostLabel, null);
      try {
        const clients = await conn.invoke<ConnectedClientDto[]>('GetOnlineClients');
        useLanStatusStore.getState().setOnlineClients(clients);
      } catch {
        // Ignore transient fetch failure on reconnect
      }
    });

    conn.onclose((err) => {
      if (this.connection === conn) {
        useLanStatusStore
          .getState()
          .setStatus('disconnected', hostLabel, err?.message ?? 'Mất kết nối máy chủ LAN');
      }
    });

    this.connection = conn;
    this.activeUrl = serverUrl;

    try {
      await conn.start();
      if (myGen !== this.generation || this.connection !== conn) {
        await conn.stop().catch(() => undefined);
        return;
      }
      lanStore.setStatus('connected', hostLabel, null);
      const clients = await conn.invoke<ConnectedClientDto[]>('GetOnlineClients');
      if (this.connection === conn) {
        lanStore.setOnlineClients(clients);
      }
    } catch (error) {
      if (this.connection === conn) {
        lanStore.setStatus(
          'disconnected',
          hostLabel,
          error instanceof Error ? error.message : 'Không kết nối được tới máy chủ đồng bộ thời gian thực.',
        );
      }
    }
  }

  stop(): Promise<void> {
    ++this.generation;
    this.startQueue = this.startQueue.then(() => this.stopInternal());
    return this.startQueue;
  }

  private async stopInternal(): Promise<void> {
    if (this.connection) {
      const conn = this.connection;
      this.connection = null;
      this.activeUrl = null;
      try {
        await conn.stop();
      } catch {
        // Ignore stop errors
      }
    }
    useLanStatusStore.getState().reset();
  }
}

export const lanSignalRClient = new LanSignalRClient();
