const DIGITS = ['không', 'một', 'hai', 'ba', 'bốn', 'năm', 'sáu', 'bảy', 'tám', 'chín'] as const;
const SCALES = ['', ' nghìn', ' triệu', ' tỷ', ' nghìn tỷ', ' triệu tỷ'] as const;

function readThreeDigits(value: number, forceReadZeroHundreds: boolean): string {
  const hundreds = Math.floor(value / 100);
  const tens = Math.floor((value % 100) / 10);
  const ones = value % 10;

  const parts: string[] = [];

  if (hundreds > 0 || forceReadZeroHundreds) {
    parts.push(`${DIGITS[hundreds]} trăm`);
  }

  if (tens === 0 && ones > 0 && (hundreds > 0 || forceReadZeroHundreds)) {
    parts.push('linh');
  } else if (tens === 1) {
    parts.push('mười');
  } else if (tens > 1) {
    parts.push(`${DIGITS[tens]} mươi`);
  }

  if (ones > 0) {
    if (ones === 1 && tens > 1) {
      parts.push('mốt');
    } else if (ones === 5 && tens >= 1) {
      parts.push('lăm');
    } else {
      parts.push(DIGITS[ones]);
    }
  }

  return parts.join(' ');
}

/**
 * Chuyển số tiền VNĐ (làm tròn về đồng nguyên) thành chuỗi đọc tiếng Việt chuẩn kế toán.
 */
export function readVietnameseMoney(amount: number): string {
  if (!Number.isFinite(amount)) {
    return 'Không đồng';
  }

  const rounded = Math.round(amount);
  if (rounded === 0) {
    return 'Không đồng';
  }

  const isNegative = rounded < 0;
  let remaining = Math.abs(rounded);

  const groups: number[] = [];
  while (remaining > 0) {
    groups.push(remaining % 1000);
    remaining = Math.floor(remaining / 1000);
  }

  const groupTexts: string[] = [];
  for (let i = groups.length - 1; i >= 0; i--) {
    const groupVal = groups[i];
    if (groupVal === 0) {
      continue;
    }
    const forceHundreds = i < groups.length - 1;
    const scale = SCALES[i] ?? '';
    groupTexts.push(`${readThreeDigits(groupVal, forceHundreds)}${scale}`);
  }

  const joined = `${isNegative ? 'âm ' : ''}${groupTexts.join(' ')} đồng`.trim();
  return joined.charAt(0).toUpperCase() + joined.slice(1);
}
