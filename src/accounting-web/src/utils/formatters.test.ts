import { describe, expect, it } from 'vitest';
import {
  extractHostLabel,
  formatCompactVnd,
  formatDateTime,
  formatLockDateVn,
  formatQty,
  formatServerDisplayLabel,
  formatVnd,
  getVietnamDateYmd,
  isDateInLockedPeriod,
  roundMoney,
} from './formatters';

describe('Vietnamese currency & quantity formatters', () => {
  it('formats VND with dot thousand separators and no .00 suffix', () => {
    expect(formatVnd(1250000)).toBe('1.250.000 ₫');
    expect(formatVnd(1250000, { showSymbol: false })).toBe('1.250.000');
    expect(formatVnd('0.00')).toBe('0 ₫');
    expect(formatVnd(-500000)).toBe('-500.000 ₫');
    expect(formatVnd(null)).toBe('—');
  });

  it('formats quantities cleanly without trailing zeroes', () => {
    expect(formatQty(10)).toBe('10');
    expect(formatQty(1250.5)).toBe('1.250,5');
    expect(formatQty('2.3450')).toBe('2,345');
    expect(formatQty(undefined)).toBe('—');
  });

  it('extracts host:port label from LAN server URLs', () => {
    expect(extractHostLabel('http://192.168.1.100:5000')).toBe('192.168.1.100:5000');
    expect(extractHostLabel('http://localhost:5000/')).toBe('localhost:5000');
    expect(formatServerDisplayLabel('http://localhost:5000/', 'Server')).toBe('Máy chủ chính');
    expect(formatServerDisplayLabel('http://127.0.0.1:5000', 'Client')).toBe('Máy chủ chính');
    expect(formatServerDisplayLabel('http://192.168.1.100:5000', 'Client')).toBe('192.168.1.100');
  });

  it('formats compact VND chart axis labels cleanly', () => {
    expect(formatCompactVnd(1_500_000_000)).toBe('1,5 Tỷ');
    expect(formatCompactVnd(2_500_000)).toBe('2,5 Tr');
    expect(formatCompactVnd(450_000)).toBe('450 K');
    expect(formatCompactVnd(-500)).toBe('-500');
    expect(formatCompactVnd(null)).toBe('0');
  });

  it('rounds money to 2 decimals away from zero matching backend AccountingMath.RoundMoney', () => {
    expect(roundMoney(1000.5)).toBe(1000.5);
    expect(roundMoney(49.995)).toBe(50);
    expect(roundMoney(19.995)).toBe(20);
    expect(roundMoney(100.494)).toBe(100.49);
    expect(roundMoney(-19.995)).toBe(-20);
    expect(roundMoney(0)).toBe(0);
    expect(roundMoney(Number.NaN)).toBe(0);
  });

  it('evaluates period lock date boundaries in Vietnam timezone (+07:00)', () => {
    expect(isDateInLockedPeriod('2026-11-30T16:59:59Z', '2026-11-30')).toBe(true);
    expect(isDateInLockedPeriod('2026-11-30T17:00:00Z', '2026-11-30')).toBe(false);
    expect(isDateInLockedPeriod('2026-12-01T00:00:00Z', '2026-11-30')).toBe(false);
    expect(isDateInLockedPeriod('2026-12-01T00:00:00Z', null)).toBe(false);
    expect(formatLockDateVn('2026-11-30')).toBe('30/11/2026');
  });

  it('formats timestamps and YMD dates in Asia/Ho_Chi_Minh (+07:00) regardless of host timezone', () => {
    expect(getVietnamDateYmd('2026-12-06T17:00:00Z')).toBe('2026-12-07');
    expect(getVietnamDateYmd('2026-12-06T16:59:59Z')).toBe('2026-12-06');
    expect(formatDateTime('2026-12-06T17:30:00Z')).toBe('00:30 07/12/2026');
  });
});
