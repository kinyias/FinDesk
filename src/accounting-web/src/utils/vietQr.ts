import QRCode from 'qrcode';

export interface VietQrBankOption {
  bin: string;
  shortName: string;
  name: string;
}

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
