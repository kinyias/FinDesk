const vndNoSymbolFormatter = new Intl.NumberFormat('vi-VN', {
  minimumFractionDigits: 0,
  maximumFractionDigits: 0,
});

const qtyFormatterCache = new Map<number, Intl.NumberFormat>();

function getQtyFormatter(maxDecimals: number): Intl.NumberFormat {
  let formatter = qtyFormatterCache.get(maxDecimals);
  if (!formatter) {
    formatter = new Intl.NumberFormat('vi-VN', {
      minimumFractionDigits: 0,
      maximumFractionDigits: maxDecimals,
    });
    qtyFormatterCache.set(maxDecimals, formatter);
  }
  return formatter;
}

export function toNumeric(value: number | string | null | undefined): number | null {
  if (value === null || value === undefined || value === '') {
    return null;
  }
  const num = typeof value === 'number' ? value : Number(value);
  return Number.isFinite(num) ? num : null;
}

export interface FormatVndOptions {
  showSymbol?: boolean;
  emptyText?: string;
}

/**
 * Làm tròn tiền tệ theo chuẩn kế toán backend (NUMERIC(18, 2), away-from-zero 2 chữ số thập phân).
 */
export function roundMoney(value: number): number {
  if (!Number.isFinite(value) || value === 0) {
    return 0;
  }
  const sign = value < 0 ? -1 : 1;
  const rounded = sign * (Math.round(Math.abs(value) * 100 + 1e-8) / 100);
  return Object.is(rounded, -0) ? 0 : rounded;
}

/**
 * Định dạng tiền tệ VNĐ theo chuẩn Việt Nam (dấu chấm phân cách hàng nghìn, không có .00 thừa).
 * Ví dụ: 1250000 -> "1.250.000 ₫" hoặc "1.250.000"
 */
export function formatVnd(
  value: number | string | null | undefined,
  options: FormatVndOptions = {},
): string {
  const { showSymbol = true, emptyText = '—' } = options;
  const num = toNumeric(value);
  if (num === null) {
    return emptyText;
  }

  const rounded = Math.round(num);
  const normalized = Object.is(rounded, -0) ? 0 : rounded;
  const formatted = vndNoSymbolFormatter.format(normalized);
  return showSymbol ? `${formatted} ₫` : formatted;
}

const unitPriceFormatter = new Intl.NumberFormat('vi-VN', {
  minimumFractionDigits: 0,
  maximumFractionDigits: 4,
});

/**
 * Định dạng đơn giá / giá vốn cho phép tối đa 4 chữ số thập phân khi có số lẻ (VD: 11.728,3 ₫).
 */
export function formatUnitPrice(
  value: number | string | null | undefined,
  emptyText = '—',
  showSymbol = true,
): string {
  const num = toNumeric(value);
  if (num === null) {
    return emptyText;
  }
  const normalized = Object.is(num, -0) ? 0 : num;
  const formatted = unitPriceFormatter.format(normalized);
  return showSymbol ? `${formatted} ₫` : formatted;
}

/**
 * Định dạng số lượng theo locale vi-VN (tối đa 4 chữ số thập phân, bỏ số 0 thừa).
 */
export function formatQty(
  value: number | string | null | undefined,
  maxDecimals = 4,
  emptyText = '—',
): string {
  const num = toNumeric(value);
  if (num === null) {
    return emptyText;
  }

  return getQtyFormatter(maxDecimals).format(num);
}

export function formatDateTime(value: string | Date | null | undefined): string {
  if (!value) {
    return '—';
  }
  const date = value instanceof Date ? value : new Date(value);
  if (Number.isNaN(date.getTime())) {
    return '—';
  }
  return new Intl.DateTimeFormat('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh',
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
  }).format(date);
}

export function extractHostLabel(serverUrl: string | null | undefined): string {
  if (!serverUrl) {
    return 'localhost:5000';
  }
  try {
    const url = new URL(serverUrl);
    return url.host;
  } catch {
    return serverUrl.replace(/^https?:\/\//i, '').replace(/\/+$/, '');
  }
}

export function formatServerDisplayLabel(
  serverUrl: string | null | undefined,
  mode?: 'Server' | 'Client',
): string {
  const host = extractHostLabel(serverUrl);
  const hostname = host.replace(/^\[|\]$/g, '').split(':')[0]?.toLowerCase() ?? '';
  if (
    mode === 'Server' ||
    hostname === 'localhost' ||
    hostname === '127.0.0.1' ||
    hostname === '::1'
  ) {
    return 'Máy chủ chính';
  }
  return hostname || host;
}

export function formatCompactVnd(value: number | string | null | undefined): string {
  const num = toNumeric(value);
  if (num === null) {
    return '0';
  }
  const abs = Math.abs(num);
  const sign = num < 0 ? '-' : '';
  if (abs >= 1_000_000_000) {
    return `${sign}${(abs / 1_000_000_000).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} Tỷ`;
  }
  if (abs >= 1_000_000) {
    return `${sign}${(abs / 1_000_000).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} Tr`;
  }
  if (abs >= 1_000) {
    return `${sign}${Math.round(abs / 1_000).toLocaleString('vi-VN')} K`;
  }
  return `${sign}${Math.round(abs).toLocaleString('vi-VN')}`;
}

export function formatRoleLabel(role: string | null | undefined): string {
  switch (role) {
    case 'Admin':
      return 'Quản trị viên';
    case 'Accountant':
      return 'Kế toán';
    case 'SalesStaff':
      return 'Nhân viên bán hàng';
    default:
      return role || '—';
  }
}

export function formatAuditEntityLabel(entityName: string | null | undefined): string {
  switch (entityName) {
    case 'PurchaseInvoice':
      return 'Phiếu nhập hàng';
    case 'SalesInvoice':
      return 'Hóa đơn bán hàng';
    case 'PurchaseReturn':
      return 'Phiếu trả hàng nhập';
    case 'SalesReturn':
      return 'Khách trả hàng';
    case 'StocktakeVoucher':
      return 'Phiếu kiểm kê kho';
    case 'CashVoucher':
      return 'Phiếu thu / chi Sổ quỹ';
    case 'PeriodLock':
      return 'Khóa sổ kế toán';
    case 'Product':
      return 'Hàng hóa / Giá bán';
    case 'Partner':
      return 'Khách hàng / NCC';
    case 'Category':
      return 'Nhóm hàng';
    case 'Unit':
      return 'Đơn vị tính';
    case 'SystemSetting':
      return 'Tham số hệ thống';
    case 'User':
      return 'Tài khoản người dùng';
    case 'DatabaseBackup':
      return 'Sao lưu / Phục hồi dữ liệu';
    case 'AuditLogArchive':
      return 'Lưu trữ nhật ký hệ thống';
    default:
      return entityName || '—';
  }
}

export function formatBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined || !Number.isFinite(bytes) || bytes < 0) {
    return '—';
  }
  if (bytes < 1024) {
    return `${Math.round(bytes)} B`;
  }
  const units = ['KB', 'MB', 'GB', 'TB'];
  let value = bytes / 1024;
  let unitIdx = 0;
  while (value >= 1024 && unitIdx < units.length - 1) {
    value /= 1024;
    unitIdx++;
  }
  return `${value >= 100 ? value.toFixed(0) : value.toFixed(1)} ${units[unitIdx]}`;
}

const VN_OFFSET_MS = 7 * 60 * 60 * 1000;

export function getVietnamDateYmd(value: string | Date = new Date()): string {
  const ms = value instanceof Date ? value.getTime() : Date.parse(value);
  if (Number.isNaN(ms)) {
    return new Date(Date.now() + VN_OFFSET_MS).toISOString().slice(0, 10);
  }
  return new Date(ms + VN_OFFSET_MS).toISOString().slice(0, 10);
}

export function isDateInLockedPeriod(
  isoDate: string | null | undefined,
  lockDateYmd: string | null | undefined,
): boolean {
  if (!isoDate || !lockDateYmd) {
    return false;
  }
  const ms = Date.parse(isoDate);
  if (Number.isNaN(ms)) {
    return false;
  }
  const vnYmd = new Date(ms + VN_OFFSET_MS).toISOString().slice(0, 10);
  return vnYmd <= lockDateYmd;
}

export function formatLockDateVn(lockDateYmd: string | null | undefined): string {
  if (!lockDateYmd) return '';
  const [y, m, d] = lockDateYmd.split('-');
  return y && m && d ? `${d}/${m}/${y}` : lockDateYmd;
}
