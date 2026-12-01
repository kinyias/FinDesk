import QRCode from 'qrcode';

export interface VietQrBankOption {
  bin: string;
  shortName: string;
  name: string;
  code?: string;
  logo?: string;
}

export const VIETQR_BANKS_API_URL = 'https://api.vietqr.io/v2/banks';
export const VIETQR_BANKS_CACHE_KEY = 'findesk-vietqr-banks-cache-v1';
export const VIETQR_BANKS_CACHE_TTL_MS = 7 * 24 * 60 * 60 * 1000;

export const VIETQR_BANKS: VietQrBankOption[] = [
  { bin: '970436', shortName: 'Vietcombank', name: 'Ngân hàng TMCP Ngoại thương Việt Nam' },
  { bin: '970415', shortName: 'VietinBank', name: 'Ngân hàng TMCP Công thương Việt Nam' },
  { bin: '970418', shortName: 'BIDV', name: 'Ngân hàng TMCP Đầu tư và Phát triển VN' },
  { bin: '970405', shortName: 'Agribank', name: 'Ngân hàng NN&PTNT Việt Nam' },
  { bin: '970422', shortName: 'MBBank', name: 'Ngân hàng TMCP Quân đội' },
  { bin: '970407', shortName: 'Techcombank', name: 'Ngân hàng TMCP Kỹ thương Việt Nam' },
  { bin: '970416', shortName: 'ACB', name: 'Ngân hàng TMCP Á Châu' },
  { bin: '970432', shortName: 'VPBank', name: 'Ngân hàng TMCP Việt Nam Thịnh Vượng' },
  { bin: '970423', shortName: 'TPBank', name: 'Ngân hàng TMCP Tiên Phong' },
  { bin: '970403', shortName: 'Sacombank', name: 'Ngân hàng TMCP Sài Gòn Thương Tín' },
  { bin: '970437', shortName: 'HDBank', name: 'Ngân hàng TMCP Phát triển TP.HCM' },
  { bin: '970441', shortName: 'VIB', name: 'Ngân hàng TMCP Quốc tế Việt Nam' },
  { bin: '970443', shortName: 'SHB', name: 'Ngân hàng TMCP Sài Gòn - Hà Nội' },
  { bin: '970426', shortName: 'MSB', name: 'Ngân hàng TMCP Hàng Hải Việt Nam' },
  { bin: '970448', shortName: 'OCB', name: 'Ngân hàng TMCP Phương Đông' },
  { bin: '970431', shortName: 'Eximbank', name: 'Ngân hàng TMCP Xuất Nhập khẩu VN' },
  { bin: '970440', shortName: 'SeABank', name: 'Ngân hàng TMCP Đông Nam Á' },
];

export interface VietQrPayloadInput {
  bankBin: string;
  accountNumber: string;
  amount?: number;
  description?: string;
}

function tlv(tag: string, value: string): string {
  const len = value.length.toString().padStart(2, '0');
  return `${tag}${len}${value}`;
}

function sanitizeAscii(input: string, maxLength: number): string {
  return input
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/đ/g, 'd')
    .replace(/Đ/g, 'D')
    .replace(/[^a-zA-Z0-9 .\-_/]/g, ' ')
    .replace(/\s+/g, ' ')
    .trim()
    .slice(0, maxLength);
}

/**
 * Tính CRC-16/CCITT-FALSE (poly 0x1021, init 0xFFFF) theo chuẩn EMVCo VietQR.
 */
export function computeEmvCrc16(payloadWithoutCrcValue: string): string {
  let crc = 0xffff;
  for (let i = 0; i < payloadWithoutCrcValue.length; i++) {
    crc ^= (payloadWithoutCrcValue.charCodeAt(i) & 0xff) << 8;
    for (let bit = 0; bit < 8; bit++) {
      if ((crc & 0x8000) !== 0) {
        crc = ((crc << 1) ^ 0x1021) & 0xffff;
      } else {
        crc = (crc << 1) & 0xffff;
      }
    }
  }
  return crc.toString(16).toUpperCase().padStart(4, '0');
}

/**
 * Tạo chuỗi payload EMVCo chuẩn NAPAS VietQR để quét thanh toán ngay không cần Internet.
 */
export function buildVietQrPayload(input: VietQrPayloadInput): string {
  const cleanBin = input.bankBin.replace(/\D/g, '').trim();
  const cleanAcc = input.accountNumber.replace(/\s+/g, '').trim();
  if (!cleanBin || !cleanAcc) {
    return '';
  }

  const roundedAmount = Math.max(0, Math.round(input.amount ?? 0));
  const isDynamic = roundedAmount > 0;

  const beneficiaryOrg = `${tlv('00', cleanBin)}${tlv('01', cleanAcc)}`;
  const napasInfo = `${tlv('00', 'A000000727')}${tlv('01', beneficiaryOrg)}${tlv('02', 'QRIBFTTA')}`;

  const parts: string[] = [
    tlv('00', '01'),
    tlv('01', isDynamic ? '12' : '11'),
    tlv('38', napasInfo),
    tlv('53', '704'),
  ];

  if (isDynamic) {
    parts.push(tlv('54', String(roundedAmount)));
  }

  parts.push(tlv('58', 'VN'));

  const cleanDesc = sanitizeAscii(input.description ?? '', 25);
  if (cleanDesc) {
    parts.push(tlv('62', tlv('08', cleanDesc)));
  }

  const body = `${parts.join('')}6304`;
  return `${body}${computeEmvCrc16(body)}`;
}

export interface QrSvgMatrixResult {
  payload: string;
  viewBoxSize: number;
  rectsPath: string;
}

/**
 * Tạo dữ liệu SVG vector cho mã QR VietQR hoàn toàn cục bộ (không gọi API ngoài).
 */
export function createVietQrSvgData(input: VietQrPayloadInput): QrSvgMatrixResult | null {
  const payload = buildVietQrPayload(input);
  if (!payload) {
    return null;
  }

  const qr = QRCode.create(payload, { errorCorrectionLevel: 'M' });
  const count = qr.modules.size;
  const quiet = 2;
  const viewBoxSize = count + quiet * 2;
  let pathCommands = '';

  for (let r = 0; r < count; r++) {
    for (let c = 0; c < count; c++) {
      if (qr.modules.get(r, c)) {
        pathCommands += `M${c + quiet},${r + quiet}h1v1h-1z`;
      }
    }
  }

  return {
    payload,
    viewBoxSize,
    rectsPath: pathCommands,
  };
}

interface VietQrApiBankItem {
  bin?: unknown;
  shortName?: unknown;
  short_name?: unknown;
  name?: unknown;
  code?: unknown;
  logo?: unknown;
  transferSupported?: unknown;
  isTransfer?: unknown;
}

export interface VietQrBanksLoadResult {
  banks: VietQrBankOption[];
  source: 'api' | 'cache' | 'fallback';
  cachedAt?: number;
}

function getSafeLocalStorage(): Storage | null {
  try {
    if (typeof window !== 'undefined' && typeof window.localStorage !== 'undefined') {
      return window.localStorage;
    }
  } catch {
    return null;
  }
  return null;
}

export function parseVietQrBanksApiResponse(payload: unknown): VietQrBankOption[] {
  if (!payload || typeof payload !== 'object') {
    return [];
  }
  const obj = payload as { code?: unknown; data?: unknown };
  if (obj.code !== '00' || !Array.isArray(obj.data)) {
    return [];
  }

  const seenBins = new Set<string>();
  const result: VietQrBankOption[] = [];

  for (const raw of obj.data as VietQrApiBankItem[]) {
    if (!raw || typeof raw !== 'object') {
      continue;
    }
    const supportsTransfer = raw.transferSupported === 1 || raw.isTransfer === 1;
    if (!supportsTransfer) {
      continue;
    }

    const bin = typeof raw.bin === 'string' ? raw.bin.trim() : '';
    const shortNameRaw =
      typeof raw.shortName === 'string'
        ? raw.shortName
        : typeof raw.short_name === 'string'
          ? raw.short_name
          : '';
    const shortName = shortNameRaw.trim();
    const name = typeof raw.name === 'string' ? raw.name.trim() : shortName;
    if (!bin || !shortName || seenBins.has(bin)) {
      continue;
    }

    seenBins.add(bin);
    result.push({
      bin,
      shortName,
      name,
      code: typeof raw.code === 'string' ? raw.code.trim() : undefined,
      logo: typeof raw.logo === 'string' ? raw.logo.trim() : undefined,
    });
  }

  return result;
}

export function readCachedVietQrBanks(
  now = Date.now(),
): { banks: VietQrBankOption[]; cachedAt: number; isFresh: boolean } | null {
  const storage = getSafeLocalStorage();
  if (!storage) {
    return null;
  }

  try {
    const raw = storage.getItem(VIETQR_BANKS_CACHE_KEY);
    if (!raw) {
      return null;
    }
    const parsed = JSON.parse(raw) as { cachedAt?: unknown; banks?: unknown };
    if (typeof parsed?.cachedAt !== 'number' || !Array.isArray(parsed.banks)) {
      return null;
    }

    const banks = parsed.banks.filter(
      (b): b is VietQrBankOption =>
        Boolean(b) &&
        typeof (b as VietQrBankOption).bin === 'string' &&
        typeof (b as VietQrBankOption).shortName === 'string' &&
        typeof (b as VietQrBankOption).name === 'string',
    );
    if (banks.length === 0) {
      return null;
    }

    const age = now - parsed.cachedAt;
    return {
      banks,
      cachedAt: parsed.cachedAt,
      isFresh: age >= 0 && age < VIETQR_BANKS_CACHE_TTL_MS,
    };
  } catch {
    return null;
  }
}

function writeCachedVietQrBanks(banks: VietQrBankOption[], now = Date.now()): void {
  const storage = getSafeLocalStorage();
  if (!storage || banks.length === 0) {
    return;
  }

  try {
    storage.setItem(
      VIETQR_BANKS_CACHE_KEY,
      JSON.stringify({ cachedAt: now, banks }),
    );
  } catch {
    // Ignore storage quota or private-mode errors
  }
}

export async function fetchVietQrBanks(options?: {
  forceRefresh?: boolean;
  timeoutMs?: number;
}): Promise<VietQrBanksLoadResult> {
  const cached = readCachedVietQrBanks();
  if (!options?.forceRefresh && cached?.isFresh) {
    return {
      banks: cached.banks,
      source: 'cache',
      cachedAt: cached.cachedAt,
    };
  }

  const controller = typeof AbortController !== 'undefined' ? new AbortController() : null;
  const timeoutMs = options?.timeoutMs ?? 5000;
  const timer =
    controller && typeof globalThis.setTimeout === 'function'
      ? globalThis.setTimeout(() => controller.abort(), timeoutMs)
      : undefined;

  try {
    const response = await fetch(VIETQR_BANKS_API_URL, {
      method: 'GET',
      signal: controller?.signal,
    });
    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }

    const json: unknown = await response.json();
    const banks = parseVietQrBanksApiResponse(json);
    if (banks.length === 0) {
      throw new Error('Danh sách ngân hàng VietQR trống.');
    }

    const now = Date.now();
    writeCachedVietQrBanks(banks, now);
    return {
      banks,
      source: 'api',
      cachedAt: now,
    };
  } catch {
    if (cached && cached.banks.length > 0) {
      return {
        banks: cached.banks,
        source: 'cache',
        cachedAt: cached.cachedAt,
      };
    }

    return {
      banks: VIETQR_BANKS,
      source: 'fallback',
    };
  } finally {
    if (timer !== undefined) {
      globalThis.clearTimeout(timer);
    }
  }
}
