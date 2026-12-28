import { formatDateTime, formatQty, formatUnitPrice, formatVnd } from '../utils/formatters';
import { readVietnameseMoney } from '../utils/vietnameseNumberToWords';
import { createVietQrSvgData } from '../utils/vietQr';
import type { PaperSize, SalesInvoicePrintData } from './printTypes';

export interface SalesInvoiceTemplateProps {
  data: SalesInvoicePrintData;
  paperSize?: PaperSize;
}

/**
 * Mẫu 2: HÓA ĐƠN BÁN HÀNG.
 * Hiển thị đầy đủ đơn giá, chiết khấu, thành tiền, công nợ cũ/mới, số tiền bằng chữ và VietQR động.
 */
export function SalesInvoiceTemplate({ data, paperSize = 'A4' }: SalesInvoiceTemplateProps) {
  const isK80 = paperSize === 'K80';
  const isQuotation = Boolean(data.isQuotation);
  const qrTransferAmount = !isQuotation && data.newDebt > 0 ? data.newDebt : 0;

  const qrData =
    qrTransferAmount > 0 && data.bankBin && data.bankAccount
      ? createVietQrSvgData({
          bankBin: data.bankBin,
          accountNumber: data.bankAccount,
          amount: qrTransferAmount,
          description: `TT ${data.code}`,
        })
      : null;

  return (
    <div
      className="fd-print-sheet"
      data-template={isQuotation ? 'sales-quotation' : 'sales-invoice'}
      data-paper={paperSize}
    >
      <div className={isK80 ? 'fd-header fd-header--k80' : 'fd-header'}>
        <div>
          <div className="fd-company-name">{data.companyName}</div>
          {data.companyAddress && (
            <div style={{ fontSize: isK80 ? '9.5px' : '11px', color: '#475569' }}>
              ĐC: {data.companyAddress}
            </div>
          )}
          {data.companyPhone && (
            <div style={{ fontSize: isK80 ? '9.5px' : '11px', color: '#475569' }}>
              ĐT: {data.companyPhone}
            </div>
          )}
        </div>
        {!isK80 && (
          <div style={{ textAlign: 'right', flexShrink: 0 }}>
            <div style={{ fontWeight: 700, fontSize: '12px' }} className="fd-tabular">
              {isQuotation ? `Số BG: ${data.code}` : `Số HĐ: ${data.code}`}
            </div>
            <div style={{ fontSize: '11px', color: '#475569' }} className="fd-tabular">
              {formatDateTime(data.invoiceDate)}
            </div>
          </div>
        )}
      </div>

      <h2 className="fd-doc-title">{isQuotation ? 'BẢNG BÁO GIÁ' : 'HÓA ĐƠN BÁN HÀNG'}</h2>
      {isK80 && (
        <div
          style={{
            textAlign: 'center',
            fontSize: '9.5px',
            color: '#475569',
            marginBottom: '6px',
          }}
          className="fd-tabular"
        >
          {isQuotation ? `BG: ${data.code}` : `Số: ${data.code}`} · {formatDateTime(data.invoiceDate)}
          {isQuotation ? ' · Tham khảo' : ''}
        </div>
      )}

      <div className="fd-meta-grid">
        <div>
          Khách hàng: <strong>{data.customerName}</strong> ({data.customerCode})
        </div>
        <div>
          SĐT: <strong className="fd-tabular">{data.customerPhone || data.deliveryPhone || '—'}</strong>
        </div>
        {(data.recipientName || data.deliveryAddress) && (
          <div style={isK80 ? undefined : { gridColumn: '1 / -1' }}>
            Giao đến:{' '}
            {[data.recipientName, data.deliveryAddress].filter(Boolean).join(' — ')}
          </div>
        )}
        <div>
          {isQuotation ? 'Người báo giá' : 'Thu ngân'}: {data.createdBy}
        </div>
        {data.notes && <div>Ghi chú: {data.notes}</div>}
      </div>

      {isK80 ? (
        <table className="fd-table fd-table--auto">
          <thead>
            <tr>
              <th className="fd-text-left">Tên hàng</th>
              <th className="fd-text-right fd-nowrap fd-col-fit">SL</th>
              <th className="fd-text-right fd-nowrap fd-col-fit">Thành tiền</th>
              <th className="fd-text-left" style={{ width: '20%' }}>
                Ghi chú
              </th>
            </tr>
          </thead>
          <tbody>
            {data.items.map((item) => (
              <tr key={`${item.lineNumber}-${item.productSku}`}>
                <td className="fd-text-left">
                  <div style={{ fontWeight: 600 }}>{item.productName}</div>
                  <div style={{ fontSize: '9.5px', color: '#475569' }} className="fd-tabular">
                    {item.specification ? `${item.specification} · ` : ''}
                    {formatUnitPrice(item.unitPrice, '—', false)}/{item.unitName}
                    {item.discountAmount > 0
                      ? ` (-${formatVnd(item.discountAmount, { showSymbol: false })})`
                      : ''}
                  </div>
                </td>
                <td className="fd-text-right fd-tabular fd-nowrap fd-col-fit">
                  {formatQty(item.quantity)}
                </td>
                <td
                  className="fd-text-right fd-tabular fd-nowrap fd-col-fit"
                  style={{ fontWeight: 700 }}
                >
                  {formatVnd(item.totalLineAmount, { showSymbol: false })}
                </td>
                <td className="fd-text-left" style={{ color: '#475569' }}>
                  {item.notes || ''}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      ) : (
        <table className="fd-table fd-table--auto">
          <thead>
            <tr>
              <th className="fd-text-center fd-nowrap fd-col-fit fd-col-tight">STT</th>
              <th className="fd-text-left">Tên hàng hóa</th>
              <th className="fd-text-center fd-nowrap fd-col-fit">ĐVT</th>
              <th className="fd-text-right fd-nowrap fd-col-fit">SL</th>
              <th className="fd-text-right fd-nowrap fd-col-fit">
                <div>Đơn giá</div>
                <div style={{ fontSize: '9.5px', fontWeight: 500, color: '#475569' }}>(vnđ)</div>
              </th>
              <th className="fd-text-right fd-nowrap fd-col-fit">CK</th>
              <th className="fd-text-right fd-nowrap fd-col-fit">Thành tiền</th>
              <th className="fd-text-left" style={{ width: '18%' }}>
                Ghi chú
              </th>
            </tr>
          </thead>
          <tbody>
            {data.items.map((item) => (
              <tr key={`${item.lineNumber}-${item.productSku}`}>
                <td className="fd-text-center fd-tabular fd-nowrap fd-col-fit fd-col-tight">
                  {item.lineNumber}
                </td>
                <td className="fd-text-left">
                  <div style={{ fontWeight: 600 }}>{item.productName}</div>
                  {item.specification && (
                    <div style={{ fontSize: '10px', color: '#64748b' }}>{item.specification}</div>
                  )}
                </td>
                <td className="fd-text-center fd-nowrap fd-col-fit">{item.unitName}</td>
                <td className="fd-text-right fd-tabular fd-nowrap fd-col-fit">
                  {formatQty(item.quantity)}
                </td>
                <td className="fd-text-right fd-tabular fd-nowrap fd-col-fit">
                  {formatUnitPrice(item.unitPrice, '—', false)}
                </td>
                <td className="fd-text-right fd-tabular fd-nowrap fd-col-fit">
                  {item.discountAmount > 0
                    ? formatVnd(item.discountAmount, { showSymbol: false })
                    : '0'}
                </td>
                <td
                  className="fd-text-right fd-tabular fd-nowrap fd-col-fit"
                  style={{ fontWeight: 700 }}
                >
                  {formatVnd(item.totalLineAmount, { showSymbol: false })}
                </td>
                <td className="fd-text-left" style={{ color: '#475569' }}>
                  {item.notes || ''}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      <div className={isK80 ? 'fd-summary-wrap fd-summary-wrap--k80' : 'fd-summary-wrap'}>
        {qrData && (
          <div
            className="fd-qr-box"
            style={
              isK80
                ? { margin: '6px auto 8px', width: '138px' }
                : { width: paperSize === 'A4' ? '156px' : '132px', flexShrink: 0 }
            }
          >
            <div style={{ fontSize: '9.5px', fontWeight: 700, marginBottom: '3px' }}>
              QUÉT MÃ VIETQR
            </div>
            <svg
              viewBox={`0 0 ${qrData.viewBoxSize} ${qrData.viewBoxSize}`}
              style={{
                width: isK80 ? '96px' : paperSize === 'A4' ? '108px' : '92px',
                height: isK80 ? '96px' : paperSize === 'A4' ? '108px' : '92px',
                display: 'block',
                margin: '0 auto',
              }}
              shapeRendering="crispEdges"
            >
              <rect width={qrData.viewBoxSize} height={qrData.viewBoxSize} fill="#ffffff" />
              <path d={qrData.rectsPath} fill="#000000" />
            </svg>
            <div style={{ fontSize: '9px', color: '#334155', marginTop: '3px' }}>
              {data.bankName || 'Ngân hàng'} · <strong className="fd-tabular">{data.bankAccount}</strong>
            </div>
            {data.bankAccountName && (
              <div style={{ fontSize: '9px', fontWeight: 600 }}>{data.bankAccountName}</div>
            )}
            <div style={{ fontSize: '9px', color: '#0f172a', marginTop: '1px' }} className="fd-tabular">
              ST: <strong>{formatVnd(qrTransferAmount)}</strong>
            </div>
          </div>
        )}

        <table className="fd-totals-table fd-tabular">
          <tbody>
            <tr>
              <td>Tổng tiền hàng:</td>
              <td className="fd-text-right" style={{ fontWeight: 600 }}>
                {formatVnd(data.subTotal)}
              </td>
            </tr>
            {data.discount > 0 && (
              <tr>
                <td>Giảm giá hóa đơn:</td>
                <td className="fd-text-right">-{formatVnd(data.discount)}</td>
              </tr>
            )}
            <tr style={{ borderTop: '1px solid #94a3b8' }}>
              <td style={{ fontWeight: 800, paddingTop: '4px' }}>TỔNG CỘNG:</td>
              <td
                className="fd-text-right"
                style={{ fontWeight: 800, fontSize: isK80 ? '13px' : '14px', paddingTop: '4px' }}
              >
                {formatVnd(data.totalAmount)}
              </td>
            </tr>
            {!isQuotation && (
              <>
                <tr>
                  <td>Khách đã trả:</td>
                  <td className="fd-text-right">{formatVnd(data.paidAmount)}</td>
                </tr>
                {(data.returnCreditAmount ?? 0) > 0 && (
                  <tr>
                    <td>Trừ trả hàng:</td>
                    <td className="fd-text-right">-{formatVnd(data.returnCreditAmount)}</td>
                  </tr>
                )}
                <tr>
                  <td>Nợ cũ:</td>
                  <td className="fd-text-right">{formatVnd(data.oldDebt)}</td>
                </tr>
                <tr style={{ borderTop: '1px dashed #94a3b8' }}>
                  <td style={{ fontWeight: 700, paddingTop: '3px' }}>Tổng nợ hiện tại:</td>
                  <td className="fd-text-right" style={{ fontWeight: 700, paddingTop: '3px' }}>
                    {formatVnd(data.newDebt)}
                  </td>
                </tr>
              </>
            )}
          </tbody>
        </table>
      </div>

      <div
        className="no-break"
        style={{
          marginTop: '6px',
          padding: '4px 6px',
          background: '#f8fafc',
          borderLeft: '3px solid #0f172a',
          fontSize: isK80 ? '10px' : '11.5px',
        }}
      >
        Bằng chữ: <strong>{readVietnameseMoney(data.totalAmount)}</strong>
      </div>

      {!isK80 && (
        <div
          className="no-break"
          style={{
            display: 'grid',
            gridTemplateColumns: '1fr 1fr',
            gap: '16px',
            textAlign: 'center',
            marginTop: '14px',
          }}
        >
          <div>
            <strong>{isQuotation ? 'Người báo giá' : 'Người lập phiếu'}</strong>
            <div style={{ fontSize: '10.5px', color: '#64748b' }}>(Ký, họ tên)</div>
            <div className="fd-sign-space" />
            <div style={{ fontSize: '11px' }}>{data.createdBy}</div>
          </div>
          <div>
            <strong>Khách hàng</strong>
            <div style={{ fontSize: '10.5px', color: '#64748b' }}>
              {isQuotation ? '(Xác nhận báo giá)' : '(Ký xác nhận công nợ/thanh toán)'}
            </div>
            <div className="fd-sign-space" />
          </div>
        </div>
      )}

      {data.footerNote && <div className="fd-footer-note">{data.footerNote}</div>}
    </div>
  );
}
