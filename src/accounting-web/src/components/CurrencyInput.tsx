import { InputNumber } from 'antd';
import type { InputNumberProps } from 'antd';

export interface CurrencyInputProps
  extends Omit<InputNumberProps<number>, 'formatter' | 'parser'> {
  showCurrencySymbol?: boolean;
  allowDecimal?: boolean;
}

/**
 * Ô nhập tiền tệ chuẩn Việt Nam: tự động thêm dấu chấm phân cách hàng nghìn khi gõ
 * và parse sạch về number (tránh lỗi làm tròn hay sai ký tự phân tách).
 */
export function CurrencyInput({
  showCurrencySymbol = true,
  allowDecimal = false,
  precision,
  className = '',
  min = 0,
  ...rest
}: CurrencyInputProps) {
  const effectivePrecision = precision ?? (allowDecimal ? 2 : 0);

  return (
    <InputNumber<number>
      min={min}
      precision={effectivePrecision}
      controls={false}
      suffix={showCurrencySymbol ? <span className="text-slate-400 text-xs">₫</span> : undefined}
      className={`w-full findesk-currency-input tabular-nums ${className}`}
      formatter={(value) => {
        if (value === undefined || value === null) {
          return '';
        }
        const raw = String(value);
        const [intPart, decPart] = raw.split('.');
        const formattedInt = intPart.replace(/\B(?=(\d{3})+(?!\d))/g, '.');
        return decPart !== undefined && allowDecimal
          ? `${formattedInt},${decPart}`
          : formattedInt;
      }}
      parser={(displayValue) => {
        if (!displayValue) {
          return 0;
        }
        const cleaned = displayValue
          .replace(/₫|\s/g, '')
          .replace(/\./g, '')
          .replace(/,/g, '.')
          .replace(/[^\d.-]/g, '');

        const parsed = Number(cleaned);
        return Number.isFinite(parsed) ? parsed : 0;
      }}
      {...rest}
    />
  );
}
