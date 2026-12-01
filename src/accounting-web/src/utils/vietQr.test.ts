import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  fetchVietQrBanks,
  parseVietQrBanksApiResponse,
  readCachedVietQrBanks,
  VIETQR_BANKS,
  VIETQR_BANKS_API_URL,
  VIETQR_BANKS_CACHE_KEY,
  VIETQR_BANKS_CACHE_TTL_MS,
} from './vietQr';

function installMockStorage(initial: Record<string, string> = {}) {
  const store = new Map<string, string>(Object.entries(initial));
  const localStorageMock = {
    getItem: (key: string) => store.get(key) ?? null,
    setItem: (key: string, value: string) => {
      store.set(key, value);
    },
    removeItem: (key: string) => {
      store.delete(key);
    },
    clear: () => {
      store.clear();
    },
    get length() {
      return store.size;
    },
    key: (index: number) => Array.from(store.keys())[index] ?? null,
  };

  vi.stubGlobal('window', { localStorage: localStorageMock });
  return { store, localStorageMock };
}

describe('VietQR banks API sync, localStorage cache, and offline fallback', () => {
  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it('parses VietQR API response, keeping only transfer-supported banks and deduplicating by bin', () => {
    const parsed = parseVietQrBanksApiResponse({
      code: '00',
      data: [
        {
          bin: '970436',
          shortName: 'Vietcombank',
          name: 'Ngân hàng TMCP Ngoại thương Việt Nam',
          code: 'VCB',
          logo: 'https://cdn.vietqr.io/img/VCB.png',
          transferSupported: 1,
          isTransfer: 1,
        },
        {
          bin: '970436',
          shortName: 'Vietcombank Duplicate',
          name: 'Duplicate',
          transferSupported: 1,
        },
        {
          bin: '971005',
          shortName: 'ViettelMoney',
          name: 'ViettelMoney',
          transferSupported: 0,
          isTransfer: 0,
        },
        {
          bin: '970425',
          shortName: 'ABBANK',
          name: 'Ngân hàng TMCP An Bình',
          code: 'ABB',
          transferSupported: 1,
        },
      ],
    });

    expect(parsed).toHaveLength(2);
    expect(parsed[0]).toEqual({
      bin: '970436',
      shortName: 'Vietcombank',
      name: 'Ngân hàng TMCP Ngoại thương Việt Nam',
      code: 'VCB',
      logo: 'https://cdn.vietqr.io/img/VCB.png',
    });
    expect(parsed[1].bin).toBe('970425');
  });

  it('returns fresh localStorage cache without calling network', async () => {
    const cachedBanks = [
      { bin: '970425', shortName: 'ABBANK', name: 'Ngân hàng An Bình', code: 'ABB' },
    ];
    installMockStorage({
      [VIETQR_BANKS_CACHE_KEY]: JSON.stringify({
        cachedAt: Date.now() - 1000,
        banks: cachedBanks,
      }),
    });

    const fetchSpy = vi.fn();
    vi.stubGlobal('fetch', fetchSpy);

    const res = await fetchVietQrBanks();

    expect(res.source).toBe('cache');
    expect(res.banks).toEqual(cachedBanks);
    expect(fetchSpy).not.toHaveBeenCalled();
  });

  it('fetches from VietQR API when cache is missing or forceRefresh=true and saves to localStorage', async () => {
    const { store } = installMockStorage();
    const fetchSpy = vi.fn().mockResolvedValue({
      ok: true,
      json: async () => ({
        code: '00',
        data: [
          {
            bin: '970425',
            shortName: 'ABBANK',
            name: 'Ngân hàng TMCP An Bình',
            code: 'ABB',
            transferSupported: 1,
          },
          {
            bin: '970458',
            shortName: 'UOB',
            name: 'United Overseas Bank',
            code: 'UOB',
            isTransfer: 1,
          },
        ],
      }),
    });
    vi.stubGlobal('fetch', fetchSpy);

    const res = await fetchVietQrBanks();

    expect(fetchSpy).toHaveBeenCalledTimes(1);
    expect(fetchSpy.mock.calls[0][0]).toBe(VIETQR_BANKS_API_URL);
    expect(res.source).toBe('api');
    expect(res.banks).toHaveLength(2);
    expect(store.has(VIETQR_BANKS_CACHE_KEY)).toBe(true);
    expect(readCachedVietQrBanks()?.banks).toHaveLength(2);
  });

  it('falls back to stale cache first when offline, or to VIETQR_BANKS when no cache exists', async () => {
    const staleBanks = [
      { bin: '970458', shortName: 'UOB', name: 'United Overseas Bank', code: 'UOB' },
    ];
    installMockStorage({
      [VIETQR_BANKS_CACHE_KEY]: JSON.stringify({
        cachedAt: Date.now() - VIETQR_BANKS_CACHE_TTL_MS - 1000,
        banks: staleBanks,
      }),
    });
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('Network offline')));

    const staleFallback = await fetchVietQrBanks();
    expect(staleFallback.source).toBe('cache');
    expect(staleFallback.banks).toEqual(staleBanks);

    // Clear cache and test built-in VIETQR_BANKS fallback
    installMockStorage();
    const hardcodedFallback = await fetchVietQrBanks();
    expect(hardcodedFallback.source).toBe('fallback');
    expect(hardcodedFallback.banks).toBe(VIETQR_BANKS);
  });
});
