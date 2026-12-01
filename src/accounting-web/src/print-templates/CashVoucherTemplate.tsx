import { renderToStaticMarkup } from 'react-dom/server';
import { desktopBridge } from '../bridge/desktopBridge';
import type { CashVoucherDto, SystemSettingDto } from '../types/api';
import { formatDateTime, formatVnd } from '../utils/formatters';
import { readVietnameseMoney } from '../utils/vietnameseNumberToWords';
import { buildCompanyInfoFromSettings } from './printRenderer';
import { wrapStandalonePrintHtml } from './printStyles';
import type { PaperSize, PrintCompanyInfo } from './printTypes';

export interface CashVoucherTemplateProps {
  voucher: CashVoucherDto;
  company: PrintCompanyInfo;
  paperSize?: PaperSize;
}

/**
 * Mẫu in Phiếu Thu / Phiếu Chi chuẩn kế toán Việt Nam trên khổ giấy A5 (ngang/dọc) hoặc A4.
 */
export function CashVoucherTemplate({
  voucher,
  company,
  paperSize = 'A5Landscape',
}: CashVoucherTemplateProps) {
  const isReceipt = voucher.voucherType === 'Receipt';
  const docTitle = isReceipt ? 'PHIẾU THU' : 'PHIẾU CHI';
  const partnerRoleLabel = isReceipt ? 'Người nộp tiền / Khách hàng:' : 'Người nhận tiền / Đối tác:';
  const dt = new Date(voucher.voucherDate);
  const dateText = Number.isNaN(dt.getTime())
    ? formatDateTime(voucher.voucherDate)
    : `Ngày ${dt.getDate().toString().padStart(2, '0')} tháng ${(dt.getMonth() + 1)
        .toString()
        .padStart(2, '0')} năm ${dt.getFullYear()}`;

  return (
    <div className="fd-print-sheet" data-template="cash-voucher" data-paper={paperSize}>
      <div className="fd-header">
        <div>
          <div className="fd-company-name">{company.name}</div>
          {company.address && (
            <div style={{ fontSize: '11px', color: '#475569' }}>ĐC: {company.address}</div>
          )}
          {company.phone && (
            <div style={{ fontSize: '11px', color: '#475569' }}>ĐT: {company.phone}</div>
          )}
        </div>
        <div style={{ textAlign: 'right', flexShrink: 0 }} className="fd-tabular">
          <div style={{ fontWeight: 700, fontSize: '12px' }}>Số: {voucher.code}</div>
          <div style={{ fontSize: '11px', color: '#475569' }}>
            Hình thức: {voucher.paymentMethodLabel}
          </div>
        </div>
      </div>

      <h2 className="fd-doc-title">{docTitle}</h2>
      <div style={{ textAlign: 'center', fontSize: '11.5px', color: '#334155', marginBottom: '10px' }}>
        {dateText} · <em>({voucher.categoryLabel})</em>
      </div>

      <div style={{ fontSize: '12px', lineHeight: 1.65, marginBottom: '10px' }}>
        <div>
          {partnerRoleLabel}{' '}
          <strong>
            {voucher.partnerName
              ? `${voucher.partnerName} (${voucher.partnerCode})`
              : 'Giao dịch nội bộ / Khác'}
          </strong>
        </div>
        <div>
          Lý do {isReceipt ? 'thu' : 'chi'}:{' '}
          <span>
            {voucher.description ||
              (voucher.referenceInvoiceCode
                ? `${voucher.categoryLabel} (${voucher.referenceInvoiceCode})`
                : voucher.categoryLabel)}
          </span>
        </div>
        <div>
          Số tiền:{' '}
          <strong className="fd-tabular" style={{ fontSize: '14px' }}>
            {formatVnd(voucher.amount)}
          </strong>
        </div>
        <div>
          Bằng chữ: <strong>{readVietnameseMoney(voucher.amount)}</strong>
        </div>
        {(voucher.allocations.length > 0 || voucher.referenceInvoiceCode) && (
          <div>
            Chứng từ kèm theo:{' '}
            <strong>
              {voucher.allocations.length > 0
                ? voucher.allocations
                    .map((a) => `${a.invoiceCode} (${formatVnd(a.allocatedAmount)})`)
                    .join('; ')
                : voucher.referenceInvoiceCode}
            </strong>
          </div>
        )}
      </div>

      <div
        className="no-break"
        style={{
          display: 'grid',
          gridTemplateColumns: 'repeat(4, 1fr)',
          gap: '8px',
          textAlign: 'center',
          marginTop: '14px',
          fontSize: '11px',
        }}
      >
        <div>
          <strong>Người lập phiếu</strong>
          <div style={{ fontSize: '10px', color: '#64748b' }}>(Ký, họ tên)</div>
          <div className="fd-sign-space" />
          <div>{voucher.createdBy}</div>
        </div>
        <div>
          <strong>Kế toán</strong>
          <div style={{ fontSize: '10px', color: '#64748b' }}>(Ký, họ tên)</div>
          <div className="fd-sign-space" />
        </div>
        <div>
          <strong>Thủ quỹ</strong>
          <div style={{ fontSize: '10px', color: '#64748b' }}>(Ký, họ tên)</div>
          <div className="fd-sign-space" />
        </div>
        <div>
          <strong>{isReceipt ? 'Người nộp tiền' : 'Người nhận tiền'}</strong>
          <div style={{ fontSize: '10px', color: '#64748b' }}>(Ký, họ tên)</div>
          <div className="fd-sign-space" />
        </div>
      </div>

      {voucher.status === 'Cancelled' && (
        <div
          style={{
            marginTop: '8px',
            padding: '4px 8px',
            border: '1px solid #dc2626',
            color: '#dc2626',
            fontWeight: 700,
            fontSize: '11px',
            textAlign: 'center',
          }}
        >
          CHỨNG TỪ ĐÃ HỦY ({voucher.cancelReason || 'Không rõ lý do'})
        </div>
      )}
    </div>
  );
}

export function renderCashVoucherDocumentHtml(
  voucher: CashVoucherDto,
  company: PrintCompanyInfo,
  paperSize: PaperSize = 'A5Landscape',
): string {
  const markup = renderToStaticMarkup(
    <CashVoucherTemplate voucher={voucher} company={company} paperSize={paperSize} />,
  );
  return wrapStandalonePrintHtml(`Phieu ${voucher.code}`, markup, paperSize);
}

export async function printCashVoucherDocument(
  voucher: CashVoucherDto,
  settings?: SystemSettingDto[],
  paperSize: PaperSize = 'A5Landscape',
): Promise<{ success: boolean; message: string }> {
  const company = buildCompanyInfoFromSettings(settings);
  const html = renderCashVoucherDocumentHtml(voucher, company, paperSize);

  if (desktopBridge.isDesktopShell()) {
    const res = await desktopBridge.silentPrint('invoice', html, paperSize);
    return { success: res.success, message: res.message };
  }

  return new Promise((resolve) => {
    const iframe = document.createElement('iframe');
    iframe.style.position = 'fixed';
    iframe.style.right = '0';
    iframe.style.bottom = '0';
    iframe.style.width = '0';
    iframe.style.height = '0';
    iframe.style.border = '0';
    iframe.srcdoc = html;

    let done = false;
    const cleanup = () => {
      if (done) return;
      done = true;
      window.setTimeout(() => iframe.remove(), 300);
      resolve({ success: true, message: `Đã mở hộp thoại in phiếu ${voucher.code} (${paperSize}).` });
    };

    iframe.onload = () => {
      try {
        const win = iframe.contentWindow;
        if (!win) {
          cleanup();
          return;
        }
        win.onafterprint = cleanup;
        win.focus();
        win.print();
        window.setTimeout(cleanup, 1500);
      } catch {
        window.print();
        cleanup();
      }
    };
    document.body.appendChild(iframe);
  });
}
